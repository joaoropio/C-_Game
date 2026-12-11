using CodeQuest.Core;
using CodeQuest.Core.Running;

namespace CodeQuest.Engine;

// Compiles and checks in this process; only the execution of the compiled spell goes to a runner process.
public sealed class RoslynCodeRunner : ICodeRunner
{
    internal const string ValidationTypeName = "Validation";
    internal const string ValidationMethodName = "Run";

    private const int CompileStackBytes = 256 * 1024 * 1024;

    private readonly PlayerCompiler _compiler = new();
    private readonly OutOfProcessExecutor _executor;

    public RoslynCodeRunner()
        : this(new OutOfProcessExecutor())
    {
    }

    internal RoslynCodeRunner(OutOfProcessExecutor executor) => _executor = executor;

    internal int? LastWorkerId => _executor.LastWorkerId;

    public async Task<RunResult> RunAsync(RunRequest request, Language language, CancellationToken cancellationToken)
    {
        var rejected = PlayerCodePrecheck.Check(request.PlayerCode);
        if (rejected is not null)
        {
            return rejected;
        }

        var outcome = await OnLargeStack(() => _compiler.Compile(request), cancellationToken);
        if (outcome.Rejected is not null)
        {
            return outcome.Rejected;
        }

        if (outcome.Assembly is null || outcome.Pdb is null)
        {
            return new CompilationFailed(outcome.Errors);
        }

        var result = await _executor.ExecuteAsync(
            new WorkerRequest(outcome.Assembly, outcome.Pdb, outcome.PlayerLineOffset, outcome.PlayerLineCount),
            cancellationToken);
        return result is Passed passed
            ? passed with { StatementCount = await OnLargeStack(() => StatementCounter.Count(request.PlayerCode, outcome.Scope), cancellationToken) }
            : result;
    }

    // Roslyn's parser and binder recurse once per level of nesting, and a stack overflow cannot be caught: it would
    // end the server. So parsing, every static check and the compile run on a thread with a large stack, as the
    // worker does for the player's code. The thread itself cannot be cancelled; a cancelled caller just stops waiting.
    private static Task<T> OnLargeStack<T>(Func<T> work, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var finished = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(
            () =>
            {
                try
                {
                    finished.SetResult(work());
                }
                catch (Exception exception)
                {
                    finished.SetException(exception);
                }
            },
            CompileStackBytes)
        {
            IsBackground = true,
        };
        thread.Start();
        return finished.Task.WaitAsync(cancellationToken);
    }
}
