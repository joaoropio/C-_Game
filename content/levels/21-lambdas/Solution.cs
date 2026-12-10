static class Charms
{
    public static Func<int, int> Multiplier(int factor)
    {
        return x => x * factor;
    }

    public static Func<int, bool> Above(int limit)
    {
        return x => x > limit;
    }

    public static List<int> Apply(List<int> items, Func<int, int> f)
    {
        var result = new List<int>();
        foreach (var item in items)
        {
            result.Add(f(item));
        }

        return result;
    }
}
