using CodeQuest.Core;
using CodeQuest.Core.Running;

namespace CodeQuest.Engine;

// Compiles and checks in this process; only the execution of the compiled spell goes to a runner process.
public sealed class RoslynCodeRunner : ICodeRunner
{
    internal const string ValidationTypeName = "Validation";
    internal const string ValidationMethodName = "Run";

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

        var outcome = _compiler.Compile(request);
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
            ? passed with { StatementCount = StatementCounter.Count(request.PlayerCode, outcome.Scope) }
            : result;
    }
}
