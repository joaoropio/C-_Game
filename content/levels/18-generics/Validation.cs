public static class Validation
{
    public static global::System.Collections.Generic.IEnumerable<(string Case, string Expected, string Actual)> Run()
    {
        // The player's types are found by name and used by reflection, so that a Flask that is not generic, a Larger that is
        // not generic or a missing member show up as explained checks and not as compiler errors about the Validation.
        yield return ("typeof(Flask<>)", "generic class", FlaskKind());
        yield return ("typeof(Flask<>).Put parameter", "T", FlaskPutParameter());
        yield return ("typeof(Flask<>).Take returns", "T", FlaskTakeReturns());
        yield return ("typeof(Shelf)", "static class", ShelfKind());
        yield return ("typeof(Shelf).Larger", "where T : IComparable<T>", LargerConstraint());

        yield return Flask<int>("true", ("IsEmpty", null));
        yield return Flask<int>("false", ("Put", 5), ("IsEmpty", null));
        yield return Flask<int>("5", ("Put", 5), ("Take", null));
        yield return Flask<int>("8", ("Put", 8), ("Take", null));
        yield return Flask<int>("true", ("Put", 5), ("Take", null), ("IsEmpty", null));
        yield return Flask<int>("throws InvalidOperationException", ("Take", null));
        yield return Flask<int>("throws InvalidOperationException", ("Put", 5), ("Take", null), ("Take", null));
        yield return Independent();

        yield return Flask<string>("\"moon\"", ("Put", "moon"), ("Take", null));
        yield return Flask<string>("\"sun\"", ("Put", "sun"), ("Take", null));
        yield return Flask<string>("false", ("Put", "moon"), ("IsEmpty", null));
        yield return Flask<string>("throws InvalidOperationException", ("Take", null));

        yield return Flask<double>("2.5", ("Put", 2.5), ("Take", null));
        yield return SameArray();

        yield return Larger(3, 7, "7");
        yield return Larger(9, 4, "9");
        yield return Larger(10, 9, "10");
        yield return Larger("ant", "bee", "\"bee\"");
        yield return Larger("pear", "apple", "\"pear\"");
        yield return Larger(1.5, 0.5, "1.5");
    }

    private const global::System.Reflection.BindingFlags Members =
        global::System.Reflection.BindingFlags.Public | global::System.Reflection.BindingFlags.Instance | global::System.Reflection.BindingFlags.Static;

    private static global::System.Type? FlaskDefinition() => typeof(Validation).Assembly.GetType("Flask`1");

    private static global::System.Type? ShelfType() => typeof(Validation).Assembly.GetType("Shelf");

    // Why there is no Flask<T> to use, or null when there is one.
    private static string? FlaskProblem()
    {
        if (FlaskDefinition() is not null)
        {
            return null;
        }

        foreach (var type in typeof(Validation).Assembly.GetTypes())
        {
            if (type.Name == "Flask")
            {
                return "not generic";
            }

            if (type.Name.StartsWith("Flask`", global::System.StringComparison.Ordinal))
            {
                return "Flask must have exactly one type parameter";
            }
        }

        return "no Flask";
    }

    private static string FlaskKind() =>
        FlaskProblem() ?? (FlaskDefinition()!) switch
        {
            { IsAbstract: true, IsSealed: true } => "static class: Flask must be a plain class",
            { IsAbstract: true } => "abstract class: Flask must be a plain class",
            { IsValueType: true } => "generic struct",
            _ => "generic class",
        };

    // What stops every Flask check: the problem with the declaration, worded for a check that uses the flask.
    private static string? FlaskUnusable() => FlaskProblem() switch
    {
        "not generic" => "Flask is not generic",
        "no Flask" => "no Flask<T>",
        { } problem => problem,
        null => FlaskDefinition()!.IsAbstract ? (FlaskDefinition()!.IsSealed ? "Flask is static: it must be a plain class" : "Flask is abstract: it must be a plain class") : null,
    };

    private static global::System.Collections.Generic.List<global::System.Reflection.MethodInfo> Methods(global::System.Type type, string name, int parameters)
    {
        var found = new global::System.Collections.Generic.List<global::System.Reflection.MethodInfo>();
        foreach (var method in type.GetMethods(Members))
        {
            if (method.Name == name && method.GetParameters().Length == parameters)
            {
                found.Add(method);
            }
        }

        return found;
    }

    private static string FlaskPutParameter()
    {
        if (FlaskProblem() is { } problem)
        {
            return problem;
        }

        var puts = Methods(FlaskDefinition()!, "Put", 1);
        if (puts.Count == 0)
        {
            return "no Put with one parameter";
        }

        foreach (var put in puts)
        {
            if (put.GetParameters()[0].ParameterType.IsGenericParameter)
            {
                return "T";
            }
        }

        return TypeName(puts[0].GetParameters()[0].ParameterType);
    }

    private static string FlaskTakeReturns() =>
        FlaskProblem() is { } problem ? problem
        : FlaskDefinition()!.GetMethod("Take", global::System.Type.EmptyTypes) is { } take ? TypeName(take.ReturnType)
        : "no Take()";

    private static string ShelfKind() =>
        ShelfType() is not { } shelf ? "no Shelf"
        : shelf.IsAbstract && shelf.IsSealed ? "static class"
        : shelf.IsValueType ? "struct"
        : shelf.IsAbstract ? "abstract class"
        : "class";

    // The generic Larger<T>(T, T) if there is one (a non-generic overload beside it is harmless); two candidates are a problem.
    private static (global::System.Reflection.MethodInfo? Method, string? Problem) FindLarger()
    {
        if (ShelfType() is not { } shelf)
        {
            return (null, "no Shelf");
        }

        var all = Methods(shelf, "Larger", 2);
        var generic = new global::System.Collections.Generic.List<global::System.Reflection.MethodInfo>();
        foreach (var method in all)
        {
            if (method.IsGenericMethodDefinition && method.GetGenericArguments().Length == 1)
            {
                generic.Add(method);
            }
        }

        var candidates = generic.Count > 0 ? generic : all;
        return candidates.Count switch
        {
            0 => (null, "no Larger"),
            1 => (candidates[0], LargerShapeProblem(candidates[0])),
            _ => (null, "two Larger methods: keep only one"),
        };
    }

    // A generic Larger that is not Larger<T>(T a, T b); null when the shape is right (or when Larger is not generic at all).
    private static string? LargerShapeProblem(global::System.Reflection.MethodInfo larger)
    {
        if (!larger.IsGenericMethodDefinition)
        {
            return null;
        }

        if (larger.GetGenericArguments().Length != 1)
        {
            return "Larger must have exactly one type parameter";
        }

        foreach (var parameter in larger.GetParameters())
        {
            if (!parameter.ParameterType.IsGenericParameter)
            {
                return "Larger must take (T a, T b)";
            }
        }

        return null;
    }

    private static string LargerConstraint()
    {
        var (larger, problem) = FindLarger();
        if (larger is null || problem is not null)
        {
            return problem!;
        }

        if (!larger.IsGenericMethodDefinition)
        {
            return "Larger is not generic";
        }

        var parameter = larger.GetGenericArguments()[0];
        var constraints = new global::System.Collections.Generic.List<string>();
        var attributes = parameter.GenericParameterAttributes;
        if (attributes.HasFlag(global::System.Reflection.GenericParameterAttributes.ReferenceTypeConstraint))
        {
            constraints.Add("class");
        }

        if (attributes.HasFlag(global::System.Reflection.GenericParameterAttributes.NotNullableValueTypeConstraint))
        {
            constraints.Add("struct");
        }

        foreach (var constraint in parameter.GetGenericParameterConstraints())
        {
            if (constraint != typeof(global::System.ValueType))
            {
                constraints.Add(TypeName(constraint));
            }
        }

        if (attributes.HasFlag(global::System.Reflection.GenericParameterAttributes.DefaultConstructorConstraint)
            && !attributes.HasFlag(global::System.Reflection.GenericParameterAttributes.NotNullableValueTypeConstraint))
        {
            constraints.Add("new()");
        }

        return constraints.Count == 0 ? "no constraint" : "where T : " + string.Join(", ", constraints);
    }

    // Flask<element> with the steps run in order; the check shows the outcome of the last one.
    private static (string Case, string Expected, string Actual) Flask<T>(string expected, params (string Member, object? Argument)[] steps)
    {
        var script = "";
        foreach (var step in steps)
        {
            script += "; f." + Call(step);
        }

        return ($"var f = new Flask<{TypeName(typeof(T))}>(){script}", expected, RunFlask(typeof(T), steps));
    }

    private static string Call((string Member, object? Argument) step) => step switch
    {
        ("Put", var argument) => $"Put({Shown(argument)})",
        ("Take", _) => "Take()",
        (var member, _) => member,
    };

    private static string RunFlask(global::System.Type element, (string Member, object? Argument)[] steps)
    {
        if (Create(element, out var problem) is not { } flask)
        {
            return problem!;
        }

        var result = "ok";
        foreach (var step in steps)
        {
            result = Member(flask, element, step);
            if (result.StartsWith("throws", global::System.StringComparison.Ordinal) || (step.Member == "Put" && result != "null"))
            {
                return result;
            }
        }

        return result;
    }

    private static object? Create(global::System.Type element, out string? problem)
    {
        problem = FlaskUnusable();
        if (problem is not null)
        {
            return null;
        }

        try
        {
            return global::System.Activator.CreateInstance(FlaskDefinition()!.MakeGenericType(element));
        }
        catch (global::System.ArgumentException)
        {
            problem = $"Flask<{TypeName(element)}> is not allowed: check the constraint of T";
        }
        catch (global::System.MissingMethodException)
        {
            problem = "Flask needs a public constructor without parameters";
        }

        return null;
    }

    // Two flasks of the same type must not share their content.
    private static (string Case, string Expected, string Actual) Independent()
    {
        const string text = "var f = new Flask<int>(); f.Put(1); new Flask<int>().IsEmpty";
        if (Create(typeof(int), out var problem) is not { } first || Create(typeof(int), out problem) is not { } second)
        {
            return (text, "true", problem!);
        }

        var put = Member(first, typeof(int), ("Put", 1));
        return (text, "true", put == "null" ? Member(second, typeof(int), ("IsEmpty", null)) : put);
    }

    // What goes in comes out: the same array, not a copy or a text.
    private static (string Case, string Expected, string Actual) SameArray()
    {
        const string text = "var f = new Flask<int[]>(); var a = new[] { 1, 2 }; f.Put(a); f.Take() is a";
        if (Create(typeof(int[]), out var problem) is not { } flask)
        {
            return (text, "true", problem!);
        }

        var array = new[] { 1, 2 };
        var put = Member(flask, typeof(int[]), ("Put", array));
        if (put != "null")
        {
            return (text, "true", put);
        }

        if (flask.GetType().GetMethod("Take", global::System.Type.EmptyTypes) is not { } take)
        {
            return (text, "true", "no Take()");
        }

        try
        {
            return (text, "true", ReferenceEquals(take.Invoke(flask, null), array) ? "true" : "false");
        }
        catch (global::System.Reflection.TargetInvocationException failure) when (!global::__LoopGuard.Tripped)
        {
            return (text, "true", $"throws {failure.InnerException!.GetType().Name}");
        }
    }

    private static string Member(object flask, global::System.Type element, (string Member, object? Argument) step)
    {
        var type = flask.GetType();
        switch (step.Member)
        {
            case "Put":
                return PutMember(type, element, flask, step.Argument);
            case "Take":
                return type.GetMethod("Take", global::System.Type.EmptyTypes) is { } take ? Invoke(take, flask) : "no Take()";
            default:
                if (type.GetProperty("IsEmpty", Members) is { } property)
                {
                    return Invoke(property.GetMethod!, flask);
                }

                return type.GetField("IsEmpty", Members) is not null ? "IsEmpty is a field: make it a property"
                    : type.GetMethod("IsEmpty", global::System.Type.EmptyTypes) is not null ? "IsEmpty is a method: write it without ()"
                    : "no IsEmpty";
        }
    }

    private static string PutMember(global::System.Type type, global::System.Type element, object flask, object? argument)
    {
        var accepting = new global::System.Collections.Generic.List<global::System.Reflection.MethodInfo>();
        foreach (var put in Methods(type, "Put", 1))
        {
            if (put.GetParameters()[0].ParameterType == element)
            {
                accepting.Add(put);
            }
        }

        return accepting.Count switch
        {
            0 => $"no Put({TypeName(element)})",
            1 when accepting[0].ReturnType != typeof(void) => "Put must return void",
            1 => Invoke(accepting[0], flask, argument),
            _ => $"two Put({TypeName(element)}) methods: keep only one",
        };
    }

    private static (string Case, string Expected, string Actual) Larger<T>(T a, T b, string expected)
    {
        var (method, problem) = FindLarger();
        string actual;
        if (method is null || problem is not null)
        {
            actual = problem!;
        }
        else if (!method.IsGenericMethodDefinition)
        {
            actual = "Larger is not generic";
        }
        else if (!method.IsStatic)
        {
            actual = "Larger is not static";
        }
        else
        {
            actual = Closed(method, typeof(T)) is { } closed ? Invoke(closed, null, a, b) : $"Larger<{TypeName(typeof(T))}> is not allowed: check the constraint of T";
        }

        return ($"Shelf.Larger({Shown(a)}, {Shown(b)})", expected, actual);
    }

    private static global::System.Reflection.MethodInfo? Closed(global::System.Reflection.MethodInfo method, global::System.Type argument)
    {
        try
        {
            return method.MakeGenericMethod(argument);
        }
        catch (global::System.ArgumentException)
        {
            return null;
        }
    }

    // The failure of the player's code is the check's outcome; a guard that tripped is not (the engine reports it).
    private static string Invoke(global::System.Reflection.MethodBase method, object? target, params object?[] arguments)
    {
        try
        {
            return Shown(method.Invoke(target, arguments));
        }
        catch (global::System.Reflection.TargetInvocationException failure) when (!global::__LoopGuard.Tripped)
        {
            return $"throws {failure.InnerException!.GetType().Name}";
        }
    }

    private static string TypeName(global::System.Type type) =>
        type.IsGenericParameter ? "T"
        : type.IsArray ? TypeName(type.GetElementType()!) + "[]"
        : type.IsGenericType && type.Name.Contains((char)96) ? type.Name[..type.Name.IndexOf((char)96)] + "<" + GenericArguments(type) + ">"
        : type == typeof(int) ? "int"
        : type == typeof(string) ? "string"
        : type == typeof(double) ? "double"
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
