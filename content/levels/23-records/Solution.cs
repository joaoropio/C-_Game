record Potion(string Name, int Power);

static class Oracle
{
    public static string Describe(object? thing) => thing switch
    {
        Potion { Power: >= 10 } potion => "strong " + potion.Name,
        Potion potion => "weak " + potion.Name,
        int number => "number " + number,
        null => "nothing",
        _ => "unknown",
    };
}
