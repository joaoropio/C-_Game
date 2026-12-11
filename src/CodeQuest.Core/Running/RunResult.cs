using System.Text.Json.Serialization;

namespace CodeQuest.Core.Running;

// The four outcomes of running code travel as JSON from the runner process back to the server.
[JsonDerivedType(typeof(ChecksFailed), "checksFailed")]
[JsonDerivedType(typeof(Passed), "passed")]
[JsonDerivedType(typeof(TimedOut), "timedOut")]
[JsonDerivedType(typeof(RuntimeError), "runtimeError")]
public abstract record RunResult;

public sealed record CodeRejected(LocalizedText Reason, int? Line) : RunResult;

public sealed record CompilationFailed(IReadOnlyList<CompilationError> Errors) : RunResult;

public sealed record ChecksFailed(IReadOnlyList<CheckOutcome> Checks) : RunResult;

public sealed record Passed(int StatementCount, IReadOnlyList<CheckOutcome> Checks) : RunResult;

public sealed record TimedOut() : RunResult;

public sealed record RuntimeError(LocalizedText Explanation, string Message, int? Line) : RunResult;
