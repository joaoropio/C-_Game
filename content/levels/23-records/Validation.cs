public static class Validation
{
    public static global::System.Collections.Generic.IEnumerable<(string Case, string Expected, string Actual)> Run()
    {
        // The player's types are found by name and used by reflection, so that a Potion that is a class or a struct, a missing
        // constructor or a Describe with another signature show up as explained checks and not as compiler errors about the Validation.
        yield return ("typeof(Potion)", "record", Safe(PotionKind));
        yield return ("typeof(Oracle)", "static class", Safe(OracleKind));
        yield return ("Oracle.Describe signature", "string (object)", Safe(DescribeSignature));

        yield return Check("new Potion(\"Fire\", 3).Name", "\"Fire\"", () => Property(Create("Fire", 3), "Name"));
        yield return Check("new Potion(\"Ice\", 8).Name", "\"Ice\"", () => Property(Create("Ice", 8), "Name"));
        yield return Check("new Potion(\"Fire\", 3).Power", "3", () => Property(Create("Fire", 3), "Power"));
        yield return Check("new Potion(\"Ice\", 8).Power", "8", () => Property(Create("Ice", 8), "Power"));

        yield return Check("new Potion(\"Fire\", 3) == new Potion(\"Fire\", 3)", "true", () => Shown(Same(Create("Fire", 3), Create("Fire", 3))));
        yield return Check("new Potion(\"Ice\", 8) == new Potion(\"Ice\", 8)", "true", () => Shown(Same(Create("Ice", 8), Create("Ice", 8))));
        yield return Check("new Potion(\"Fire\", 3) == new Potion(\"Fire\", 4)", "false", () => Shown(Same(Create("Fire", 3), Create("Fire", 4))));
        yield return Check("new Potion(\"Fire\", 3) == new Potion(\"Ice\", 3)", "false", () => Shown(Same(Create("Fire", 3), Create("Ice", 3))));
        yield return Check(
            "new Potion(\"Fire\", 3).GetHashCode() == new Potion(\"Fire\", 3).GetHashCode()",
            "true",
            () => Shown(HashOf(Create("Fire", 3)) == HashOf(Create("Fire", 3))));

        const string Changed = "var p = new Potion(\"Fire\", 3); var q = p with { Power = 12 }; ";
        yield return Check(Changed + "q.Power", "12", () => Property(WithPower(Create("Fire", 3), 12), "Power"));
        yield return Check(Changed + "q.Name", "\"Fire\"", () => Property(WithPower(Create("Fire", 3), 12), "Name"));
        yield return Check(Changed + "p.Power", "3", OriginalPowerAfterWith);
        yield return Check(Changed + "p == q", "false", () => Shown(Same(Create("Fire", 3), WithPower(Create("Fire", 3), 12))));
        yield return Check(
            "var p = new Potion(\"Fire\", 3); var q = p with { }; p == q && !ReferenceEquals(p, q)",
            "true",
            CopyIsEqualButNotTheSame);

        yield return DescribeCheck("Oracle.Describe(new Potion(\"Fire\", 10))", "\"strong Fire\"", () => Create("Fire", 10));
        yield return DescribeCheck("Oracle.Describe(new Potion(\"Ice\", 11))", "\"strong Ice\"", () => Create("Ice", 11));
        yield return DescribeCheck("Oracle.Describe(new Potion(\"Ash\", 99))", "\"strong Ash\"", () => Create("Ash", 99));
        yield return DescribeCheck("Oracle.Describe(new Potion(\"Fire\", 9))", "\"weak Fire\"", () => Create("Fire", 9));
        yield return DescribeCheck("Oracle.Describe(new Potion(\"Mist\", 0))", "\"weak Mist\"", () => Create("Mist", 0));
        yield return DescribeCheck("Oracle.Describe(7)", "\"number 7\"", () => 7);
        yield return DescribeCheck("Oracle.Describe(42)", "\"number 42\"", () => 42);
        yield return DescribeCheck("Oracle.Describe(0)", "\"number 0\"", () => 0);
        yield return DescribeCheck("Oracle.Describe(null)", "\"nothing\"", () => null);
        yield return DescribeCheck("Oracle.Describe(\"Fire\")", "\"unknown\"", () => "Fire");
        yield return DescribeCheck("Oracle.Describe(2.5)", "\"unknown\"", () => 2.5);
        yield return DescribeCheck("Oracle.Describe(new object())", "\"unknown\"", () => new object());
    }

    private const global::System.Reflection.BindingFlags Members =
        global::System.Reflection.BindingFlags.Public | global::System.Reflection.BindingFlags.NonPublic
        | global::System.Reflection.BindingFlags.Instance | global::System.Reflection.BindingFlags.Static;

    // The compiler's name for the method that `with` calls to copy a record class; no member written by a player can have it.
    private const string CloneName = "<Clone>$";

    private sealed class ShapeException(string message) : global::System.Exception(message);

    private static global::System.Type? PotionType() => typeof(Validation).Assembly.GetType("Potion");

    private static global::System.Type? OracleType() => typeof(Validation).Assembly.GetType("Oracle");

    private static string GenericProblem(string name)
    {
        foreach (var type in typeof(Validation).Assembly.GetTypes())
        {
            if (type.Name.StartsWith(name + "`", global::System.StringComparison.Ordinal))
            {
                return name + " must not be generic";
            }
        }

        return "no " + name;
    }

    private static bool HasMethod(global::System.Type type, string name)
    {
        foreach (var method in type.GetMethods(Members))
        {
            if (method.Name == name)
            {
                return true;
            }
        }

        return false;
    }

    private static string PotionKind() =>
        PotionType() is not { } potion ? GenericProblem("Potion")
        : typeof(global::System.Delegate).IsAssignableFrom(potion) ? "delegate"
        : potion.IsEnum ? "enum"
        : potion.IsValueType ? (HasMethod(potion, "PrintMembers") ? "record struct" : "struct")
        : potion.IsInterface ? "interface"
        : potion.IsAbstract && potion.IsSealed ? "static class"
        : HasMethod(potion, CloneName) ? (potion.IsAbstract ? "abstract record" : "record")
        : potion.IsAbstract ? "abstract class"
        : "class";

    private static string OracleKind() =>
        OracleType() is not { } oracle ? GenericProblem("Oracle")
        : oracle.IsAbstract && oracle.IsSealed ? "static class"
        : oracle.IsValueType ? "struct"
        : oracle.IsInterface ? "interface"
        : oracle.IsAbstract ? "abstract class"
        : "class";

    // The player's constructor (string, int), or why it cannot be used.
    private static object Create(string name, int power)
    {
        if (PotionType() is not { } potion)
        {
            throw new ShapeException(GenericProblem("Potion"));
        }

        if (potion.IsInterface || potion.IsEnum || (potion.IsAbstract && potion.IsSealed) || typeof(global::System.Delegate).IsAssignableFrom(potion))
        {
            throw new ShapeException("Potion must be a record");
        }

        if (potion.IsAbstract)
        {
            throw new ShapeException("Potion must not be abstract");
        }

        var constructor = potion.GetConstructor(Members, null, [typeof(string), typeof(int)], null)
            ?? throw new ShapeException("Potion needs a constructor (string, int)");
        return constructor.IsPublic ? constructor.Invoke([name, power]) : throw new ShapeException("the constructor of Potion must be public");
    }

    private static global::System.Reflection.PropertyInfo PropertyOf(object potion, string name) =>
        potion.GetType().GetProperty(name, Members)
            ?? throw new ShapeException(potion.GetType().GetField(name, Members) is not null ? name + " must be a property" : "no " + name);

    private static string Property(object potion, string name) => Shown(PropertyOf(potion, name).GetValue(potion));

    // GetHashCode through reflection, so that an exception of the player's override reads "throws X".
    private static int HashOf(object potion) =>
        (int)typeof(object).GetMethod("GetHashCode")!.Invoke(potion, null)!;

    // The `==` of the player's Potion: a record has the operator, a class compares references.
    private static bool Same(object left, object right)
    {
        var equality = left.GetType().GetMethod("op_Equality", Members, null, [left.GetType(), right.GetType()], null);
        return equality is null ? ReferenceEquals(left, right) : (bool)equality.Invoke(null, [left, right])!;
    }

    // What `potion with { Power = power }` does: the compiler's clone, then the init-only property of the copy.
    private static object WithPower(object potion, int power)
    {
        var copy = Copy(potion);
        var property = PropertyOf(copy, "Power");
        if (property.SetMethod is null)
        {
            throw new ShapeException("Power must be init (with can't change it)");
        }

        property.SetValue(copy, power);
        return copy;
    }

    private static object Copy(object potion)
    {
        var clone = potion.GetType().GetMethod(CloneName, Members, null, global::System.Type.EmptyTypes, null)
            ?? throw new ShapeException(potion.GetType().IsValueType ? "no with: use a record class" : "no with: Potion is not a record");
        return clone.Invoke(potion, null) ?? throw new ShapeException("the copy of Potion is null");
    }

    private static string OriginalPowerAfterWith()
    {
        var original = Create("Fire", 3);
        WithPower(original, 12);
        return Property(original, "Power");
    }

    private static string CopyIsEqualButNotTheSame()
    {
        var original = Create("Fire", 3);
        var copy = Copy(original);
        return Shown(Same(original, copy) && !ReferenceEquals(original, copy));
    }

    private static (string Case, string Expected, string Actual) Check(string checkCase, string expected, global::System.Func<string> check) =>
        (checkCase, expected, Play(check));

    private static (string Case, string Expected, string Actual) DescribeCheck(string checkCase, string expected, global::System.Func<object?> argument) =>
        (checkCase, expected, Play(() => Shown(DescribeMethod().Invoke(null, [argument()]))));

    private static global::System.Reflection.MethodInfo DescribeMethod()
    {
        var (method, problem) = FindDescribe();
        if (method is null)
        {
            throw new ShapeException(problem!);
        }

        return method.ReturnType == typeof(string) ? method : throw new ShapeException("Describe must return string");
    }

    // The static public Describe(object), or why there is none.
    private static (global::System.Reflection.MethodInfo? Method, string? Problem) FindDescribe()
    {
        if (OracleType() is not { } oracle)
        {
            return (null, GenericProblem("Oracle"));
        }

        var named = new global::System.Collections.Generic.List<global::System.Reflection.MethodInfo>();
        var fitting = new global::System.Collections.Generic.List<global::System.Reflection.MethodInfo>();
        foreach (var method in oracle.GetMethods(Members))
        {
            if (method.Name != "Describe")
            {
                continue;
            }

            named.Add(method);
            var parameters = method.GetParameters();
            if (parameters.Length == 1 && parameters[0].ParameterType == typeof(object))
            {
                fitting.Add(method);
            }
        }

        if (fitting.Count > 1)
        {
            return (null, "two Describe(object) methods: keep only one");
        }

        if (fitting.Count == 0)
        {
            return (null, named.Count == 0 ? (HasOtherMember(oracle) ? "Describe must be a method" : "no Describe")
                : named.Exists(method => method.IsGenericMethodDefinition) ? "Describe must not be generic"
                : "Describe must take an object");
        }

        var found = fitting[0];
        return found.IsGenericMethodDefinition ? (null, "Describe must not be generic")
            : !found.IsPublic ? (null, "Describe must be public")
            : !found.IsStatic ? (null, "Describe must be static")
            : (found, null);
    }

    private static bool HasOtherMember(global::System.Type oracle) =>
        oracle.GetField("Describe", Members) is not null || oracle.GetProperty("Describe", Members) is not null;

    private static string DescribeSignature()
    {
        var (method, problem) = FindDescribe();
        return method is null ? problem! : TypeName(method.ReturnType) + " (object)";
    }

    // What reflection itself refuses to do with the player's types (a member hidden with `new`, an ambiguous name, an
    // abstract Potion) is an explained Actual, never an error of the Validation.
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
            return $"cannot use the type: {failure.GetType().Name}";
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
            return $"cannot use the type: {failure.GetType().Name}";
        }
        catch (global::System.Reflection.TargetInvocationException failure) when (!global::__LoopGuard.Tripped)
        {
            return $"throws {failure.InnerException!.GetType().Name}";
        }
    }

    private static string Shown(object? value) => value switch
    {
        null => "null",
        string text => "\"" + text + "\"",
        bool flag => flag ? "true" : "false",
        int number => number.ToString(global::System.Globalization.CultureInfo.InvariantCulture),
        _ => value.ToString()!,
    };

    private static string TypeName(global::System.Type type) =>
        type.IsByRef ? "ref " + TypeName(type.GetElementType()!)
        : type.IsGenericType && type.Name.Contains((char)96) ? type.Name[..type.Name.IndexOf((char)96)] + "<" + GenericArguments(type) + ">"
        : type.IsArray ? TypeName(type.GetElementType()!) + "[]"
        : type == typeof(void) ? "void"
        : type == typeof(int) ? "int"
        : type == typeof(string) ? "string"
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
