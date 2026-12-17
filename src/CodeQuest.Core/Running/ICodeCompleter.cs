namespace CodeQuest.Core.Running;

// Suggestions for the cursor position, from the same rules that decide what the compiler accepts. An empty list when there
// is nothing to offer or the engine could not answer in time; never an exception, except for cancellation.
public interface ICodeCompleter
{
    Task<IReadOnlyList<CompletionItem>> CompleteAsync(CompletionRequest request, CancellationToken cancellationToken);
}
