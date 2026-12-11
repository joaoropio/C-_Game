namespace CodeQuest.Engine;

// Compiling a spell can take minutes (a thousand-link `.Select` chain, deeply nested patterns), so compile and checks get a
// time budget. Roslyn takes a CancellationToken in nearly every call, but the checks are static helpers many calls deep:
// the token of the compile thread travels as ambient state instead of through every signature. The thread is dedicated
// to one compile (RoslynCodeRunner.Bounded), so the state cannot leak into another request.
internal static class CompileBudget
{
    public static readonly TimeSpan Limit = TimeSpan.FromSeconds(5);

    [ThreadStatic]
    private static CancellationToken _token;

    public static CancellationToken Token => _token;

    public static void BindToThisThread(CancellationToken token) => _token = token;

    // For our own loops over every node: a cheap point at which an exhausted budget stops the walk.
    public static void ThrowIfOver() => _token.ThrowIfCancellationRequested();
}
