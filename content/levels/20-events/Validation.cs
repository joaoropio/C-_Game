public static class Validation
{
    public static global::System.Collections.Generic.IEnumerable<(string Case, string Expected, string Actual)> Run()
    {
        // The player's Bell is found by name and used by reflection, so that a Rang that is a field, a static event or an
        // event of another type, or a Ring with other parameters, show up as explained checks and not as compiler errors
        // about the Validation. The Validation subscribes with delegates of its own (EventInfo.AddEventHandler), the way
        // `bell.Rang += handler` would.
        yield return ("typeof(Bell).Rang", "event", Safe(RangKind));
        yield return ("typeof(Bell).Rang type", "Action<int>", Safe(RangType));
        yield return ("Bell.Ring parameters", "int", Safe(RingParameters));

        yield return ("var b = new Bell(); b.Rang += n => got.Add(n); b.Ring(3); got", "{ 3 }", Play(OneSubscriber(3)));
        yield return ("var b = new Bell(); b.Rang += n => got.Add(n); b.Ring(7); b.Ring(2); got", "{ 7, 2 }", Play(OneSubscriber(7, 2)));
        yield return ("b.Rang += n => first.Add(n); b.Rang += n => second.Add(n); b.Ring(4); first", "{ 4 }", Play(TwoSubscribers(first: true)));
        yield return ("b.Rang += n => first.Add(n); b.Rang += n => second.Add(n); b.Ring(4); second", "{ 4 }", Play(TwoSubscribers(first: false)));
        yield return ("new Bell().Ring(1)", "no exception", Play(NoSubscribers));
        yield return ("b.Rang += handler; b.Ring(1); b.Rang -= handler; b.Ring(2); got", "{ 1 }", Play(Unsubscribed));
        yield return ("b.Rang += a; b.Rang += c; b.Ring(1); b.Rang -= a; b.Ring(2); a", "{ 1 }", Play(OneOfTwoRemoved(removed: true)));
        yield return ("b.Rang += a; b.Rang += c; b.Ring(1); b.Rang -= a; b.Ring(2); c", "{ 1, 2 }", Play(OneOfTwoRemoved(removed: false)));
        yield return ("var b = new Bell(); var other = new Bell(); b.Rang += n => got.Add(n); other.Ring(5); got", "{ }", Play(AnotherBellRings));
    }

    private const global::System.Reflection.BindingFlags Members =
        global::System.Reflection.BindingFlags.Public | global::System.Reflection.BindingFlags.NonPublic
        | global::System.Reflection.BindingFlags.Instance | global::System.Reflection.BindingFlags.Static;

    // What the Validation subscribes: it remembers every number it was told.
    private sealed class Listener
    {
        private readonly global::System.Collections.Generic.List<int> heard = new();

        public Listener()
        {
            Handler = Hear;
        }

        public global::System.Action<int> Handler { get; }

        public string Heard => heard.Count == 0 ? "{ }" : "{ " + string.Join(", ", heard) + " }";

        private void Hear(int number) => heard.Add(number);
    }

    // The player's Bell, ready to subscribe to and to ring.
    private sealed class Rig(object bell, global::System.Reflection.EventInfo rang, global::System.Reflection.MethodInfo ring)
    {
        public static Rig Create()
        {
            var type = BellType() ?? throw new ShapeException(BellProblem());
            if (type.IsByRefLike)
            {
                throw new ShapeException("Bell must not be a ref struct");
            }

            if (type.IsAbstract)
            {
                throw new ShapeException("Bell must not be abstract or static");
            }

            var (rang, problem) = FindRang(type);
            if (rang is null)
            {
                throw new ShapeException(problem!);
            }

            var (ring, ringProblem) = FindRing(type);
            if (ring is null)
            {
                throw new ShapeException(ringProblem!);
            }

            var constructor = type.GetConstructor(global::System.Type.EmptyTypes) ?? throw new ShapeException("Bell needs a public constructor without parameters");
            return new Rig(constructor.Invoke(null), rang, ring);
        }

        public void Subscribe(Listener listener) => rang.AddEventHandler(bell, listener.Handler);

        public void Unsubscribe(Listener listener) => rang.RemoveEventHandler(bell, listener.Handler);

        public void Ring(int times) => ring.Invoke(bell, [times]);
    }

    private sealed class ShapeException(string message) : global::System.Exception(message);

    private static global::System.Type? BellType() => typeof(Validation).Assembly.GetType("Bell");

    // "event", "static event", "non-public event", "field", "property", or why there is nothing to look at.
    private static string RangKind()
    {
        if (BellType() is not { } bell)
        {
            return BellProblem();
        }

        if (bell.GetEvent("Rang", Members) is { } rang)
        {
            return rang.AddMethod is not { IsPublic: true } ? "non-public event" : rang.AddMethod.IsStatic ? "static event" : "event";
        }

        return bell.GetField("Rang", Members) is not null ? "field"
            : bell.GetProperty("Rang", Members) is not null ? "property"
            : "no Rang";
    }

    private static string RangType()
    {
        if (BellType() is not { } bell)
        {
            return BellProblem();
        }

        return bell.GetEvent("Rang", Members) is { } rang ? TypeName(rang.EventHandlerType!)
            : bell.GetField("Rang", Members) is { } field ? TypeName(field.FieldType)
            : bell.GetProperty("Rang", Members) is { } property ? TypeName(property.PropertyType)
            : "no Rang";
    }

    private static (global::System.Reflection.EventInfo? Rang, string? Problem) FindRang(global::System.Type bell) =>
        RangKind() switch
        {
            "event" when bell.GetEvent("Rang", Members)!.EventHandlerType == typeof(global::System.Action<int>) => (bell.GetEvent("Rang", Members), null),
            "event" => (null, "Rang must be an Action<int> event"),
            "static event" => (null, "Rang must not be static"),
            "non-public event" => (null, "Rang must be public"),
            "field" or "property" => (null, "Rang must be an event"),
            _ => (null, "no Rang"),
        };

    private static (global::System.Reflection.MethodInfo? Ring, string? Problem) FindRing(global::System.Type bell)
    {
        string? problem = null;
        foreach (var method in bell.GetMethods(Members))
        {
            var parameters = method.GetParameters();
            if (method.Name != "Ring" || parameters.Length != 1 || parameters[0].ParameterType != typeof(int))
            {
                continue;
            }

            var found = !method.IsPublic ? "Ring must be public"
                : method.IsStatic ? "Ring must not be static"
                : method.ContainsGenericParameters ? "Ring must not be generic"
                : method.ReturnType.IsByRefLike ? "Ring must not return a ref struct"
                : null;
            if (found is null)
            {
                return (method, null);
            }

            problem ??= found;
        }

        return (null, problem ?? (HasMethodNamed(bell, "Ring") ? "Ring must take one int" : "no Ring"));
    }

    private static bool HasMethodNamed(global::System.Type type, string name)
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

    private static string BellProblem()
    {
        foreach (var type in typeof(Validation).Assembly.GetTypes())
        {
            if (type.Name.StartsWith("Bell`", global::System.StringComparison.Ordinal))
            {
                return "Bell must not be generic";
            }
        }

        return "no Bell";
    }

    private static string RingParameters()
    {
        if (BellType() is not { } bell)
        {
            return BellProblem();
        }

        var (ring, problem) = FindRing(bell);
        if (ring is not null)
        {
            return ParameterNames(ring);
        }

        // Which parameters there are is the useful part when the ones asked for are not there.
        foreach (var method in bell.GetMethods(Members))
        {
            if (method.Name == "Ring")
            {
                return ParameterNames(method);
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

    private static global::System.Func<Rig, string> OneSubscriber(params int[] rings) => rig =>
    {
        var listener = new Listener();
        rig.Subscribe(listener);
        foreach (var times in rings)
        {
            rig.Ring(times);
        }

        return listener.Heard;
    };

    private static global::System.Func<Rig, string> TwoSubscribers(bool first) => rig =>
    {
        var one = new Listener();
        var two = new Listener();
        rig.Subscribe(one);
        rig.Subscribe(two);
        rig.Ring(4);
        return (first ? one : two).Heard;
    };

    private static string NoSubscribers(Rig rig)
    {
        rig.Ring(1);
        return "no exception";
    }

    private static string Unsubscribed(Rig rig)
    {
        var listener = new Listener();
        rig.Subscribe(listener);
        rig.Ring(1);
        rig.Unsubscribe(listener);
        rig.Ring(2);
        return listener.Heard;
    }

    private static global::System.Func<Rig, string> OneOfTwoRemoved(bool removed) => rig =>
    {
        var a = new Listener();
        var c = new Listener();
        rig.Subscribe(a);
        rig.Subscribe(c);
        rig.Ring(1);
        rig.Unsubscribe(a);
        rig.Ring(2);
        return (removed ? a : c).Heard;
    };

    private static string AnotherBellRings(Rig rig)
    {
        var listener = new Listener();
        rig.Subscribe(listener);
        Rig.Create().Ring(5);
        return listener.Heard;
    }

    // What reflection itself refuses to do with the player's Bell (a member hidden with `new`, a ref struct, a Span result) is
    // an explained Actual, never an error of the Validation.
    private static bool IsReflectionFailure(global::System.Exception failure) =>
        failure is global::System.ArgumentException or global::System.InvalidOperationException or global::System.MemberAccessException
            or global::System.Reflection.TargetException or global::System.Reflection.AmbiguousMatchException or global::System.NotSupportedException;

    private static string Safe(global::System.Func<string> describe)
    {
        try
        {
            return describe();
        }
        catch (global::System.Reflection.AmbiguousMatchException)
        {
            return "Rang is declared twice (new)";
        }
        catch (global::System.Exception failure) when (IsReflectionFailure(failure))
        {
            return $"cannot use Bell: {failure.GetType().Name}";
        }
    }

    // The failure of the player's code is the check's outcome; a guard that tripped is not (the engine reports it).
    private static string Play(global::System.Func<Rig, string> script)
    {
        try
        {
            return script(Rig.Create());
        }
        catch (ShapeException problem)
        {
            return problem.Message;
        }
        catch (global::System.Reflection.AmbiguousMatchException)
        {
            return "Rang is declared twice (new)";
        }
        catch (global::System.Exception failure) when (IsReflectionFailure(failure))
        {
            return $"cannot use Bell: {failure.GetType().Name}";
        }
        catch (global::System.Reflection.TargetInvocationException failure) when (!global::__LoopGuard.Tripped)
        {
            return $"throws {failure.InnerException!.GetType().Name}";
        }
    }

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
}
