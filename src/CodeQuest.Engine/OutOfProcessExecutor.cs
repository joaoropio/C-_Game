using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using CodeQuest.Core.Running;

namespace CodeQuest.Engine;

// Reads, compiles and runs the player's code in a runner process, so whatever kills it (a stack overflow in the
// compiler or in library code, FailFast) or never ends (a loop the guard cannot see, a spell that takes minutes to
// compile) costs one process and not the server. The server sends the text and the level's data and gets the whole
// RunResult back; it enforces two limits by killing the process: one for reading and compiling (the spell is too
// complicated) and one for running (TimedOut).
// A fresh runner needs more than a second to load and warm up the compiler. It does that before it writes
// WorkerProtocol.Ready, and the 5 s for reading a spell start only after Ready, so starting a runner (or many at once)
// never makes a correct spell "too complicated"; the start has a generous limit of its own, and missing it is an engine
// fault. The runner then writes WorkerProtocol.Started once it has read a request: a death before that is the runner
// being broken (an engine fault, loud), a death after it with no reply is the player's spell (a blown stack).
// Warm runners wait in a small pool that is refilled in the background whenever one is taken. A runner goes back to
// the pool only after a run that ended normally and left little memory behind, and is replaced after MaxRunsPerWorker runs.
internal sealed class OutOfProcessExecutor(string? workerPath = null) : IDisposable
{
    private const int MaxReplyBytes = 16 * 1024 * 1024;
    private const int MaxErrorTextChars = 2000;
    private const int MaxRunsPerWorker = 50;
    private const int PoolSize = 2;
    private const long MaxPrivateBytesToReuse = 300L * 1024 * 1024;

    private static readonly string DefaultWorkerPath = Path.Combine(
        AppContext.BaseDirectory,
        OperatingSystem.IsWindows() ? "CodeQuest.Runner.exe" : "CodeQuest.Runner");

    private static readonly TimeSpan StartUpLimit = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan CompileLimit = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan RunLimit = TimeSpan.FromSeconds(3);

    private readonly string _workerPath = workerPath ?? DefaultWorkerPath;
    private readonly object _gate = new();
    private readonly ConcurrentQueue<Worker> _pool = new();
    private readonly HashSet<Worker> _all = [];
    private int _starting;
    private bool _disposed;

    // The executor every runner built without an explicit one shares, so the process keeps one pool, not one per runner object.
    internal static OutOfProcessExecutor Shared { get; } = new();

    // The process of the latest run, so a test can check that a timed-out one was killed.
    internal int? LastWorkerId { get; private set; }

    // Every runner process this executor has alive (warm, starting or running a spell).
    internal IReadOnlyList<int> WorkerIds
    {
        get
        {
            lock (_gate)
            {
                return _all.Select(worker => worker.Id).ToList();
            }
        }
    }

    // For tests that time a run: waits until the pool is full, so runners still warming up are not competing for the CPU.
    internal async Task WaitUntilPoolIsWarmAsync()
    {
        while (true)
        {
            lock (_gate)
            {
                if (_pool.Count >= PoolSize && _starting == 0)
                {
                    return;
                }
            }

            await Task.Delay(50);
        }
    }

    public async Task<RunResult> ExecuteAsync(RunRequest request, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!File.Exists(_workerPath))
        {
            throw new FileNotFoundException($"The runner process was not found next to the application: {_workerPath}", _workerPath);
        }

        var (worker, wasWarm) = Take();
        var attempt = await RunOn(worker, request, cancellationToken);

        // A warm runner that died while idle fails before it reads anything; a fresh one gets the run instead.
        if (attempt.NotStarted && wasWarm)
        {
            attempt = await RunOn(StartTracked(), request, cancellationToken);
        }

        return attempt.NotStarted
            ? throw new InvalidOperationException($"The runner process failed before reading the spell: {attempt.FaultText}")
            : attempt.Result!;
    }

    // Kills every runner, also the ones in the middle of a run: none of them goes back to the pool afterwards.
    public void Dispose()
    {
        Worker[] workers;
        lock (_gate)
        {
            _disposed = true;
            workers = [.. _all];
            _all.Clear();
        }

        foreach (var worker in workers)
        {
            worker.Kill();
        }
    }

    private (Worker Worker, bool WasWarm) Take()
    {
        while (_pool.TryDequeue(out var warm))
        {
            if (!warm.HasExited)
            {
                // One warm runner is borrowed and comes back after its run; only a pool that is really running low is refilled.
                if (_pool.Count < PoolSize - 1)
                {
                    Refill();
                }

                return (warm, true);
            }

            Discard(warm);
        }

        var fresh = StartTracked();
        Refill();
        return (fresh, false);
    }

    private Worker StartTracked()
    {
        var worker = Worker.Start(_workerPath);
        lock (_gate)
        {
            if (!_disposed)
            {
                _all.Add(worker);
                return worker;
            }
        }

        worker.Kill();
        throw new ObjectDisposedException(nameof(OutOfProcessExecutor));
    }

    private void Discard(Worker worker)
    {
        lock (_gate)
        {
            _all.Remove(worker);
        }

        worker.Kill();
    }

    // Starts runners in the background until the pool (counting the ones still starting) is full again.
    private void Refill()
    {
        int missing;
        lock (_gate)
        {
            missing = _disposed ? 0 : Math.Max(0, PoolSize - _pool.Count - _starting);
            _starting += missing;
        }

        for (var i = 0; i < missing; i++)
        {
            _ = Task.Run(StartPooledAsync);
        }
    }

    // A runner that cannot start is only noticed by the run that needs one (an engine fault, loud); here it is dropped.
    private async Task StartPooledAsync()
    {
        Worker? worker = null;
        try
        {
            worker = StartTracked();
            if (await worker.Ready)
            {
                lock (_gate)
                {
                    if (!_disposed && _pool.Count < PoolSize)
                    {
                        _pool.Enqueue(worker);
                        worker = null;
                    }
                }
            }
        }
        catch (Exception exception) when (exception is ObjectDisposedException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // Disposed meanwhile, or the process could not start.
        }
        finally
        {
            lock (_gate)
            {
                _starting--;
            }

            if (worker is not null)
            {
                Discard(worker);
            }
        }
    }

    private sealed record Attempt(RunResult? Result, bool NotStarted, string? FaultText);

    private async Task<Attempt> RunOn(Worker worker, RunRequest request, CancellationToken cancellationToken)
    {
        LastWorkerId = worker.Id;
        var running = false;
        var reusable = false;
        try
        {
            if (!await WaitUntilReady(worker, cancellationToken))
            {
                return new Attempt(null, true, await worker.ExitReportAsync(cancellationToken));
            }

            worker.ClearErrorText();
            using var compileLimit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            compileLimit.CancelAfter(CompileLimit);
            var compiled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var reading = OnItsOwnThread(() => ReadReply(worker.Output, compiled));
            var sent = await OnItsOwnThread(() => worker.Send(request)).WaitAsync(compileLimit.Token);
            await compiled.Task.WaitAsync(compileLimit.Token);

            running = true;
            using var runLimit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            runLimit.CancelAfter(RunLimit);
            var reply = await reading.WaitAsync(runLimit.Token);
            if (reply.TooBig)
            {
                return new Attempt(new RuntimeError(PlayerMessages.ResultTooBig, "The runner's reply went over the size limit.", null), false, null);
            }

            if (!sent || !reply.Started)
            {
                return new Attempt(null, true, await worker.ExitReportAsync(runLimit.Token));
            }

            if (reply.Garbled)
            {
                throw new InvalidOperationException($"The runner process sent bytes that are not part of the protocol: {worker.ErrorText}");
            }

            var answer = reply.Body is null ? null : WorkerProtocol.ReadReply(reply.Body)
                ?? throw new InvalidOperationException($"The runner process sent a reply that could not be read: {worker.ErrorText}");
            reusable = answer is { Result: not null } && worker.PrivateBytes() < MaxPrivateBytesToReuse;
            return new Attempt(ToResult(answer), false, null);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new Attempt(running ? new TimedOut() : new CodeRejected(PlayerMessages.SpellTooComplicated, null), false, null);
        }
        finally
        {
            await Retire(worker, reusable);
        }
    }

    // False when the runner died before it was ready; a runner that is not ready in StartUpLimit is an engine fault.
    private static async Task<bool> WaitUntilReady(Worker worker, CancellationToken cancellationToken)
    {
        using var startUp = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        startUp.CancelAfter(StartUpLimit);
        try
        {
            return await worker.Ready.WaitAsync(startUp.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new InvalidOperationException($"The runner process was not ready after {StartUpLimit.TotalSeconds:F0} s.");
        }
    }

    private async Task Retire(Worker worker, bool reusable)
    {
        worker.Runs++;
        lock (_gate)
        {
            if (reusable && !_disposed && worker.Runs < MaxRunsPerWorker && _pool.Count < PoolSize)
            {
                _pool.Enqueue(worker);
                return;
            }

            _all.Remove(worker);
        }

        await worker.KillAsync();
        Refill();
    }

    // What the runner wrote: whether it started, and its reply (null when it died, or past the size cap).
    internal sealed record RunnerOutput(bool Started, byte[]? Body, bool TooBig, bool Garbled = false);

    // The pipes of a redirected process are synchronous handles on Windows: an async read would hold a thread-pool
    // thread for the whole run, and enough busy runs would starve the pool (a correct run would then time out).
    // So each blocking pipe operation gets a thread of its own, which killing the process ends.
    private static Task<T> OnItsOwnThread<T>(Func<T> work) =>
        Task.Factory.StartNew(work, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    private static Task OnItsOwnThread(Action work) =>
        Task.Factory.StartNew(work, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    // The two marker bytes, then one frame. The frame's size is checked before it is read, so a reply cannot eat the
    // server's memory. `compiled` is completed when the runner is done reading the spell, or when it is gone.
    // Bytes that are not part of the protocol are reported at once (Garbled), not waited out.
    internal static RunnerOutput ReadReply(Stream source, TaskCompletionSource compiled)
    {
        try
        {
            if (source.ReadByte() != WorkerProtocol.Started)
            {
                return new RunnerOutput(false, null, false);
            }

            switch (source.ReadByte())
            {
                case -1:
                    return new RunnerOutput(true, null, false);
                case WorkerProtocol.Compiled:
                    break;
                default:
                    return new RunnerOutput(true, null, false, Garbled: true);
            }

            compiled.TrySetResult();
            return WorkerProtocol.ReadFrameLength(source) switch
            {
                null => new RunnerOutput(true, null, false),
                < 0 => new RunnerOutput(true, null, false, Garbled: true),
                > MaxReplyBytes => new RunnerOutput(true, null, true),
                int length => new RunnerOutput(true, WorkerProtocol.ReadFrameBody(source, length), false),
            };
        }
        catch (EndOfStreamException)
        {
            return new RunnerOutput(true, null, false);
        }
        finally
        {
            compiled.TrySetResult();
        }
    }

    // No reply after the runner had started means the process died on its own: only a stack overflow or a crash does that to a run.
    private static RunResult ToResult(WorkerReply? reply) => reply switch
    {
        { EngineError: { } error } => throw new InvalidOperationException(error),
        { Result: { } result } => result,
        _ => new RuntimeError(PlayerMessages.StackBlown, "The runner process ended without a result.", null),
    };

    private sealed class Worker
    {
        private readonly Process _process;
        private readonly object _errorLock = new();
        private readonly StringBuilder _errorText = new();
        private readonly Task _errorDrained;
        private int _killed;

        private Worker(Process process)
        {
            _process = process;
            Id = process.Id;
            Ready = OnItsOwnThread(ReadReadyMarker);
            _errorDrained = OnItsOwnThread(DrainErrorText);
        }

        public int Id { get; }

        public int Runs { get; set; }

        // True once the runner has written WorkerProtocol.Ready; false when it died first.
        public Task<bool> Ready { get; }

        public Stream Output => _process.StandardOutput.BaseStream;

        public bool HasExited => Volatile.Read(ref _killed) == 1 || _process.HasExited;

        // What it has written to stderr since the last ClearErrorText: engine errors must not quote an earlier player's text.
        public string ErrorText
        {
            get
            {
                lock (_errorLock)
                {
                    return _errorText.ToString().Trim();
                }
            }
        }

        public static Worker Start(string path) => new(Process.Start(new ProcessStartInfo(path)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        })!);

        public void ClearErrorText()
        {
            lock (_errorLock)
            {
                _errorText.Clear();
            }
        }

        // A worker that died before reading everything closes the pipe; its exit code and stderr explain why.
        public bool Send(RunRequest request)
        {
            try
            {
                WorkerProtocol.WriteRequest(_process.StandardInput.BaseStream, request);
                return true;
            }
            catch (IOException)
            {
                return false;
            }
        }

        public long PrivateBytes()
        {
            try
            {
                _process.Refresh();
                return _process.PrivateMemorySize64;
            }
            catch (InvalidOperationException)
            {
                return long.MaxValue;
            }
        }

        public async Task<string> ExitReportAsync(CancellationToken cancellationToken)
        {
            await _process.WaitForExitAsync(cancellationToken);
            await _errorDrained.WaitAsync(cancellationToken);
            return $"exit code {_process.ExitCode}: {ErrorText}";
        }

        public void Kill() => KillAsync().GetAwaiter().GetResult();

        public async Task KillAsync()
        {
            if (Interlocked.Exchange(ref _killed, 1) == 1)
            {
                return;
            }

            try
            {
                if (!_process.HasExited)
                {
                    _process.Kill(entireProcessTree: true);
                }
            }
            catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception or AggregateException)
            {
                // It exited by itself between the check and the kill, or part of its tree could not be ended.
            }

            await _process.WaitForExitAsync();
            _process.Dispose();
        }

        private bool ReadReadyMarker()
        {
            try
            {
                return Output.ReadByte() == WorkerProtocol.Ready;
            }
            catch (IOException)
            {
                return false;
            }
        }

        // Drains stderr to the end (a full pipe would block the runner) but keeps only the start of what a run wrote.
        private void DrainErrorText()
        {
            var buffer = new char[1024];
            int read;
            while ((read = _process.StandardError.Read(buffer)) > 0)
            {
                lock (_errorLock)
                {
                    _errorText.Append(buffer, 0, Math.Min(read, Math.Max(0, MaxErrorTextChars - _errorText.Length)));
                }
            }
        }
    }
}
