namespace CodeQuest.Core.Running;

// What the editor asks while the player types: the level's data, the player's text and the cursor in it (Line and Column
// are 1-based and count inside PlayerCode, not inside the template).
public sealed record CompletionRequest(string Template, string PlayerCode, string ValidationSource, int World, int Line, int Column);
