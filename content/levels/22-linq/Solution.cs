static class Alchemy
{
    public static List<string> StrongNames(List<Ingredient> items) =>
        items.Where(item => item.Power >= 5).Select(item => item.Name).OrderBy(name => name).ToList();

    public static int TotalPower(List<Ingredient> items) => items.Sum(item => item.Power);

    public static Dictionary<string, int> CountByKind(List<Ingredient> items) =>
        items.GroupBy(item => item.Kind).ToDictionary(group => group.Key, group => group.Count());
}
