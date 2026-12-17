class Potion
{
    public Potion(string name, int power)
    {
        Name = name;
        Power = power;
    }

    public string Name { get; }

    public int Power { get; }
}

static class Oracle
{
    public static string Describe(object? thing)
    {
        return "unknown";
    }
}
