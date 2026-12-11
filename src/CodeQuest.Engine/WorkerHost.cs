namespace CodeQuest.Engine;

// The runner process: reads one request, runs it, writes one reply. A stack overflow or a failure in library
// code ends this process, never the server's.
public static class WorkerHost
{
    // The server kills a run after 3 s; this only ends a worker whose server died.
    private static readonly TimeSpan OrphanLimit = TimeSpan.FromSeconds(15);

    public static int Run(Stream input, Stream output)
    {
        // Console writes by the player go nowhere: stdout carries the reply and nothing else.
        Console.SetOut(TextWriter.Null);
        using var watchdog = new Timer(_ => Environment.Exit(1), null, OrphanLimit, Timeout.InfiniteTimeSpan);
        var request = WorkerProtocol.ReadRequest(input);
        output.WriteByte(WorkerProtocol.Started);
        output.Flush();
        WorkerReply? reply = null;

        // A dedicated thread, as the in-process executor used, so the player's stack budget stays the same.
        var thread = new Thread(() => reply = ExecuteSafely(request));
        thread.Start();
        thread.Join();

        WorkerProtocol.WriteReply(output, reply!);
        return 0;
    }

    private static WorkerReply ExecuteSafely(WorkerRequest request)
    {
        try
        {
            return new WorkerReply(PlayerExecutor.Execute(request), null);
        }
        catch (Exception exception)
        {
            // The player's own failures are classified inside; what reaches here is a fault of the engine or the level.
            return new WorkerReply(null, exception.Message);
        }
    }
}
