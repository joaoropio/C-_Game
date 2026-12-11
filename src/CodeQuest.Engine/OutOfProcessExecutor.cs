using System.Diagnostics;
using CodeQuest.Core.Running;

namespace CodeQuest.Engine;

// Runs a compiled player assembly in a runner process, so whatever kills it (a stack overflow in library
// code, FailFast) or never ends (a loop the guard cannot see) costs one process and not the server.
internal sealed class OutOfProcessExecutor
{
    private static readonly string WorkerPath = Path.Combine(
        AppContext.BaseDirectory,
        OperatingSystem.IsWindows() ? "CodeQuest.Runner.exe" : "CodeQuest.Runner");

    private static readonly TimeSpan WallClockLimit = TimeSpan.FromSeconds(3);

    // The process of the latest run, so a test can check that a timed-out one was killed.
    internal int? LastWorkerId { get; private set; }

    public async Task<RunResult> ExecuteAsync(WorkerRequest request, CancellationToken cancellationToken)
    {
        if (!File.Exists(WorkerPath))
        {
            throw new FileNotFoundException($"The runner process was not found next to the application: {WorkerPath}", WorkerPath);
        }

        using var worker = Process.Start(new ProcessStartInfo(WorkerPath)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        })!;
        LastWorkerId = worker.Id;

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(WallClockLimit);
        try
        {
            var output = new MemoryStream();
            var reading = worker.StandardOutput.BaseStream.CopyToAsync(output, limit.Token);
            await SendAsync(worker, request);
            await reading;
            await worker.WaitForExitAsync(limit.Token);
            return ToResult(WorkerProtocol.ReadReply(output.ToArray()));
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

    // A worker that already died (before reading everything) closes the pipe; its exit explains why.
    private static async Task SendAsync(Process worker, WorkerRequest request)
    {
        try
        {
            WorkerProtocol.WriteRequest(worker.StandardInput.BaseStream, request);
            await worker.StandardInput.BaseStream.FlushAsync();
            worker.StandardInput.Close();
        }
        catch (IOException)
        {
        }
    }

    // No reply means the process died on its own: only a stack overflow or a crash does that to a run.
    private static RunResult ToResult(WorkerReply? reply) => reply switch
    {
        { EngineError: { } error } => throw new InvalidOperationException(error),
        { Result: { } result } => result,
        _ => new RuntimeError(PlayerMessages.StackBlown, "The runner process ended without a result.", null),
    };

    private static async Task KillAsync(Process worker)
    {
        if (!worker.HasExited)
        {
            worker.Kill(entireProcessTree: true);
        }

        await worker.WaitForExitAsync();
    }
}
