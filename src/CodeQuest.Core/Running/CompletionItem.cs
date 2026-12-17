namespace CodeQuest.Core.Running;

public enum CompletionKind
{
    Keyword,
    Local,
    Parameter,
    Field,
    Property,
    Method,
    Event,
    Type,
    Namespace,
    EnumMember,
}

// Detail is the symbol as C# shows it, e.g. "void List<int>.Add(int item)"; empty for keywords.
public sealed record CompletionItem(string Label, CompletionKind Kind, string Detail);
