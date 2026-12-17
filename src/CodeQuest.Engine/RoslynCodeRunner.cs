using CodeQuest.Core;
using CodeQuest.Core.Running;

namespace CodeQuest.Engine;

// The server only checks the length of the player's text. Reading it (precheck, parse, static checks, statement
// count, compile) and running it all happen in a runner process, which the executor kills when it runs out of time.
public sealed class RoslynCodeRunner : ICodeRunner, ICodeCompleter
{
    internal const string ValidationTypeName = "Validation";
    internal const string ValidationMethodName = "Run";

    private readonly OutOfProcessExecutor _executor;

    public RoslynCodeRunner()
        : this(OutOfProcessExecutor.Shared)
    {
    }

    internal RoslynCodeRunner(OutOfProcessExecutor executor) => _executor = executor;

    internal int? LastWorkerId => _executor.LastWorkerId;

    // Starts the warm runners in the background (call once at start-up), so suggestions work before the first run.
    public void WarmUp() => _executor.WarmUp();

    public async Task<RunResult> RunAsync(RunRequest request, Language language, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return PlayerCodePrecheck.CheckLength(request.PlayerCode)
            ?? await _executor.ExecuteAsync(request, cancellationToken);
    }

    public Task<IReadOnlyList<CompletionItem>> CompleteAsync(CompletionRequest request, CancellationToken cancellationToken) =>
        _executor.CompleteAsync(request, cancellationToken);
}
