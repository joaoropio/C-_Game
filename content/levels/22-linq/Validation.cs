// The level hands the player this type. It has no object fields and no mutable fields: types declared here get no engine guards.
public class Ingredient
{
    public Ingredient(string name, int power, string kind)
    {
        Name = name;
        Power = power;
        Kind = kind;
    }

    public string Name { get; }

    public int Power { get; }

    public string Kind { get; }
}

public static class Validation
{
    // Each scenario is a list of name:power:kind plus what the three methods must give for it.
    private static readonly (string Spec, string Names, string Total, string Counts)[] Scenarios =
    [
        ("rose:5:herb, iron:3:metal, ash:8:herb, gold:9:metal", "{ \"ash\", \"gold\", \"rose\" }", "25", "{ \"herb\": 2, \"metal\": 2 }"),
        ("", "{ }", "0", "{ }"),
        ("sage:6:herb, sage:5:herb, moss:1:herb, sage:7:metal", "{ \"sage\", \"sage\", \"sage\" }", "19", "{ \"herb\": 3, \"metal\": 1 }"),
        ("moss:4:herb, iron:1:metal", "{ }", "5", "{ \"herb\": 1, \"metal\": 1 }"),
        ("zinc:5:metal", "{ \"zinc\" }", "5", "{ \"metal\": 1 }"),
        ("toad:2:animal, newt:6:animal, fern:7:herb, bat:5:animal, lily:1:herb, opal:12:gem", "{ \"bat\", \"fern\", \"newt\", \"opal\" }", "33", "{ \"animal\": 3, \"gem\": 1, \"herb\": 2 }"),
    ];

    private const string Mixed = "rose:5:herb, iron:3:metal, ash:8:herb, gold:9:metal";

    public static global::System.Collections.Generic.IEnumerable<(string Case, string Expected, string Actual)> Run()
    {
        // The player's Alchemy is found by name and used by reflection, so that a method that returns IEnumerable<string>,
        // takes another parameter or is not static shows up as an explained check and not as a compiler error about the Validation.
        yield return ("typeof(Alchemy)", "static class", Safe(AlchemyKind));
        yield return ("Alchemy.StrongNames returns", "List<string>", Safe(() => ReturnTypeOf("StrongNames")));
        yield return ("Alchemy.TotalPower returns", "int", Safe(() => ReturnTypeOf("TotalPower")));
        yield return ("Alchemy.CountByKind returns", "Dictionary<string, int>", Safe(() => ReturnTypeOf("CountByKind")));

        foreach (var (spec, names, total, counts) in Scenarios)
        {
            var list = Braces(spec);
            yield return ($"Alchemy.StrongNames({list})", names, Play(() => ShownNames(StrongNames(Build(spec)))));
            yield return ($"Alchemy.TotalPower({list})", total, Play(() => Shown(TotalPower(Build(spec)))));
            yield return ($"Alchemy.CountByKind({list})", counts, Play(() => ShownCounts(CountByKind(Build(spec)))));
        }

        yield return ($"var items = {Braces(Mixed)}; var names = Alchemy.StrongNames(items); names.Add(\"x\"); Alchemy.StrongNames(items)", Scenarios[0].Names, Play(NamesAfterChangingTheFirstResult));
        yield return ($"var items = {Braces(Mixed)}; var counts = Alchemy.CountByKind(items); counts[\"herb\"] = 9; Alchemy.CountByKind(items)", Scenarios[0].Counts, Play(CountsAfterChangingTheFirstResult));
        yield return ($"var items = {Braces(Mixed)}; Alchemy.StrongNames(items); items", ShownItems(Build(Mixed)), Play(InputAfterStrongNames));
        yield return ($"var items = {Braces(Mixed)}; Alchemy.TotalPower(items); Alchemy.CountByKind(items); items", ShownItems(Build(Mixed)), Play(InputAfterTotalAndCounts));
    }

    private const global::System.Reflection.BindingFlags Members =
        global::System.Reflection.BindingFlags.Public | global::System.Reflection.BindingFlags.NonPublic
        | global::System.Reflection.BindingFlags.Instance | global::System.Reflection.BindingFlags.Static;

    private sealed class ShapeException(string message) : global::System.Exception(message);

    private static global::System.Type? AlchemyType() => typeof(Validation).Assembly.GetType("Alchemy");

    private static string AlchemyProblem()
    {
        foreach (var type in typeof(Validation).Assembly.GetTypes())
        {
            if (type.Name.StartsWith("Alchemy`", global::System.StringComparison.Ordinal))
            {
                return "Alchemy must not be generic";
            }
        }

        return "no Alchemy";
    }

    private static string AlchemyKind() =>
        AlchemyType() is not { } alchemy ? AlchemyProblem()
        : alchemy.IsAbstract && alchemy.IsSealed ? "static class"
        : alchemy.IsEnum ? "enum"
        : alchemy.IsValueType ? "struct"
        : alchemy.IsInterface ? "interface"
        : typeof(global::System.Delegate).IsAssignableFrom(alchemy) ? "delegate"
        : alchemy.IsAbstract ? "abstract class"
        : "class";

    // The static public method of that name that takes a List<Ingredient>, or why there is none.
    private static (global::System.Reflection.MethodInfo? Method, string? Problem) Find(string name)
    {
        if (AlchemyType() is not { } alchemy)
        {
            return (null, AlchemyProblem());
        }

        var named = new global::System.Collections.Generic.List<global::System.Reflection.MethodInfo>();
        var fitting = new global::System.Collections.Generic.List<global::System.Reflection.MethodInfo>();
        foreach (var method in alchemy.GetMethods(Members))
        {
            if (method.Name != name)
            {
                continue;
            }

            named.Add(method);
            if (TakesOneList(method))
            {
                fitting.Add(method);
            }
        }

        if (fitting.Count > 1)
        {
            return (null, $"two {name}(a List<Ingredient>) methods: keep only one");
        }

        if (fitting.Count == 0)
        {
            return (null, named.Count == 0 ? (HasOtherMember(alchemy, name) ? $"{name} must be a method" : $"no {name}")
                : named.Exists(method => method.IsGenericMethodDefinition) ? $"{name} must not be generic"
                : $"{name} must take a List<Ingredient>");
        }

        var found = fitting[0];
        return found.IsGenericMethodDefinition ? (null, $"{name} must not be generic")
            : !found.IsPublic ? (null, $"{name} must be public")
            : !found.IsStatic ? (null, $"{name} must be static")
            : (found, null);
    }

    private static bool TakesOneList(global::System.Reflection.MethodInfo method)
    {
        var parameters = method.GetParameters();
        return parameters.Length == 1 && parameters[0].ParameterType == typeof(global::System.Collections.Generic.List<Ingredient>);
    }

    private static bool HasOtherMember(global::System.Type alchemy, string name) =>
        alchemy.GetField(name, Members) is not null || alchemy.GetProperty(name, Members) is not null;

    private static string ReturnTypeOf(string name)
    {
        var (method, problem) = Find(name);
        return method is null ? problem! : TypeName(method.ReturnType);
    }

    // The method to call, which must also return the type the level asks for.
    private static global::System.Reflection.MethodInfo Usable(string name, global::System.Type returns)
    {
        var (method, problem) = Find(name);
        if (method is null)
        {
            throw new ShapeException(problem!);
        }

        return method.ReturnType == returns ? method : throw new ShapeException($"{name} must return {TypeName(returns)}");
    }

    private static global::System.Collections.Generic.List<string>? StrongNames(global::System.Collections.Generic.List<Ingredient> items) =>
        (global::System.Collections.Generic.List<string>?)Usable("StrongNames", typeof(global::System.Collections.Generic.List<string>)).Invoke(null, [items]);

    private static int TotalPower(global::System.Collections.Generic.List<Ingredient> items) =>
        (int)Usable("TotalPower", typeof(int)).Invoke(null, [items])!;

    private static global::System.Collections.Generic.Dictionary<string, int>? CountByKind(global::System.Collections.Generic.List<Ingredient> items) =>
        (global::System.Collections.Generic.Dictionary<string, int>?)Usable("CountByKind", typeof(global::System.Collections.Generic.Dictionary<string, int>)).Invoke(null, [items]);

    private static string NamesAfterChangingTheFirstResult()
    {
        var items = Build(Mixed);
        StrongNames(items)?.Add("x");
        return ShownNames(StrongNames(items));
    }

    private static string CountsAfterChangingTheFirstResult()
    {
        var items = Build(Mixed);
        var counts = CountByKind(items);
        if (counts is not null)
        {
            counts["herb"] = 9;
        }

        return ShownCounts(CountByKind(items));
    }

    private static string InputAfterStrongNames()
    {
        var items = Build(Mixed);
        StrongNames(items);
        return ShownItems(items);
    }

    private static string InputAfterTotalAndCounts()
    {
        var items = Build(Mixed);
        TotalPower(items);
        CountByKind(items);
        return ShownItems(items);
    }

    // "rose:5:herb, iron:3:metal" becomes a list of two ingredients.
    private static global::System.Collections.Generic.List<Ingredient> Build(string spec)
    {
        var items = new global::System.Collections.Generic.List<Ingredient>();
        foreach (var entry in spec.Split(',', global::System.StringSplitOptions.RemoveEmptyEntries | global::System.StringSplitOptions.TrimEntries))
        {
            var parts = entry.Split(':');
            items.Add(new Ingredient(parts[0], int.Parse(parts[1], global::System.Globalization.CultureInfo.InvariantCulture), parts[2]));
        }

        return items;
    }

    private static string Braces(string spec) => spec.Length == 0 ? "{ }" : "{ " + spec + " }";

    // What reflection itself refuses to do with the player's Alchemy (a member hidden with `new`, an ambiguous name) is an
    // explained Actual, never an error of the Validation.
    private static bool IsReflectionFailure(global::System.Exception failure) =>
        failure is global::System.ArgumentException or global::System.InvalidOperationException or global::System.MemberAccessException
            or global::System.Reflection.TargetException or global::System.Reflection.AmbiguousMatchException or global::System.NotSupportedException;

    private static string Safe(global::System.Func<string> describe)
    {
        try
        {
            return describe();
        }
        catch (global::System.Exception failure) when (IsReflectionFailure(failure))
        {
            return $"cannot use Alchemy: {failure.GetType().Name}";
        }
    }

    // The failure of the player's code is the check's outcome; a guard that tripped is not (the engine reports it).
    private static string Play(global::System.Func<string> check)
    {
        try
        {
            return check();
        }
        catch (ShapeException problem)
        {
            return problem.Message;
        }
        catch (global::System.Exception failure) when (IsReflectionFailure(failure))
        {
            return $"cannot use Alchemy: {failure.GetType().Name}";
        }
        catch (global::System.Reflection.TargetInvocationException failure) when (!global::__LoopGuard.Tripped)
        {
            return $"throws {failure.InnerException!.GetType().Name}";
        }
    }

    private static string Shown(int number) => number.ToString(global::System.Globalization.CultureInfo.InvariantCulture);

    private static string ShownNames(global::System.Collections.Generic.List<string>? names)
    {
        if (names is null)
        {
            return "null";
        }

        var quoted = new global::System.Collections.Generic.List<string>();
        foreach (var name in names)
        {
            quoted.Add(name is null ? "null" : "\"" + name + "\"");
        }

        return quoted.Count == 0 ? "{ }" : "{ " + string.Join(", ", quoted) + " }";
    }

    // Keys in alphabetical order, so that the order the player filled the dictionary in does not matter.
    private static string ShownCounts(global::System.Collections.Generic.Dictionary<string, int>? counts)
    {
        if (counts is null)
        {
            return "null";
        }

        var keys = new global::System.Collections.Generic.List<string>(counts.Keys);
        keys.Sort(global::System.StringComparer.Ordinal);
        var pairs = new global::System.Collections.Generic.List<string>();
        foreach (var key in keys)
        {
            pairs.Add("\"" + key + "\": " + Shown(counts[key]));
        }

        return pairs.Count == 0 ? "{ }" : "{ " + string.Join(", ", pairs) + " }";
    }

    private static string ShownItems(global::System.Collections.Generic.List<Ingredient> items)
    {
        var entries = new global::System.Collections.Generic.List<string>();
        foreach (var item in items)
        {
            entries.Add(item.Name + ":" + Shown(item.Power) + ":" + item.Kind);
        }

        return entries.Count == 0 ? "{ }" : "{ " + string.Join(", ", entries) + " }";
    }

    private static string TypeName(global::System.Type type) =>
        type.IsByRef ? "ref " + TypeName(type.GetElementType()!)
        : type.IsGenericType && type.Name.Contains((char)96) ? type.Name[..type.Name.IndexOf((char)96)] + "<" + GenericArguments(type) + ">"
        : type.IsArray ? TypeName(type.GetElementType()!) + "[]"
        : type == typeof(void) ? "void"
        : type == typeof(int) ? "int"
        : type == typeof(long) ? "long"
        : type == typeof(string) ? "string"
        : type == typeof(double) ? "double"
        : type == typeof(bool) ? "bool"
        : type == typeof(object) ? "object"
        : type.Name;

    private static string GenericArguments(global::System.Type type)
    {
        var names = new global::System.Collections.Generic.List<string>();
        foreach (var argument in type.GetGenericArguments())
        {
            names.Add(TypeName(argument));
        }

        return string.Join(", ", names);
    }
}
