static class Vials
{
    public static int Strength(int? power) => power ?? 0;

    public static int NameLength(string? name) => name?.Length ?? 0;

    public static string Owner(string? owner) => string.IsNullOrEmpty(owner) ? "nobody" : owner;
}
