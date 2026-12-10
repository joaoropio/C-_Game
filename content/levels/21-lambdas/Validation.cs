public static class Validation
{
    public static global::System.Collections.Generic.IEnumerable<(string Case, string Expected, string Actual)> Run()
    {
        // The player's Charms is found by name and used by reflection, so that a Multiplier that returns another delegate
        // type, an Apply with other parameters or a non-static method show up as explained checks and not as compiler
        // errors about the Validation. The functions the player returns are called through Delegate.DynamicInvoke.
        yield return ("typeof(Charms)", "static class", Safe(CharmsKind));
        yield return ("Charms.Multiplier returns", "Func<int, int>", Safe(() => ReturnTypeOf("Multiplier", typeof(int))));
        yield return ("Charms.Above returns", "Func<int, bool>", Safe(() => ReturnTypeOf("Above", typeof(int))));
        yield return ("Charms.Apply parameters", "List<int>, Func<int, int>", Safe(ApplyParameters));
        yield return ("Charms.Apply returns", "List<int>", Safe(() => ReturnTypeOf("Apply", typeof(global::System.Collections.Generic.List<int>), typeof(global::System.Func<int, int>))));

        yield return ("Charms.Multiplier(3)(4)", "12", Play(() => CallFunction(Multiplier(3), 4)));
        yield return ("Charms.Multiplier(5)(2)", "10", Play(() => CallFunction(Multiplier(5), 2)));
        yield return ("Charms.Multiplier(-2)(7)", "-14", Play(() => CallFunction(Multiplier(-2), 7)));
        yield return ("var f3 = Charms.Multiplier(3); var f5 = Charms.Multiplier(5); f3(2)", "6", Play(() => TwoMultipliers(first: true)));
        yield return ("var f3 = Charms.Multiplier(3); var f5 = Charms.Multiplier(5); f5(3)", "15", Play(() => TwoMultipliers(first: false)));

        yield return ("Charms.Above(10)(11)", "true", Play(() => CallPredicate(Above(10), 11)));
        yield return ("Charms.Above(10)(10)", "false", Play(() => CallPredicate(Above(10), 10)));
        yield return ("Charms.Above(10)(9)", "false", Play(() => CallPredicate(Above(10), 9)));
        yield return ("var low = Charms.Above(10); var high = Charms.Above(100); low(50)", "true", Play(() => TwoLimits(low: true)));
        yield return ("var low = Charms.Above(10); var high = Charms.Above(100); high(50)", "false", Play(() => TwoLimits(low: false)));

        yield return ("Charms.Apply({ 1, 2, 3 }, Charms.Multiplier(2))", "{ 2, 4, 6 }", Play(() => Shown(ApplyTo(List(1, 2, 3), Multiplier(2)))));
        yield return ("Charms.Apply({ 1, 2, 3 }, n => n + 10)", "{ 11, 12, 13 }", Play(() => Shown(ApplyTo(List(1, 2, 3), new global::System.Func<int, int>(n => n + 10)))));
        yield return ("Charms.Apply({ }, n => n + 1)", "{ }", Play(() => Shown(ApplyTo(List(), new global::System.Func<int, int>(n => n + 1)))));
        yield return ("var calls = 0; Charms.Apply({ 5, 6, 7 }, n => { calls++; return n; }); calls", "3", Play(CountedCalls));
        yield return ("var seen = { }; Charms.Apply({ 4, 5, 6 }, n => { seen.Add(n); return n; }); seen", "{ 4, 5, 6 }", Play(SeenItems));
        yield return ("var items = { 1, 2, 3 }; Charms.Apply(items, n => n * 2); items", "{ 1, 2, 3 }", Play(InputAfterApply));
        yield return ("var items = { 1, 2, 3 }; ReferenceEquals(Charms.Apply(items, n => n * 2), items)", "false", Play(ResultIsTheInput));
    }

    private const global::System.Reflection.BindingFlags Members =
        global::System.Reflection.BindingFlags.Public | global::System.Reflection.BindingFlags.NonPublic
        | global::System.Reflection.BindingFlags.Instance | global::System.Reflection.BindingFlags.Static;

    private sealed class ShapeException(string message) : global::System.Exception(message);

    private static global::System.Type? CharmsType() => typeof(Validation).Assembly.GetType("Charms");

    private static string CharmsProblem()
    {
        foreach (var type in typeof(Validation).Assembly.GetTypes())
        {
            if (type.Name.StartsWith("Charms`", global::System.StringComparison.Ordinal))
            {
                return "Charms must not be generic";
            }
        }

        return "no Charms";
    }

    private static string CharmsKind() =>
        CharmsType() is not { } charms ? CharmsProblem()
        : charms.IsAbstract && charms.IsSealed ? "static class"
        : charms.IsValueType ? "struct"
        : charms.IsInterface ? "interface"
        : charms.IsAbstract ? "abstract class"
        : "class";

    // The static public method of that name with exactly these parameters, or why there is none.
    private static (global::System.Reflection.MethodInfo? Method, string? Problem) Find(string name, global::System.Type[] parameters, string wanted)
    {
        if (CharmsType() is not { } charms)
        {
            return (null, CharmsProblem());
        }

        var named = new global::System.Collections.Generic.List<global::System.Reflection.MethodInfo>();
        var fitting = new global::System.Collections.Generic.List<global::System.Reflection.MethodInfo>();
        foreach (var method in charms.GetMethods(Members))
        {
            if (method.Name != name)
            {
                continue;
            }

            named.Add(method);
            if (SameTypes(method.GetParameters(), parameters))
            {
                fitting.Add(method);
            }
        }

        if (fitting.Count > 1)
        {
            return (null, $"two {name}({wanted}) methods: keep only one");
        }

        if (fitting.Count == 0)
        {
            return (null, named.Count == 0 ? (HasOtherMember(charms, name) ? $"{name} must be a method" : $"no {name}")
                : named.Exists(method => method.IsGenericMethodDefinition) ? $"{name} must not be generic"
                : $"{name} must take {wanted}");
        }

        var found = fitting[0];
        return found.IsGenericMethodDefinition ? (null, $"{name} must not be generic")
            : !found.IsPublic ? (null, $"{name} must be public")
            : !found.IsStatic ? (null, $"{name} must be static")
            : (found, null);
    }

    private static bool HasOtherMember(global::System.Type charms, string name) =>
        charms.GetField(name, Members) is not null || charms.GetProperty(name, Members) is not null;

    private static bool SameTypes(global::System.Reflection.ParameterInfo[] actual, global::System.Type[] wanted)
    {
        if (actual.Length != wanted.Length)
        {
            return false;
        }

        for (var i = 0; i < wanted.Length; i++)
        {
            if (actual[i].ParameterType != wanted[i])
            {
                return false;
            }
        }

        return true;
    }

    private static string ReturnTypeOf(string name, params global::System.Type[] parameters)
    {
        var (method, problem) = Find(name, parameters, Describe(parameters));
        return method is null ? problem! : TypeName(method.ReturnType);
    }

    private static string Describe(global::System.Type[] parameters)
    {
        var names = new global::System.Collections.Generic.List<string>();
        foreach (var parameter in parameters)
        {
            names.Add(TypeName(parameter));
        }

        return names.Count == 1 && names[0] == "int" ? "an int" : "a " + string.Join(" and a ", names);
    }

    private static string ApplyParameters()
    {
        if (CharmsType() is not { } charms)
        {
            return CharmsProblem();
        }

        var (method, problem) = Find("Apply", [typeof(global::System.Collections.Generic.List<int>), typeof(global::System.Func<int, int>)], "a List<int> and a Func<int, int>");
        if (method is not null)
        {
            return ParameterNames(method);
        }

        // Which parameters there are is the useful part when the ones asked for are not there.
        foreach (var other in charms.GetMethods(Members))
        {
            if (other.Name == "Apply")
            {
                return ParameterNames(other);
            }
        }

        return problem!;
    }

    private static string ParameterNames(global::System.Reflection.MethodInfo method)
    {
        var names = new global::System.Collections.Generic.List<string>();
        foreach (var parameter in method.GetParameters())
        {
            names.Add(TypeName(parameter.ParameterType));
        }

        return string.Join(", ", names);
    }

    // The method to call, which must also return the type the level asks for.
    private static global::System.Reflection.MethodInfo Usable(string name, global::System.Type returns, params global::System.Type[] parameters)
    {
        var (method, problem) = Find(name, parameters, Describe(parameters));
        if (method is null)
        {
            throw new ShapeException(problem!);
        }

        return method.ReturnType == returns ? method : throw new ShapeException($"{name} must return {TypeName(returns)}");
    }

    private static global::System.Func<int, int> Multiplier(int factor) =>
        (global::System.Func<int, int>)Create(Usable("Multiplier", typeof(global::System.Func<int, int>), typeof(int)), "Multiplier", "a function", factor);

    private static global::System.Func<int, bool> Above(int limit) =>
        (global::System.Func<int, bool>)Create(Usable("Above", typeof(global::System.Func<int, bool>), typeof(int)), "Above", "a function", limit);

    // What the player's method returns; a function that is not there (null) is a shape problem, not a crash.
    private static object Create(global::System.Reflection.MethodInfo method, string name, string expected, params object?[] arguments) =>
        method.Invoke(null, arguments) ?? throw new ShapeException($"{name} returned null instead of {expected}");

    private static global::System.Collections.Generic.List<int> ApplyTo(global::System.Collections.Generic.List<int> items, global::System.Func<int, int> f)
    {
        var method = Usable("Apply", typeof(global::System.Collections.Generic.List<int>), typeof(global::System.Collections.Generic.List<int>), typeof(global::System.Func<int, int>));
        return (global::System.Collections.Generic.List<int>)Create(method, "Apply", "a list", items, f);
    }

    private static string CallFunction(global::System.Func<int, int> function, int argument) =>
        Shown(function.DynamicInvoke(argument));

    private static string CallPredicate(global::System.Func<int, bool> predicate, int argument) =>
        Shown(predicate.DynamicInvoke(argument));

    private static string TwoMultipliers(bool first)
    {
        var f3 = Multiplier(3);
        var f5 = Multiplier(5);
        return first ? CallFunction(f3, 2) : CallFunction(f5, 3);
    }

    private static string TwoLimits(bool low)
    {
        var below = Above(10);
        var above = Above(100);
        return CallPredicate(low ? below : above, 50);
    }

    private static string CountedCalls()
    {
        var calls = 0;
        ApplyTo(List(5, 6, 7), n =>
        {
            calls++;
            return n;
        });
        return Shown(calls);
    }

    private static string SeenItems()
    {
        var seen = List();
        ApplyTo(List(4, 5, 6), n =>
        {
            seen.Add(n);
            return n;
        });
        return Shown(seen);
    }

    private static string InputAfterApply()
    {
        var items = List(1, 2, 3);
        ApplyTo(items, n => n * 2);
        return Shown(items);
    }

    private static string ResultIsTheInput()
    {
        var items = List(1, 2, 3);
        return Shown(ReferenceEquals(ApplyTo(items, n => n * 2), items));
    }

    private static global::System.Collections.Generic.List<int> List(params int[] numbers) => new(numbers);

    // What reflection itself refuses to do with the player's Charms (a member hidden with `new`, an ambiguous name) is an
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
            return $"cannot use Charms: {failure.GetType().Name}";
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
            return $"cannot use Charms: {failure.GetType().Name}";
        }
        catch (global::System.Reflection.TargetInvocationException failure) when (!global::__LoopGuard.Tripped)
        {
            return $"throws {failure.InnerException!.GetType().Name}";
        }
    }

    private static string Shown(object? value) => value switch
    {
        null => "null",
        bool flag => flag ? "true" : "false",
        int number => number.ToString(global::System.Globalization.CultureInfo.InvariantCulture),
        global::System.Collections.Generic.List<int> numbers => numbers.Count == 0 ? "{ }" : "{ " + string.Join(", ", numbers) + " }",
        _ => value.ToString()!,
    };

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
