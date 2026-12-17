namespace CodeQuest.Core.Running;

// The numbers travel to the browser as they are: the itemKinds list in CodeEditor.razor.js is indexed by them, so keep both in step.
public enum CompletionKind
{
    Keyword = 0,
    Local = 1,
    Parameter = 2,
    Field = 3,
    Property = 4,
    Method = 5,
    Event = 6,
    Type = 7,
    Namespace = 8,
    EnumMember = 9,
}

// Detail is the symbol as C# shows it, e.g. "void List<int>.Add(int item)"; empty for keywords.
public sealed record CompletionItem(string Label, CompletionKind Kind, string Detail);
