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

        yield return Flask<string>("\"moon\"", ("Put", "moon"), ("Take", null));
        yield return Flask<string>("\"sun\"", ("Put", "sun"), ("Take", null));
        yield return Flask<string>("false", ("Put", "moon"), ("IsEmpty", null));
        yield return Flask<string>("throws InvalidOperationException", ("Take", null));

        yield return Flask<double>("2.5", ("Put", 2.5), ("Take", null));

        yield return Larger(3, 7, "7");
        yield return Larger(9, 4, "9");
        yield return Larger("ant", "bee", "\"bee\"");
        yield return Larger("pear", "apple", "\"pear\"");
        yield return Larger(1.5, 0.5, "1.5");
    }

    private const global::System.Reflection.BindingFlags Members =
        global::System.Reflection.BindingFlags.Public | global::System.Reflection.BindingFlags.Instance | global::System.Reflection.BindingFlags.Static;

    private static global::System.Type? FlaskDefinition() => typeof(Validation).Assembly.GetType("Flask`1");

    private static global::System.Type? ShelfType() => typeof(Validation).Assembly.GetType("Shelf");

    private static string FlaskKind() =>
        FlaskDefinition() is { } flask ? (flask.IsValueType ? "generic struct" : "generic class")
        : typeof(Validation).Assembly.GetType("Flask") is not null ? "not generic"
        : "no Flask";

    private static string FlaskPutParameter()
    {
        if (FlaskDefinition() is not { } flask)
        {
            return FlaskKind();
        }

        var parameters = flask.GetMethod("Put", Members)?.GetParameters();
        return parameters is [var only] ? TypeName(only.ParameterType) : "no Put with one parameter";
    }

    private static string FlaskTakeReturns() =>
        FlaskDefinition() is not { } flask ? FlaskKind()
        : flask.GetMethod("Take", global::System.Type.EmptyTypes) is { } take ? TypeName(take.ReturnType)
        : "no Take()";

    private static string ShelfKind() =>
        ShelfType() is not { } shelf ? "no Shelf"
        : shelf.IsAbstract && shelf.IsSealed ? "static class"
        : shelf.IsValueType ? "struct"
        : shelf.IsAbstract ? "abstract class"
        : "class";

    private static global::System.Reflection.MethodInfo? LargerMethod() => ShelfType()?.GetMethod("Larger", Members);

    private static string LargerConstraint()
    {
        if (LargerMethod() is not { } larger)
        {
            return ShelfType() is null ? "no Shelf" : "no Larger";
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
        var definition = FlaskDefinition();
        if (definition is null)
        {
            return FlaskKind() == "not generic" ? "Flask is not generic" : "no Flask<T>";
        }

        object flask;
        try
        {
            flask = global::System.Activator.CreateInstance(definition.MakeGenericType(element))!;
        }
        catch (global::System.ArgumentException)
        {
            return $"Flask<{TypeName(element)}> is not allowed: check the constraint of T";
        }
        catch (global::System.MissingMethodException)
        {
            return "Flask needs a public constructor without parameters";
        }

        var result = "ok";
        foreach (var step in steps)
        {
            result = Member(flask, element, step);
            if (result.StartsWith("throws", global::System.StringComparison.Ordinal))
            {
                return result;
            }
        }

        return result;
    }

    private static string Member(object flask, global::System.Type element, (string Member, object? Argument) step)
    {
        var type = flask.GetType();
        switch (step.Member)
        {
            case "Put":
                return type.GetMethod("Put", [element]) is { } put ? Invoke(put, flask, step.Argument) : $"no Put({TypeName(element)})";
            case "Take":
                return type.GetMethod("Take", global::System.Type.EmptyTypes) is { } take ? Invoke(take, flask) : "no Take()";
            default:
                if (type.GetProperty("IsEmpty", Members) is { } property)
                {
                    return Invoke(property.GetMethod!, flask);
                }

                return type.GetField("IsEmpty", Members) is { } field
                    ? Shown(field.GetValue(flask))
                    : type.GetMethod("IsEmpty", global::System.Type.EmptyTypes) is not null ? "IsEmpty is a method: write it without ()" : "no IsEmpty";
        }
    }

    private static (string Case, string Expected, string Actual) Larger<T>(T a, T b, string expected)
    {
        var method = LargerMethod();
        string actual;
        if (method is null)
        {
            actual = ShelfType() is null ? "no Shelf" : "no Larger";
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
        : type.IsGenericType ? type.Name[..type.Name.IndexOf((char)96)] + "<" + GenericArguments(type) + ">"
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
