using System.Diagnostics;
using System.Text;
using CodeQuest.Core.Running;

namespace CodeQuest.Engine;

// Reads, compiles and runs the player's code in a runner process, so whatever kills it (a stack overflow in the
// compiler or in library code, FailFast) or never ends (a loop the guard cannot see, a spell that takes minutes to
// compile) costs one process and not the server. The server sends the text and the level's data and gets the whole
// RunResult back; it enforces two limits by killing the process: one for reading and compiling (the spell is too
// complicated) and one for running (TimedOut).
// The runner writes WorkerProtocol.Started once it has read the request: a death before that is the runner
// being broken (an engine fault, loud), a death after it with no reply is the player's spell (a blown stack).
// A fresh runner needs more than a second to load and JIT the compiler, so one runner is kept warm and reused:
// it goes back to the slot only after a run that ended normally, and is replaced after MaxRunsPerWorker runs.
internal sealed class OutOfProcessExecutor(string? workerPath = null) : IDisposable
{
    private const int MaxReplyBytes = 16 * 1024 * 1024;
    private const int MaxErrorTextChars = 2000;
    private const int MaxRunsPerWorker = 50;

    private static readonly string DefaultWorkerPath = Path.Combine(
        AppContext.BaseDirectory,
        OperatingSystem.IsWindows() ? "CodeQuest.Runner.exe" : "CodeQuest.Runner");

    private static readonly TimeSpan CompileLimit = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan RunLimit = TimeSpan.FromSeconds(3);

    private readonly string _workerPath = workerPath ?? DefaultWorkerPath;
    private Worker? _warm;

    // The executor every runner built without an explicit one shares, so the process keeps one warm runner and not one per runner object.
    internal static OutOfProcessExecutor Shared { get; } = new();

    // The process of the latest run, so a test can check that a timed-out one was killed.
    internal int? LastWorkerId { get; private set; }

    public async Task<RunResult> ExecuteAsync(RunRequest request, CancellationToken cancellationToken)
    {
        if (!File.Exists(_workerPath))
        {
            throw new FileNotFoundException($"The runner process was not found next to the application: {_workerPath}", _workerPath);
        }

        var worker = TakeWarm();
        var wasWarm = worker.Runs > 0;
        var attempt = await RunOn(worker, request, cancellationToken);

        // A warm runner that died while idle fails before it reads anything; a fresh one gets the run instead.
        if (attempt.NotStarted && wasWarm)
        {
            attempt = await RunOn(Worker.Start(_workerPath), request, cancellationToken);
        }

        return attempt.NotStarted
            ? throw new InvalidOperationException($"The runner process failed before reading the spell: {attempt.FaultText}")
            : attempt.Result!;
    }

    public void Dispose() => Interlocked.Exchange(ref _warm, null)?.Kill();

    private Worker TakeWarm()
    {
        var worker = Interlocked.Exchange(ref _warm, null);
        if (worker is { HasExited: false })
        {
            return worker;
        }

        worker?.Kill();
        return Worker.Start(_workerPath);
    }

    private sealed record Attempt(RunResult? Result, bool NotStarted, string? FaultText);

    private async Task<Attempt> RunOn(Worker worker, RunRequest request, CancellationToken cancellationToken)
    {
        LastWorkerId = worker.Id;
        var running = false;
        var reusable = false;
        try
        {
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

            var answer = reply.Body is null ? null : WorkerProtocol.ReadReply(reply.Body);
            reusable = answer is { Result: not null };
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

    private async Task Retire(Worker worker, bool reusable)
    {
        worker.Runs++;
        if (reusable && worker.Runs < MaxRunsPerWorker && Interlocked.CompareExchange(ref _warm, worker, null) is null)
        {
            return;
        }

        await worker.KillAsync();
    }

    // What the runner wrote: whether it started, and its reply (null when it died, or past the size cap).
    private sealed record RunnerOutput(bool Started, byte[]? Body, bool TooBig);

    // The pipes of a redirected process are synchronous handles on Windows: an async read would hold a thread-pool
    // thread for the whole run, and enough busy runs would starve the pool (a correct run would then time out).
    // So each blocking pipe operation gets a thread of its own, which killing the process ends.
    private static Task<T> OnItsOwnThread<T>(Func<T> work) =>
        Task.Factory.StartNew(work, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    // The two marker bytes, then one frame. The frame's size is checked before it is read, so a reply cannot eat the
    // server's memory. `compiled` is completed when the runner is done reading the spell, or when it is gone.
    private static RunnerOutput ReadReply(Stream source, TaskCompletionSource compiled)
    {
        try
        {
            if (source.ReadByte() != WorkerProtocol.Started)
            {
                return new RunnerOutput(false, null, false);
            }

            if (source.ReadByte() != WorkerProtocol.Compiled)
            {
                return new RunnerOutput(true, null, false);
            }

            compiled.TrySetResult();
            return WorkerProtocol.ReadFrameLength(source) switch
            {
                null or < 0 => new RunnerOutput(true, null, false),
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
        private readonly Task<string> _errorText;

        private Worker(Process process)
        {
            _process = process;
            _errorText = OnItsOwnThread(() => ReadErrorText(process.StandardError));
        }

        public int Runs { get; set; }

        public int Id => _process.Id;

        public Stream Output => _process.StandardOutput.BaseStream;

        public bool HasExited => _process.HasExited;

        public static Worker Start(string path) => new(Process.Start(new ProcessStartInfo(path)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        })!);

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

        public async Task<string> ExitReportAsync(CancellationToken cancellationToken)
        {
            await _process.WaitForExitAsync(cancellationToken);
            return $"exit code {_process.ExitCode}: {await _errorText.WaitAsync(cancellationToken)}";
        }

        public void Kill() => KillAsync().GetAwaiter().GetResult();

        public async Task KillAsync()
        {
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

        // Drains stderr to the end (a full pipe would block the runner) but keeps only the start of it.
        private static string ReadErrorText(StreamReader stderr)
        {
            var kept = new StringBuilder();
            var buffer = new char[1024];
            int read;
            while ((read = stderr.Read(buffer)) > 0)
            {
                kept.Append(buffer, 0, Math.Min(read, Math.Max(0, MaxErrorTextChars - kept.Length)));
            }

            return kept.ToString().Trim();
        }
    }
}
