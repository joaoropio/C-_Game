namespace CodeQuest.Core.Running;

// World is the world of the level being played: it decides which language features the player may write
// (generics, delegates, events and records arrive in World 4). Worlds 1 to 3 behave the same whatever the default.
public sealed record RunRequest(string Template, string PlayerCode, string ValidationSource, int World = 1);
