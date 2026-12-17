using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using CodeQuest.Core.Running;

namespace CodeQuest.Engine;

// Reads, compiles and runs the player's code in a runner process, so whatever kills it (a stack overflow in the
// compiler or in library code, FailFast) or never ends (a loop the guard cannot see, a spell that takes minutes to
// compile) costs one process and not the server. The server sends the text and the level's data and gets the whole
// RunResult back; it enforces two limits by killing the process: one for reading and compiling (the spell is too
// complicated: 5 s of the runner's CPU time, so a busy machine does not count against the player, plus a wall-clock
// backstop) and one for running (TimedOut: 3 s of CPU, 30 s of wall-clock).
// A fresh runner needs more than a second to load and warm up the compiler. It does that before it writes
// WorkerProtocol.Ready, and the 5 s for reading a spell start only after Ready, so starting a runner (or many at once)
// never makes a correct spell "too complicated"; the start has a generous limit of its own, and missing it is answered as
// "the server is busy" (and logged). The runner then writes WorkerProtocol.Started once it has read a request: a death before that is the runner
// being broken (an engine fault, loud), a death after it with no reply is the player's spell (a blown stack).
// Warm runners wait in a small pool that is refilled in the background whenever one is taken. A runner goes back to
// the pool only after a run that ended normally and left little memory behind, and is replaced after MaxRunsPerWorker runs.
internal sealed class OutOfProcessExecutor(string? workerPath = null, TimeSpan? startUpLimit = null, TimeSpan? runWallLimit = null) : IDisposable
{
    private const int MaxReplyBytes = 16 * 1024 * 1024;
    private const int MaxErrorTextChars = 2000;
    private const int MaxRunsPerWorker = 50;
    private const int PoolSize = 2;
    private const long MaxPrivateBytesToReuse = 300L * 1024 * 1024;

    private static readonly string DefaultWorkerPath = Path.Combine(
        AppContext.BaseDirectory,
        OperatingSystem.IsWindows() ? "CodeQuest.Runner.exe" : "CodeQuest.Runner");

    private static readonly TimeSpan DefaultStartUpLimit = TimeSpan.FromSeconds(30);
    // Both phases are limited by the runner's own CPU time, so a busy machine never makes a correct spell "too complicated"
    // or "too slow" (the player code cannot block without burning CPU); the wall-clock limit only catches a runner that is
    // stuck without burning any.
    // ExitGrace: how long the output of a runner that has already exited may take to end before that is reported as a fault.
    internal sealed record Limits(TimeSpan Cpu, TimeSpan Wall, TimeSpan ExitGrace);

    private static readonly Limits CompileLimits = new(TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(5));
    private static readonly Limits RunLimits = new(TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(5));
    // A keystroke is answered in a moment or not at all: 2 s of the runner's CPU time, 10 s of wall-clock, over the whole request.
    private static readonly Limits CompletionLimits = new(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(5));
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(50);

    // How long a runner that broke the protocol gets to exit on its own before it is killed to report on it.
    private static readonly TimeSpan ExitReportLimit = TimeSpan.FromSeconds(5);

    private readonly string _workerPath = workerPath ?? DefaultWorkerPath;
    private readonly TimeSpan _startUpLimit = startUpLimit ?? DefaultStartUpLimit;
    private readonly Limits _runLimits = runWallLimit is { } wallLimit ? RunLimits with { Wall = wallLimit } : RunLimits;
    private readonly object _gate = new();
    private readonly ConcurrentQueue<Worker> _pool = new();
    private readonly HashSet<Worker> _all = [];
    private int _starting;
    private int _poolStartFailureLogged;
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

    // Suggestions for the cursor, computed in a runner like a run is. A keystroke never costs a runner: it only borrows a warm
    // idle one, and only when another warm one is left for the runs; otherwise the answer is an empty list at once.
    // Whatever goes wrong (a limit, a dead runner, an engine error, a spell too long) is an empty list, and the runner is
    // retired as after a run; only cancellation throws.
    public async Task<IReadOnlyList<CompletionItem>> CompleteAsync(CompletionRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (request.PlayerCode.Length > PlayerCodePrecheck.MaxLength || _disposed)
        {
            return [];
        }

        if (TakeSpareWarm() is not { } worker)
        {
            return [];
        }

        // The borrowed runner finishes its request in the background, bound by the completion limits, and goes back to the
        // pool by the usual rules; a caller that is superseded (cancelled) is answered at once and costs no process.
        return await AnswerOn(worker, request).WaitAsync(cancellationToken);
    }

    private async Task<IReadOnlyList<CompletionItem>> AnswerOn(Worker worker, CompletionRequest request)
    {
        try
        {
            return await CompleteOn(worker, request, CancellationToken.None);
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"[CodeQuest] Completion failed and answered nothing: {exception.Message}");
            return [];
        }
    }

    // A warm runner for a completion, only if the pool would still hold one for a run afterwards.
    private Worker? TakeSpareWarm()
    {
        Worker? warm;
        lock (_gate)
        {
            if (_disposed || _pool.Count < 2 || !_pool.TryDequeue(out warm))
            {
                return null;
            }
        }

        if (!warm.HasExited)
        {
            return warm;
        }

        Discard(warm);
        Refill();
        return null;
    }

    // The runner of the latest completion, so a test can check what became of it.
    internal int? LastCompletionWorkerId { get; private set; }

    private async Task<IReadOnlyList<CompletionItem>> CompleteOn(Worker worker, CompletionRequest request, CancellationToken cancellationToken)
    {
        LastCompletionWorkerId = worker.Id;
        var reusable = false;
        try
        {
            worker.ClearErrorText();
            var cpuBefore = worker.CpuTime();
            var reading = OnItsOwnThread(() => ReadReply(worker.Output, new TaskCompletionSource()));
            var sending = OnItsOwnThread(() => worker.Send(new WorkerRequest(null, request)));
            if (!await FinishesInTime(Task.WhenAll(sending, reading), worker.CpuTime, () => worker.HasExited, cpuBefore, CompletionLimits, cancellationToken))
            {
                Console.Error.WriteLine("[CodeQuest] A completion went over its limit (runner killed); it answered nothing.");
                return [];
            }

            var reply = await reading;
            if (!await sending || !reply.Started)
            {
                Console.Error.WriteLine($"[CodeQuest] A runner died before it answered a completion: {await worker.ExitReportAsync(cancellationToken)}");
                return [];
            }

            var answer = reply is { Garbled: false, TooBig: false, Body: { } body } ? WorkerProtocol.ReadReply(body) : null;
            if (answer?.EngineError is { } engineError)
            {
                Console.Error.WriteLine($"[CodeQuest] Completion hit an engine error and answered nothing: {engineError}");
            }

            reusable = answer is { Completions: not null, HitMemoryLimit: false, EngineError: null } && worker.PrivateBytes() < MaxPrivateBytesToReuse;
            return answer?.Completions ?? [];
        }
        finally
        {
            await Retire(worker, reusable, countsAsRun: false);
        }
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

    // Fills the pool before the first run, so the editor can ask for suggestions from the first keystroke (a completion never starts a runner itself).
    internal void WarmUp() => Refill();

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
            // Disposed meanwhile, or the process could not start: the run that needs a runner reports it loudly; here it is logged once.
            if (!_disposed && Interlocked.Exchange(ref _poolStartFailureLogged, 1) == 0)
            {
                Console.Error.WriteLine($"[CodeQuest] A warm runner could not start: {exception.Message}");
            }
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
        var reusable = false;
        try
        {
            switch (await WaitUntilReady(worker, cancellationToken))
            {
                case Readiness.Died:
                    return new Attempt(null, true, await worker.ExitReportAsync(cancellationToken));
                case Readiness.TooSlow:
                    Console.Error.WriteLine($"[CodeQuest] A runner process was not ready after {_startUpLimit.TotalSeconds:F0} s (killed); the player was told the server is busy.");
                    return new Attempt(new ServerBusy(), false, null);
            }

            worker.ClearErrorText();
            var cpuBefore = worker.CpuTime();
            var compiled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var reading = OnItsOwnThread(() => ReadReply(worker.Output, compiled));
            var sending = OnItsOwnThread(() => worker.Send(new WorkerRequest(request, null)));
            if (!await FinishesInTime(Task.WhenAll(sending, compiled.Task), worker.CpuTime, () => worker.HasExited, cpuBefore, CompileLimits, cancellationToken))
            {
                return new Attempt(new CodeRejected(PlayerMessages.SpellTooComplicated, null), false, null);
            }

            var sent = await sending;

            if (!await FinishesInTime(reading, worker.CpuTime, () => worker.HasExited, worker.CpuTime(), _runLimits, cancellationToken))
            {
                return new Attempt(new TimedOut(), false, null);
            }

            var reply = await reading;
            if (reply.TooBig)
            {
                return new Attempt(new RuntimeError(PlayerMessages.ResultTooBig, "The runner's reply went over the size limit.", null), false, null);
            }

            if (!sent || !reply.Started)
            {
                return new Attempt(null, true, await worker.ExitReportAsync(cancellationToken));
            }

            if (reply.Garbled)
            {
                throw new InvalidOperationException($"The runner process sent bytes that are not part of the protocol: {worker.ErrorText}");
            }

            var answer = reply.Body is null ? null : WorkerProtocol.ReadReply(reply.Body)
                ?? throw new InvalidOperationException($"The runner process sent a reply that could not be read: {worker.ErrorText}");
            reusable = answer is { Result: not null, HitMemoryLimit: false } && worker.PrivateBytes() < MaxPrivateBytesToReuse;
            return new Attempt(ToResult(answer), false, null);
        }
        finally
        {
            await Retire(worker, reusable);
        }
    }

    private enum Readiness { Ready, Died, TooSlow }

    // A runner that dies before it is ready is broken (loud); one that is only slow to start is the server being too busy.
    private async Task<Readiness> WaitUntilReady(Worker worker, CancellationToken cancellationToken)
    {
        using var startUp = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        startUp.CancelAfter(_startUpLimit);
        try
        {
            return await worker.Ready.WaitAsync(startUp.Token) ? Readiness.Ready : Readiness.Died;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return Readiness.TooSlow;
        }
    }

    // Waits for the runner to finish a phase. The limit is the CPU time the runner uses meanwhile (sampled), with a
    // wall-clock backstop that is generous because a starved runner is slow, not stuck; false when either ran out.
    // A runner that has exited is never called too slow: its output must end by itself (a fault if it does not).
    // A cancelled caller gets the cancellation.
    internal static async Task<bool> FinishesInTime(
        Task work, Func<TimeSpan> cpuTime, Func<bool> hasExited, TimeSpan cpuBefore, Limits limits, CancellationToken cancellationToken)
    {
        var wall = Stopwatch.StartNew();
        Stopwatch? deadFor = null;
        while (!work.IsCompleted)
        {
            await Task.WhenAny(work, Task.Delay(PollInterval, cancellationToken));
            cancellationToken.ThrowIfCancellationRequested();
            if (work.IsCompleted)
            {
                break;
            }

            if (hasExited())
            {
                deadFor ??= Stopwatch.StartNew();
                if (deadFor.Elapsed > limits.ExitGrace)
                {
                    throw new InvalidOperationException("The runner process exited but its output did not end.");
                }

                continue;
            }

            if (cpuTime() - cpuBefore > limits.Cpu || wall.Elapsed > limits.Wall)
            {
                return false;
            }
        }

        await work;
        return true;
    }

    private async Task Retire(Worker worker, bool reusable, bool countsAsRun = true)
    {
        if (countsAsRun)
        {
            worker.Runs++;
        }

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

        public static Worker Start(string path)
        {
            var info = new ProcessStartInfo(path)
            {
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            // A hard limit on the GC heap (512 MB, hex): a spell that hoards memory gets an OutOfMemoryException in a
            // moment, instead of paging the machine until the CPU limit stops it.
            info.Environment["DOTNET_GCHeapHardLimit"] = "0x20000000";
            return new Worker(Process.Start(info)!);
        }

        public void ClearErrorText()
        {
            lock (_errorLock)
            {
                _errorText.Clear();
            }
        }

        // A worker that died before reading everything closes the pipe; its exit code and stderr explain why.
        public bool Send(WorkerRequest request)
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

        // CPU time the runner process has used so far; zero once it is gone (nothing is left to limit then).
        public TimeSpan CpuTime()
        {
            try
            {
                _process.Refresh();
                return _process.TotalProcessorTime;
            }
            catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                return TimeSpan.Zero;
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

        // Why the runner is broken. One that broke the protocol but stays alive is killed after ExitReportLimit, so it cannot hang the request.
        public async Task<string> ExitReportAsync(CancellationToken cancellationToken)
        {
            using var bound = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            bound.CancelAfter(ExitReportLimit);
            try
            {
                await _process.WaitForExitAsync(bound.Token);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                await KillAsync();
                return $"the process did not exit within {ExitReportLimit.TotalSeconds:F0} s and was killed: {ErrorText}";
            }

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
