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

        CompileOutcome outcome;
        try
        {
            outcome = await Bounded(() => _compiler.Compile(request), cancellationToken);
        }
        catch (CompileBudgetExceededException)
        {
            return new CodeRejected(PlayerMessages.SpellTooComplicated, null);
        }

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
        if (result is not Passed passed)
        {
            return result;
        }

        try
        {
            return passed with { StatementCount = await Bounded(() => StatementCounter.Count(request.PlayerCode, outcome.Scope), cancellationToken) };
        }
        catch (CompileBudgetExceededException)
        {
            return new CodeRejected(PlayerMessages.SpellTooComplicated, null);
        }
    }

    // Roslyn's parser and binder recurse once per level of nesting, and a stack overflow cannot be caught: it would
    // end the server. So parsing, every static check and the compile run on a thread with a large stack, as the
    // worker does for the player's code. The work also gets a time budget: the token reaches every Roslyn call (see
    // CompileBudget), and the caller stops waiting when it runs out, even if Roslyn is deep inside one call and only
    // notices later. Only the user's own cancellation is rethrown.
    private static async Task<T> Bounded<T>(Func<T> work, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        budget.CancelAfter(CompileBudget.Limit);
        var token = budget.Token;
        var finished = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(
            () =>
            {
                CompileBudget.BindToThisThread(token);
                try
                {
                    finished.TrySetResult(work());
                }
                catch (OperationCanceledException)
                {
                    finished.TrySetCanceled();
                }
                catch (Exception exception)
                {
                    finished.TrySetException(exception);
                }
            },
            CompileStackBytes)
        {
            IsBackground = true,
        };
        thread.Start();
        try
        {
            return await finished.Task.WaitAsync(token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new CompileBudgetExceededException();
        }
    }
}

internal sealed class CompileBudgetExceededException : Exception
{
}
