public static class Validation
{
    public static global::System.Collections.Generic.IEnumerable<(string Case, string Expected, string Actual)> Run()
    {
        // The player's class is found by name and used by reflection, so that a Vials that is not static, a method with another
        // signature (Strength(int) instead of Strength(int?)) or a missing method show up as explained checks and not as
        // compiler errors about the Validation. A `string?` is a plain string at run time, so a missing `?` is read back from the
        // nullable annotation the compiler records (NullabilityInfoContext), and the methods are also judged by what they do with null.
        yield return ("typeof(Vials)", "static class", Safe(VialsKind));
        yield return ("Vials.Strength signature", "int (int?)", Safe(() => Signature(Strength, typeof(int?), "an int?")));
        yield return ("Vials.NameLength signature", "int (string?)", Safe(() => Signature(NameLength, typeof(string), "a string?")));
        yield return ("Vials.Owner signature", "string (string?)", Safe(() => Signature(Owner, typeof(string), "a string?")));

        yield return StrengthCheck("Vials.Strength(null)", "0", null);
        yield return StrengthCheck("Vials.Strength(5)", "5", 5);
        yield return StrengthCheck("Vials.Strength(0)", "0", 0);
        yield return StrengthCheck("Vials.Strength(-3)", "-3", -3);
        yield return StrengthCheck("Vials.Strength(120)", "120", 120);

        yield return NameLengthCheck("Vials.NameLength(null)", "0", null);
        yield return NameLengthCheck("Vials.NameLength(\"\")", "0", "");
        yield return NameLengthCheck("Vials.NameLength(\"Fire\")", "4", "Fire");
        yield return NameLengthCheck("Vials.NameLength(\"Ice\")", "3", "Ice");
        yield return NameLengthCheck("Vials.NameLength(\"two words\")", "9", "two words");

        yield return OwnerCheck("Vials.Owner(null)", "\"nobody\"", null);
        yield return OwnerCheck("Vials.Owner(\"\")", "\"nobody\"", "");
        yield return OwnerCheck("Vials.Owner(\"Mira\")", "\"Mira\"", "Mira");
        yield return OwnerCheck("Vials.Owner(\"Ox\")", "\"Ox\"", "Ox");
        yield return OwnerCheck("Vials.Owner(\" \")", "\" \"", " ");

        // The same inputs again, apart from their first rows, so that answers learned by call order or kept in static state fail.
        yield return StrengthCheck("Vials.Strength(5)", "5", 5);
        yield return NameLengthCheck("Vials.NameLength(\"Fire\")", "4", "Fire");
        yield return OwnerCheck("Vials.Owner(\"Mira\")", "\"Mira\"", "Mira");
    }

    private const string Strength = "Strength";

    private const string NameLength = "NameLength";

    private const string Owner = "Owner";

    private const global::System.Reflection.BindingFlags Members =
        global::System.Reflection.BindingFlags.Public | global::System.Reflection.BindingFlags.NonPublic
        | global::System.Reflection.BindingFlags.Instance | global::System.Reflection.BindingFlags.Static;

    private sealed class ShapeException(string message) : global::System.Exception(message);

    private static global::System.Type? VialsType() => typeof(Validation).Assembly.GetType("Vials");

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

    private static string VialsKind() =>
        VialsType() is not { } vials ? GenericProblem("Vials")
        : vials.IsAbstract && vials.IsSealed ? "static class"
        : vials.IsValueType ? "struct"
        : vials.IsInterface ? "interface"
        : vials.IsAbstract ? "abstract class"
        : "class";

    private static (string Case, string Expected, string Actual) StrengthCheck(string checkCase, string expected, int? argument) =>
        (checkCase, expected, Play(() => Call(Strength, typeof(int?), "an int?", typeof(int), argument)));

    private static (string Case, string Expected, string Actual) NameLengthCheck(string checkCase, string expected, string? argument) =>
        (checkCase, expected, Play(() => Call(NameLength, typeof(string), "a string?", typeof(int), argument)));

    private static (string Case, string Expected, string Actual) OwnerCheck(string checkCase, string expected, string? argument) =>
        (checkCase, expected, Play(() => Call(Owner, typeof(string), "a string?", typeof(string), argument)));

    // Calls the player's method with one argument (null is a value like any other here) and shows what it returned.
    private static string Call(string name, global::System.Type parameter, string parameterText, global::System.Type returnType, object? argument)
    {
        var (method, problem) = Find(name, parameter, parameterText);
        if (method is null || problem is not null)
        {
            throw new ShapeException(problem!);
        }

        return method.ReturnType == returnType
            ? Shown(method.Invoke(null, [argument]))
            : throw new ShapeException(name + " must return " + TypeName(returnType));
    }

    // The public static method called `name` that takes exactly the parameter, and why it cannot be used when it cannot.
    // The method is also returned when it exists but has a problem, so that its signature can be shown.
    private static (global::System.Reflection.MethodInfo? Method, string? Problem) Find(string name, global::System.Type parameter, string parameterText)
    {
        if (VialsType() is not { } vials)
        {
            return (null, GenericProblem("Vials"));
        }

        var named = new global::System.Collections.Generic.List<global::System.Reflection.MethodInfo>();
        var fitting = new global::System.Collections.Generic.List<global::System.Reflection.MethodInfo>();
        foreach (var method in vials.GetMethods(Members))
        {
            if (method.Name != name)
            {
                continue;
            }

            named.Add(method);
            var parameters = method.GetParameters();
            if (parameters.Length == 1 && parameters[0].ParameterType == parameter)
            {
                fitting.Add(method);
            }
        }

        if (fitting.Count > 1)
        {
            return (null, "two " + name + "(" + TypeName(parameter) + ") methods: keep only one");
        }

        if (fitting.Count == 0)
        {
            return (null, named.Count == 0 ? (HasOtherMember(vials, name) ? name + " must be a method" : "no " + name)
                : named.Exists(method => method.IsGenericMethodDefinition) ? name + " must not be generic"
                : name + " must take " + parameterText);
        }

        var found = fitting[0];
        return (found, found.IsGenericMethodDefinition ? name + " must not be generic"
            : !found.IsPublic ? name + " must be public"
            : !found.IsStatic ? name + " must be static"
            : LacksQuestionMark(found.GetParameters()[0]) ? name + " must take " + parameterText
            : null);
    }

    private static bool HasOtherMember(global::System.Type vials, string name) =>
        vials.GetField(name, Members) is not null || vials.GetProperty(name, Members) is not null;

    // A string parameter written without the `?`: the compiler records the annotation in the assembly, and
    // NullabilityInfoContext reads it back (a `string?` and a `string` are the same type at run time).
    private static bool LacksQuestionMark(global::System.Reflection.ParameterInfo parameter) =>
        parameter.ParameterType == typeof(string)
        && new global::System.Reflection.NullabilityInfoContext().Create(parameter).WriteState != global::System.Reflection.NullabilityState.Nullable;

    private static string Signature(string name, global::System.Type parameter, string parameterText)
    {
        var (method, problem) = Find(name, parameter, parameterText);
        return problem is null || (method is not null && problem == name + " must take " + parameterText) ? Describe(method!)
            : method is null && OnlyMethodNamed(name) is { IsGenericMethodDefinition: false } only ? Describe(only)
            : problem;
    }

    // The one method with that name, whatever its parameters; null when there is none or when there are several.
    private static global::System.Reflection.MethodInfo? OnlyMethodNamed(string name)
    {
        global::System.Reflection.MethodInfo? only = null;
        foreach (var method in VialsType()?.GetMethods(Members) ?? [])
        {
            if (method.Name != name)
            {
                continue;
            }

            if (only is not null)
            {
                return null;
            }

            only = method;
        }

        return only;
    }

    private static string Describe(global::System.Reflection.MethodInfo method)
    {
        var names = new global::System.Collections.Generic.List<string>();
        foreach (var parameter in method.GetParameters())
        {
            names.Add(parameter.ParameterType == typeof(string) && !LacksQuestionMark(parameter) ? "string?" : TypeName(parameter.ParameterType));
        }

        return TypeName(method.ReturnType) + " (" + string.Join(", ", names) + ")";
    }

    // What reflection itself refuses to do with the player's types (a member hidden with `new`, an ambiguous name) is an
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
        int number => number.ToString(global::System.Globalization.CultureInfo.InvariantCulture),
        _ => value.ToString()!,
    };

    private static string TypeName(global::System.Type type) =>
        type.IsByRef ? "ref " + TypeName(type.GetElementType()!)
        : global::System.Nullable.GetUnderlyingType(type) is { } underlying ? TypeName(underlying) + "?"
        : type.IsGenericType && type.Name.Contains((char)96) ? type.Name[..type.Name.IndexOf((char)96)] + "<" + GenericArguments(type) + ">"
        : type.IsArray ? TypeName(type.GetElementType()!) + "[]"
        : type == typeof(void) ? "void"
        : type == typeof(int) ? "int"
        : type == typeof(string) ? "string"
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
