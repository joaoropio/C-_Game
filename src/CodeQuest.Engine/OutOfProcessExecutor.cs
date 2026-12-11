using System.Diagnostics;
using System.Text;
using CodeQuest.Core.Running;

namespace CodeQuest.Engine;

// Runs a compiled player assembly in a runner process, so whatever kills it (a stack overflow in library
// code, FailFast) or never ends (a loop the guard cannot see) costs one process and not the server.
// The runner writes WorkerProtocol.Started once it has read the request: a death before that is the runner
// being broken (an engine fault, loud), a death after it with no reply is the player's spell (a blown stack).
internal sealed class OutOfProcessExecutor(string? workerPath = null)
{
    private const int MaxReplyBytes = 16 * 1024 * 1024;
    private const int MaxErrorTextChars = 2000;

    private static readonly string DefaultWorkerPath = Path.Combine(
        AppContext.BaseDirectory,
        OperatingSystem.IsWindows() ? "CodeQuest.Runner.exe" : "CodeQuest.Runner");

    private static readonly TimeSpan WallClockLimit = TimeSpan.FromSeconds(3);

    private readonly string _workerPath = workerPath ?? DefaultWorkerPath;

    // The process of the latest run, so a test can check that a timed-out one was killed.
    internal int? LastWorkerId { get; private set; }

    public async Task<RunResult> ExecuteAsync(WorkerRequest request, CancellationToken cancellationToken)
    {
        if (!File.Exists(_workerPath))
        {
            throw new FileNotFoundException($"The runner process was not found next to the application: {_workerPath}", _workerPath);
        }

        using var worker = Process.Start(new ProcessStartInfo(_workerPath)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        })!;
        LastWorkerId = worker.Id;

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(WallClockLimit);
        try
        {
            var errorText = OnItsOwnThread(() => ReadErrorText(worker.StandardError));
            var reply = new MemoryStream();
            var reading = OnItsOwnThread(() => ReadCapped(worker.StandardOutput.BaseStream, reply));
            var sent = await OnItsOwnThread(() => Send(worker, request)).WaitAsync(limit.Token);
            if (await reading.WaitAsync(limit.Token))
            {
                return new RuntimeError(PlayerMessages.ResultTooBig, "The runner's reply went over the size limit.", null);
            }

            await worker.WaitForExitAsync(limit.Token);
            var bytes = reply.ToArray();
            if (!sent || bytes is not [WorkerProtocol.Started, ..])
            {
                throw new InvalidOperationException(
                    $"The runner process failed before running the spell (exit code {worker.ExitCode}): {await errorText.WaitAsync(limit.Token)}");
            }

            return ToResult(WorkerProtocol.ReadReply(bytes.AsSpan(1).ToArray()));
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new TimedOut();
        }
        finally
        {
            await KillAsync(worker);
        }
    }

    // The pipes of a redirected process are synchronous handles on Windows: an async read would hold a thread-pool
    // thread for the whole run, and enough busy runs would starve the pool (a correct run would then time out).
    // So each blocking pipe operation gets a thread of its own, which killing the process ends.
    private static Task<T> OnItsOwnThread<T>(Func<T> work) =>
        Task.Factory.StartNew(work, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    // A worker that died before reading everything closes the pipe; its exit code and stderr explain why.
    private static bool Send(Process worker, WorkerRequest request)
    {
        try
        {
            WorkerProtocol.WriteRequest(worker.StandardInput.BaseStream, request);
            worker.StandardInput.Close();
            return true;
        }
        catch (IOException)
        {
            return false;
        }
    }

    // True when the runner sent more than the cap: the rest is not read, so a reply cannot eat the server's memory.
    private static bool ReadCapped(Stream source, MemoryStream target)
    {
        var buffer = new byte[81920];
        int read;
        while ((read = source.Read(buffer)) > 0)
        {
            if (target.Length + read > MaxReplyBytes)
            {
                return true;
            }

            target.Write(buffer, 0, read);
        }

        return false;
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

    // No reply after the runner had started means the process died on its own: only a stack overflow or a crash does that to a run.
    private static RunResult ToResult(WorkerReply? reply) => reply switch
    {
        { EngineError: { } error } => throw new InvalidOperationException(error),
        { Result: { } result } => result,
        _ => new RuntimeError(PlayerMessages.StackBlown, "The runner process ended without a result.", null),
    };

    private static async Task KillAsync(Process worker)
    {
        try
        {
            if (!worker.HasExited)
            {
                worker.Kill(entireProcessTree: true);
            }
        }
        catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception or AggregateException)
        {
            // It exited by itself between the check and the kill, or part of its tree could not be ended.
        }

        await worker.WaitForExitAsync();
    }
}
