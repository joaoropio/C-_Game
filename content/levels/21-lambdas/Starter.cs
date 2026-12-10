static class Charms
{
    public static Func<int, int> Multiplier(int factor)
    {
        return x => x;
    }

    public static Func<int, bool> Above(int limit)
    {
        return x => false;
    }

    public static List<int> Apply(List<int> items)
    {
        return items;
    }
}
