using System.Text.Json.Serialization;

namespace CodeQuest.Core.Running;

// Every outcome of a run travels as JSON from the runner process back to the server, which sends it nothing but text.
[JsonDerivedType(typeof(CodeRejected), "codeRejected")]
[JsonDerivedType(typeof(CompilationFailed), "compilationFailed")]
[JsonDerivedType(typeof(ChecksFailed), "checksFailed")]
[JsonDerivedType(typeof(Passed), "passed")]
[JsonDerivedType(typeof(TimedOut), "timedOut")]
[JsonDerivedType(typeof(ServerBusy), "serverBusy")]
[JsonDerivedType(typeof(RuntimeError), "runtimeError")]
public abstract record RunResult;

public sealed record CodeRejected(LocalizedText Reason, int? Line) : RunResult;

public sealed record CompilationFailed(IReadOnlyList<CompilationError> Errors) : RunResult;

public sealed record ChecksFailed(IReadOnlyList<CheckOutcome> Checks) : RunResult;

public sealed record Passed(int StatementCount, IReadOnlyList<CheckOutcome> Checks) : RunResult;

public sealed record TimedOut() : RunResult;

// The server could not get a runner ready in time: nothing about the player's spell, so it is shown as a notice, not as a failure.
public sealed record ServerBusy() : RunResult;

public sealed record RuntimeError(LocalizedText Explanation, string Message, int? Line) : RunResult;
