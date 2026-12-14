public static class Validation
{
    public static global::System.Collections.Generic.IEnumerable<(string Case, string Expected, string Actual)> Run()
    {
        // The player's types are found by name and used by reflection, so that a Brew that is not a delegate, an ApplyTwice
        // with other parameters or a missing member show up as explained checks and not as compiler errors about the Validation.
        yield return ("typeof(Brew)", "delegate", BrewKind());
        yield return ("typeof(Brew) signature", "int (int)", BrewSignature());
        yield return ("typeof(Cauldron)", "static class", CauldronKind());
        yield return ("Cauldron.ApplyTwice parameters", "Brew, int", ApplyTwiceParameters());

        yield return Direct("Double", 4, "8");
        yield return Direct("AddOne", 4, "5");

        yield return WithPlayersMethod("Double", 3, "12");
        yield return WithPlayersMethod("AddOne", 3, "5");
        yield return WithPlayersMethod("Double", 5, "20");
        yield return WithPlayersMethod("AddOne", 10, "12");
        yield return WithOwnBrew();
        yield return CountedResult();
        yield return CountedCalls();
    }

    private const global::System.Reflection.BindingFlags Members =
        global::System.Reflection.BindingFlags.Public | global::System.Reflection.BindingFlags.Instance | global::System.Reflection.BindingFlags.Static;

    private const string NotADelegate = "Brew is not a delegate";

    private const string WrongBrew = "Brew must take an int and return an int";

    // The Validation's own brews: a delegate of the player's Brew type is made from these, so ApplyTwice is tried with
    // functions the player never saw.
    private sealed class OwnBrews
    {
        public int Calls;

        public int TripleAndAddOne(int power) => power * 3 + 1;

        public int AddOne(int power)
        {
            Calls++;
            return power + 1;
        }
    }

    private static global::System.Type? CauldronType() => typeof(Validation).Assembly.GetType("Cauldron");

    // What stops every check that uses Brew, or null when there is a Brew(int) returning int to use.
    private static string? BrewProblem(out global::System.Type? brew)
    {
        brew = null;
        var found = new global::System.Collections.Generic.List<global::System.Type>();
        foreach (var type in typeof(Validation).Assembly.GetTypes())
        {
            if (type.Name == "Brew")
            {
                found.Add(type);
            }
            else if (type.Name.StartsWith("Brew`", global::System.StringComparison.Ordinal))
            {
                return "Brew must not be generic";
            }
        }

        if (found.Count == 0)
        {
            return "no Brew";
        }

        if (found.Count > 1)
        {
            return "two Brew types: keep only one";
        }

        brew = found[0];
        if (brew.BaseType != typeof(global::System.MulticastDelegate))
        {
            return NotADelegate;
        }

        var invoke = brew.GetMethod("Invoke")!;
        return invoke.ReturnType == typeof(int) && IsOneInt(invoke) ? null : WrongBrew;
    }

    private static bool IsOneInt(global::System.Reflection.MethodInfo method)
    {
        var parameters = method.GetParameters();
        return parameters.Length == 1 && parameters[0].ParameterType == typeof(int);
    }

    private static string BrewKind() =>
        BrewProblem(out var brew) is { } problem && brew is null ? problem
        : brew!.IsInterface ? "interface"
        : brew.IsEnum ? "enum"
        : brew.IsValueType ? "struct"
        : brew.BaseType == typeof(global::System.MulticastDelegate) ? "delegate"
        : "class";

    private static string BrewSignature()
    {
        if (BrewProblem(out var brew) is { } problem && brew is null)
        {
            return problem;
        }

        if (brew!.BaseType != typeof(global::System.MulticastDelegate))
        {
            return NotADelegate;
        }

        var invoke = brew.GetMethod("Invoke")!;
        var names = new global::System.Collections.Generic.List<string>();
        foreach (var parameter in invoke.GetParameters())
        {
            names.Add(ParameterText(parameter));
        }

        return $"{TypeName(invoke.ReturnType)} ({string.Join(", ", names)})";
    }

    private static string CauldronKind() =>
        CauldronType() is not { } cauldron ? "no Cauldron"
        : cauldron.IsAbstract && cauldron.IsSealed ? "static class"
        : cauldron.IsValueType ? "struct"
        : cauldron.IsAbstract ? "abstract class"
        : "class";

    private static string ParameterNames(global::System.Reflection.MethodInfo method)
    {
        var names = new global::System.Collections.Generic.List<string>();
        foreach (var parameter in method.GetParameters())
        {
            names.Add(ParameterText(parameter));
        }

        return string.Join(", ", names);
    }

    private static global::System.Collections.Generic.List<global::System.Reflection.MethodInfo> Methods(global::System.Type type, string name)
    {
        var found = new global::System.Collections.Generic.List<global::System.Reflection.MethodInfo>();
        foreach (var method in type.GetMethods(Members))
        {
            if (method.Name == name)
            {
                found.Add(method);
            }
        }

        return found;
    }

    // The ApplyTwice(Brew, int) to use (an overload on another delegate type is harmless); two candidates are a problem.
    private static (global::System.Reflection.MethodInfo? Method, string? Problem) FindApplyTwice()
    {
        if (CauldronType() is not { } cauldron)
        {
            return (null, "no Cauldron");
        }

        var all = Methods(cauldron, "ApplyTwice");
        if (all.Count == 0)
        {
            return (null, "no ApplyTwice");
        }

        if (BrewProblem(out var brew) is { } problem && brew is null)
        {
            return (null, problem);
        }

        var fitting = new global::System.Collections.Generic.List<global::System.Reflection.MethodInfo>();
        foreach (var method in all)
        {
            var parameters = method.GetParameters();
            if (parameters.Length == 2 && parameters[0].ParameterType == brew && parameters[1].ParameterType == typeof(int))
            {
                fitting.Add(method);
            }
        }

        return fitting.Count switch
        {
            0 => (null, "no ApplyTwice(Brew, int)"),
            1 => Usable(fitting[0], "ApplyTwice"),
            _ => (null, "two ApplyTwice(Brew, int) methods: keep only one"),
        };
    }

    // The method to call, or why it cannot be called without an instance or type arguments.
    private static (global::System.Reflection.MethodInfo? Method, string? Problem) Usable(global::System.Reflection.MethodInfo method, string name) =>
        method.IsGenericMethodDefinition ? (null, $"{name} must not be generic")
        : method.IsStatic ? (method, null)
        : (null, $"{name} must be static");

    private static string ApplyTwiceParameters()
    {
        var (method, problem) = FindApplyTwice();
        if (method is not null)
        {
            return ParameterNames(method);
        }

        // Which parameters there are is the useful part when the ones asked for are not there.
        return CauldronType() is { } cauldron && Methods(cauldron, "ApplyTwice") is [var first, ..] ? ParameterNames(first) : problem!;
    }

    // The player's static method of that name that takes an int and returns an int, or why there is none.
    private static (global::System.Reflection.MethodInfo? Method, string? Problem) FindIntMethod(string name)
    {
        if (CauldronType() is not { } cauldron)
        {
            return (null, "no Cauldron");
        }

        var all = Methods(cauldron, name);
        var fitting = new global::System.Collections.Generic.List<global::System.Reflection.MethodInfo>();
        foreach (var method in all)
        {
            if (method.ReturnType == typeof(int) && IsOneInt(method))
            {
                fitting.Add(method);
            }
        }

        return fitting.Count switch
        {
            0 => (null, all.Count == 0 ? $"no {name}" : all.Exists(method => method.IsGenericMethodDefinition) ? $"{name} must not be generic" : $"{name} must take an int and return an int"),
            1 => Usable(fitting[0], name),
            _ => (null, $"two {name}(int) methods: keep only one"),
        };
    }

    private static (string Case, string Expected, string Actual) Direct(string name, int power, string expected)
    {
        var (method, problem) = FindIntMethod(name);
        return ($"Cauldron.{name}({power})", expected, method is null ? problem! : Invoke(method, null, power));
    }

    private static (string Case, string Expected, string Actual) WithPlayersMethod(string name, int power, string expected)
    {
        var text = $"Cauldron.ApplyTwice(Cauldron.{name}, {power})";
        var (method, problem) = FindIntMethod(name);
        return (text, expected, method is null ? problem! : ApplyTwice(power, brew => method.CreateDelegate(brew)).Text);
    }

    private static (string Case, string Expected, string Actual) WithOwnBrew() =>
        ("Cauldron.ApplyTwice(p => p * 3 + 1, 2)", "22", ApplyTwice(2, brew => global::System.Delegate.CreateDelegate(brew, new OwnBrews(), nameof(OwnBrews.TripleAndAddOne))).Text);

    private static (string Case, string Expected, string Actual) CountedResult()
    {
        var brews = new OwnBrews();
        return (CountingCase, "7", ApplyTwice(5, brew => global::System.Delegate.CreateDelegate(brew, brews, nameof(OwnBrews.AddOne))).Text);
    }

    // What is shown is how many times ApplyTwice called the brew, unless ApplyTwice did not get to return.
    private static (string Case, string Expected, string Actual) CountedCalls()
    {
        var brews = new OwnBrews();
        var (text, returned) = ApplyTwice(5, brew => global::System.Delegate.CreateDelegate(brew, brews, nameof(OwnBrews.AddOne)));
        return (CountingCase + "; calls", "2", returned ? brews.Calls.ToString(global::System.Globalization.CultureInfo.InvariantCulture) : text);
    }

    private const string CountingCase = "var calls = 0; Cauldron.ApplyTwice(p => { calls++; return p + 1; }, 5)";

    // ApplyTwice(brew, power) with a brew made for the player's Brew type; Returned is false when it could not be called
    // or threw, and Text says why.
    private static (string Text, bool Returned) ApplyTwice(int power, global::System.Func<global::System.Type, global::System.Delegate> makeBrew)
    {
        var (method, problem) = FindApplyTwice();
        if (method is null)
        {
            return (problem!, false);
        }

        if (BrewProblem(out var brew) is { } brewProblem)
        {
            return (brewProblem, false);
        }

        return Call(method, null, makeBrew(brew!), power);
    }

    private static string Invoke(global::System.Reflection.MethodBase method, object? target, params object?[] arguments) =>
        Call(method, target, arguments).Text;

    // The failure of the player's code is the check's outcome; a guard that tripped is not (the engine reports it).
    private static (string Text, bool Returned) Call(global::System.Reflection.MethodBase method, object? target, params object?[] arguments)
    {
        try
        {
            return (Shown(method.Invoke(target, arguments)), true);
        }
        catch (global::System.Reflection.TargetInvocationException failure) when (!global::__LoopGuard.Tripped)
        {
            return ($"throws {failure.InnerException!.GetType().Name}", false);
        }
    }

    // `in int` and `out int` are the same by-reference type as `ref int` to reflection; the modifiers say which one it is.
    private static string ParameterText(global::System.Reflection.ParameterInfo parameter) =>
        parameter.ParameterType.IsByRef && parameter.IsOut ? "out " + TypeName(parameter.ParameterType.GetElementType()!)
        : parameter.ParameterType.IsByRef && parameter.IsIn ? "in " + TypeName(parameter.ParameterType.GetElementType()!)
        : TypeName(parameter.ParameterType);

    private static string TypeName(global::System.Type type) =>
        type.IsByRef ? "ref " + TypeName(type.GetElementType()!)
        : type.IsGenericType && type.Name.Contains((char)96) ? type.Name[..type.Name.IndexOf((char)96)] + "<" + GenericArguments(type) + ">"
        : type.IsArray ? TypeName(type.GetElementType()!) + "[]"
        : type == typeof(void) ? "void"
        : type == typeof(int) ? "int"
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

    private static string Shown(object? value) => value switch
    {
        null => "null",
        string text => "\"" + text + "\"",
        bool flag => flag ? "true" : "false",
        int number => number.ToString(global::System.Globalization.CultureInfo.InvariantCulture),
        double number => number.ToString(global::System.Globalization.CultureInfo.InvariantCulture),
        _ => value.ToString()!,
    };
}
