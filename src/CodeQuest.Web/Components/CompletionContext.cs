namespace CodeQuest.Web.Components;

// The level data the editor's completion needs to build the same source the compiler sees.
public sealed record CompletionContext(string Template, string ValidationSource, int World);
