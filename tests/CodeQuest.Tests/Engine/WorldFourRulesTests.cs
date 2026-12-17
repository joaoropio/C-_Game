using CodeQuest.Core;
using CodeQuest.Core.Running;
using CodeQuest.Engine;

namespace CodeQuest.Tests.Engine;

// World 4 lifts the rejection of generics, delegates, events and records, with three new rules: no generic code that
// uses itself with an ever larger type (a stack overflow no guard can catch), a type parameter weighs 1 KB, and a
// record is immutable and never points to itself (its generated ToString/Equals/GetHashCode have no guard).
// The programs that could overflow the stack are asserted REJECTED before running: if the check regresses these
// tests would crash the test host, so never loosen them. Worlds 1 to 3 are covered by their own test classes.
public class WorldFourRulesTests
{
    private const string Template = "// {{PLAYER_CODE}}";

    private const string Recursion = "The spell keeps calling itself and never stops (infinite recursion).";

    private readonly RoslynCodeRunner _runner = new();
    private readonly PlayerCompiler _compiler = new();

    // The probe is the body of a method returning object; the single check passes when its text equals the expectation.
    private static string ValidationFor(string probe, string expected) => $$"""
        public static class Validation
        {
            public static global::System.Collections.Generic.IEnumerable<(string Case, string Expected, string Actual)> Run()
            {
                yield return ("probe", "{{expected}}", global::System.Convert.ToString(Probe(), global::System.Globalization.CultureInfo.InvariantCulture)!);
            }

            private static object Probe()
            {
                {{probe}}
            }
        }
        """;

    private Task<RunResult> Run(string playerCode, string probe = "return 1;", string expected = "1", int world = 4) =>
        _runner.RunAsync(new RunRequest(Template, playerCode, ValidationFor(probe, expected), world), Language.En, CancellationToken.None);

    // The five features World 4 unlocks, each with a probe that proves it really runs.
    public static TheoryData<string, string, string> UnlockedPrograms => new()
    {
        { "class Flask<T> { T item = default!; public void Put(T x) { item = x; } public T Take() => item; }", "var f = new Flask<string>(); f.Put(\"ant\"); return f.Take();", "ant" },
        { "static class Shelf { public static T Larger<T>(T a, T b) where T : System.IComparable<T> => a.CompareTo(b) >= 0 ? a : b; }", "return Shelf.Larger(3, 7);", "7" },
        { "delegate int Brew(int p);\nstatic class C { public static int Twice(Brew b, int p) => b(b(p)); }", "return C.Twice(x => x + 1, 3);", "5" },
        { "class Bell { public event System.Action<int>? Rang; public void Ring(int n) => Rang?.Invoke(n); }", "var b = new Bell(); int t = 0; b.Rang += n => t += n; b.Ring(4); return t;", "4" },
        { "record Potion(string Name, int Power);", "return new Potion(\"Fire\", 3).Name;", "Fire" },
        { "record struct Rune(int Power);", "return new Rune(5).Power;", "5" },
    };

    [Theory]
    [MemberData(nameof(UnlockedPrograms))]
    public async Task Run_WorldFourFeatures_Passed(string playerCode, string probe, string expected) =>
        Assert.IsType<Passed>(await Run(playerCode, probe, expected));

    [Theory]
    [MemberData(nameof(UnlockedPrograms))]
    public async Task Run_SameProgramsInWorldThree_Rejected(string playerCode, string probe, string expected)
    {
        var rejected = Assert.IsType<CodeRejected>(await Run(playerCode, probe, expected, world: 3));

        Assert.Equal(1, rejected.Line);
    }

    [Theory]
    [InlineData("class Flask<T> { }", "You can't write generics (<T>) yet: they arrive in World 4.")]
    [InlineData("record Potion(string Name, int Power);", "You can't write records here yet.")]
    [InlineData("record struct Rune(int Power);", "You can't write records here yet.")]
    [InlineData("delegate int Brew(int p);", "You can't write delegates here yet.")]
    [InlineData("class Bell { public event System.Action<int>? Rang; }", "You can't write events here yet.")]
    public async Task Run_WorldThreeKeepsItsMessages(string playerCode, string reason) =>
        Assert.Equal(reason, Assert.IsType<CodeRejected>(await Run(playerCode, world: 3)).Reason.En);

    [Theory]
    [InlineData("namespace N { class A { } }")]
    [InlineData("class A { ~A() { } }")]
    [InlineData("class A { public static A operator +(A a, A b) => a; }")]
    [InlineData("class A { public static implicit operator int(A a) => 1; }")]
    [InlineData("class A { async void F() { } }")]
    [InlineData("class A { extern void F(); }")]
    [InlineData("class __A { }")]
    public async Task Run_StillRejectedInWorldFour(string playerCode) =>
        Assert.IsType<CodeRejected>(await Run(playerCode));

    // B01, B02, B03 of the World 3 review and the tuple variant: the type grows on every call. Rejected, never run.
    [Theory]
    [InlineData("class P<T> { public T a = default!; }\nclass A { public static int F<T>(int n) { return n == 0 ? 1 : F<P<T>>(n - 1); } }", "F", 2)]
    [InlineData("class P<T> { public T a = default!; }\nstatic class H<T> { public static int G(int n) { return n == 0 ? 1 : H<P<T>>.G(n - 1); } }", "H", 2)]
    [InlineData("class P<T> { public T a = default!; }\nclass A { public static int F<T>(T v, int n) { var x = new P<T> { a = v }; return n == 0 ? 1 : F(x, n - 1); } }", "F", 2)]
    [InlineData("class A { public static int F<T>(int n) { return n == 0 ? 1 : F<(T, T)>(n - 1); } }", "F", 1)]
    [InlineData("class A { public static int F<T>(int n) { return n == 0 ? 1 : F<List<T>>(n - 1); } }", "F", 1)]
    [InlineData("class A { public static int F<T>(int n) { return n == 0 ? 1 : F<T[]>(n - 1); } }", "F", 1)]
    [InlineData("struct P<T> { public T a; }\nclass A { public static int F<T>(P<T> p, int n) { return n == 0 ? 1 : F(new P<P<T>>(), n - 1); } }", "F", 2)]
    [InlineData("class N<T> { public N<N<T>>? Next; }", "N", 1)]
    [InlineData("class A<T> { public static int G(int n) => n == 0 ? 1 : B<T>.G(n - 1); }\nclass B<T> { public static int G(int n) => n == 0 ? 1 : A<List<T>>.G(n - 1); }", "A", 2)]
    [InlineData("class A { public static int F<T>(int n) { int Local<U>(int k) => k == 0 ? 1 : Local<List<U>>(k - 1); return Local<T>(n); } }", "Local", 1)]
    [InlineData("class A { public static void F<T>(T v, int n) { if (n > 0) F(new { a = v }, n - 1); } }", "F", 1)]
    [InlineData("class A { public static void F<T>(T v, int n) { if (n > 0) F(() => v, n - 1); } }", "F", 1)]
    [InlineData("class A { public static void F<T>(T v, int n) { if (n > 0) F((v, 1), n - 1); } }", "F", 1)]
    [InlineData("class A { public static void F<T>(T v, int n) { System.Action<List<T>> a = F; } static void F<U>(U u) { } }", "F", 1)]
    [InlineData("class O<T> { class In { public void M(int n) { if (n > 0) new O<List<T>>.In().M(n - 1); } } }", "O", 1)]
    [InlineData("interface I { void M<T>(int n); }\nclass C : I { public void M<T>(int n) { if (n > 0) ((I)this).M<List<T>>(n - 1); } }", "M", 2)]
    [InlineData("class C<T> { public static void M(int n) { if (n > 0) { var f = () => C<IEnumerable<T>>.M(n - 1); f(); } } }", "C", 1)]
    public void Compile_GenericCodeThatUsesItselfWithABiggerType_RejectedAndNeverRuns(string playerCode, string name, int line)
    {
        // Compile only: these programs would overflow the stack if they ran.
        var rejected = _compiler.Compile(new RunRequest(Template, playerCode, ValidationFor("return 1;", "1"), World: 4)).Rejected!;

        Assert.Contains($"\"{name}\" chama-se a si próprio com um tipo cada vez maior", rejected.Reason.Pt);
        Assert.Contains($"\"{name}\" calls itself with an ever larger type", rejected.Reason.En);
        Assert.Equal(line, rejected.Line);
    }

    [Theory]
    [InlineData("class P<T> { public T a = default!; }\nclass A { public static int F<T>(T v, int n) { return n == 0 ? 1 : F(v, n - 1); } }", "return A.F(1, 5);", "1")]
    [InlineData("class A { public static int F<T>(List<T> v, int n) { return n == 0 ? v.Count : F<T>(v, n - 1); } }", "return A.F(new List<int> { 1, 2 }, 5);", "2")]
    [InlineData("class Stack2<T> { readonly List<T> items = new(); public void Push(T x) => items.Add(x); public T Peek() => items[^1]; }", "var s = new Stack2<int>(); s.Push(4); return s.Peek();", "4")]
    [InlineData("class Pair<A, B> { public A First = default!; public B Second = default!; }", "var p = new Pair<int, string> { First = 1, Second = \"x\" }; return p.First + p.Second;", "1x")]
    [InlineData("class A { public static int F<T>(int n) { return n == 0 ? 1 : F<int>(n - 1); } }", "return A.F<string>(3);", "1")]
    public async Task Run_GenericCodeThatDoesNotGrow_Passed(string playerCode, string probe, string expected) =>
        Assert.IsType<Passed>(await Run(playerCode, probe, expected));

    [Fact]
    public async Task Run_StructWithTwoTypeParameterFields_RejectedBySize()
    {
        var rejected = Assert.IsType<CodeRejected>(await Run("struct Pair<T> { public T a; public T b; }"));

        Assert.Equal("The struct \"Pair\" is too big (over 1 KB) and would blow the stack: use a class or fewer fields.", rejected.Reason.En);
        Assert.Equal(1, rejected.Line);
    }

    [Fact]
    public async Task Run_StructWithOneTypeParameterField_Passed() =>
        Assert.IsType<Passed>(await Run("struct Box<T> { public T v; }", "var b = new Box<int> { v = 4 }; return b.v;", "4"));

    // A type parameter weighs 1 KB in the frame budget too: 33 temporaries of type T are over 32 KB.
    [Fact]
    public async Task Run_ManyTypeParameterValuesInOneBody_RejectedByTheFrameBudget()
    {
        var body = string.Concat(Enumerable.Range(0, 40).Select(i => $"var v{i} = x; "));
        var rejected = Assert.IsType<CodeRejected>(await Run($"class A {{ public static void F<T>(T x) {{ {body} }} }}"));

        Assert.Contains("32 KB", rejected.Reason.En);
    }

    [Fact]
    public async Task Run_FewTypeParameterValuesInOneBody_Passed() =>
        Assert.IsType<Passed>(await Run("class A { public static T F<T>(T x) { var a = x; var b = a; return b; } }"));

    private static string Immutable(string reason) => $"A record is immutable: {reason} is not allowed here (use init or the record's parameters).";

    [Theory]
    [InlineData("record R(int X) { public int Y { get; set; } }", "a set accessor")]
    [InlineData("record R(int X) { public int Y { get { return 1; } set { } } }", "a set accessor")]
    [InlineData("record R(int X) { public int[] Y { get => new int[1]; } public int this[int i] { get => 1; set { } } }", "a set accessor")]
    [InlineData("record R(int X) { public int Y; }", "a field that is not readonly")]
    [InlineData("record R(int X) { static int count; }", "a field that is not readonly")]
    [InlineData("record struct R(int X) { public int Y; }", "a field that is not readonly")]
    [InlineData("record R(int X) { public event System.Action? E; }", "an event field")]
    [InlineData("record R { public R Self; public R() { Self = this; } }", "a field that is not readonly")]
    [InlineData("record R { public readonly R Self; public R() { Self = this; } }", "this as a value")]
    [InlineData("record R { public R? Self { get; init; } public R() { Self = this; } }", "this as a value")]
    [InlineData("record R { public readonly object Self; public R() { Self = (object)this; } }", "this as a value")]
    [InlineData("record R { public readonly System.Func<R> F; public R() { F = () => this; } }", "this as a value")]
    [InlineData("record R { public readonly object Self = this; }", "this as a value")]
    [InlineData("record R { public object Self { get; } = this; }", "this as a value")]
    [InlineData("record R(int X) { public R(string s) : this(Helper(this)) { } static int Helper(object o) => 1; }", "this as a value")]
    [InlineData("record struct R { public readonly R? Self; public R() { Self = this; } }", "this as a value")]
    public async Task Run_RecordThatCouldPointToItself_RejectedBeforeRunning(string playerCode, string what)
    {
        var rejected = Assert.IsType<CodeRejected>(await Run(playerCode));

        Assert.Equal(Immutable(what), rejected.Reason.En);
        Assert.Equal("Um record é imutável: " + PortugueseWhat(what) + " não é permitido aqui (usa init ou parâmetros do record).", rejected.Reason.Pt);
        Assert.Equal(1, rejected.Line);
    }

    private static string PortugueseWhat(string what) => what switch
    {
        "a set accessor" => "um acessor set",
        "a field that is not readonly" => "um campo que não é readonly",
        "an event field" => "um evento do tipo campo",
        _ => "this como valor",
    };

    [Theory]
    [InlineData("record Potion(string Name, int Power);", "return new Potion(\"Fire\", 3).ToString();", "Potion { Name = Fire, Power = 3 }")]
    [InlineData("record Potion(string Name, int Power);", "return new Potion(\"Fire\", 3) == new Potion(\"Fire\", 3);", "True")]
    [InlineData("record Potion(string Name, int Power);", "return new Potion(\"Fire\", 3) == new Potion(\"Fire\", 4);", "False")]
    [InlineData("record Potion(string Name, int Power);", "return new Potion(\"Fire\", 3).GetHashCode() == new Potion(\"Fire\", 3).GetHashCode();", "True")]
    [InlineData("record Potion(string Name, int Power);", "var p = new Potion(\"Fire\", 3); var q = p with { Power = 9 }; return p.Power + \"/\" + q.Power;", "3/9")]
    [InlineData("record Potion { public string Name { get; init; } = \"\"; public int Power { get; init; } }", "var p = new Potion { Name = \"Ice\", Power = 2 }; return p;", "Potion { Name = Ice, Power = 2 }")]
    [InlineData("record Potion { public string Name { get; } public Potion(string name) { this.Name = name; } public string Shout() => this.Name.ToUpper(); }", "return new Potion(\"ice\").Shout();", "ICE")]
    [InlineData("record Potion(string Name) { public readonly int Max = 5; public static readonly Potion Water = new(\"water\"); public string Twice => Name + Name; }", "return Potion.Water.Twice + Potion.Water.Max;", "waterwater5")]
    [InlineData("readonly record struct Rune(int Power);", "return new Rune(3) == new Rune(3) && new Rune(3).ToString() == \"Rune { Power = 3 }\";", "True")]
    [InlineData("record struct Rune(int Power);", "var r = new Rune(1); var s = r with { Power = 2 }; return r.Power + \"/\" + s.Power;", "1/2")]
    [InlineData("record Node(int V, Node? Next);", "return new Node(1, new Node(2, null)).ToString();", "Node { V = 1, Next = Node { V = 2, Next =  } }")]
    [InlineData("record Base(int X);\nrecord Derived(int X, int Y) : Base(X);", "return new Derived(1, 2).ToString();", "Derived { X = 1, Y = 2 }")]
    public async Task Run_NormalRecords_Passed(string playerCode, string probe, string expected) =>
        Assert.IsType<Passed>(await Run(playerCode, probe, expected));

    // A getter that returns this makes the generated ToString recurse; the getter is guarded, so it trips the guard
    // instead of overflowing the stack.
    [Fact]
    public async Task Run_RecordPropertyReturningThis_ToStringIsRecursionNotACrash()
    {
        var result = Assert.IsType<RuntimeError>(await Run(
            "record R(int X) { public R Me => this; }",
            "return new R(1).ToString();"));

        Assert.Equal(Recursion, result.Explanation.En);
        Assert.IsType<Passed>(await Run("record R(int X);", "return new R(1).X;"));
    }

    [Theory]
    [InlineData("record R { public readonly R Next = new R(); }", "return new R();")]
    [InlineData("record R(int X) { public readonly R Next = new R(1); }", "return new R(0);")]
    public async Task Run_RecordWhoseInitializerCreatesItself_RecursionNotACrash(string playerCode, string probe)
    {
        var result = Assert.IsType<RuntimeError>(await Run(playerCode, probe));

        Assert.Equal(Recursion, result.Explanation.En);
        Assert.IsType<Passed>(await Run("record R(int X);", "return new R(1).X;"));
    }

    [Fact]
    public async Task Run_EventSubscriberThatRecurses_RecursionAndNextRunPasses()
    {
        var result = Assert.IsType<RuntimeError>(await Run(
            "class Bell { public event System.Action<int>? Rang; public void Ring(int n) { Rang?.Invoke(n); } }\nclass Echo { public static void Hook(Bell b) { b.Rang += n => b.Ring(n); } }",
            "var b = new Bell(); Echo.Hook(b); b.Ring(1); return 1;"));

        Assert.Equal(Recursion, result.Explanation.En);
        Assert.IsType<Passed>(await Run("class Bell { }", "return new Bell() is not null;", "True"));
    }

    [Fact]
    public async Task Run_EventSubscriberWithAnInfiniteLoop_TimedOut() =>
        Assert.IsType<TimedOut>(await Run(
            "class Bell { public event System.Action? Rang; public void Ring() { Rang?.Invoke(); } }",
            "var b = new Bell(); b.Rang += () => { while (true) { } }; b.Ring(); return 1;"));

    [Fact]
    public async Task Run_DelegateThatCallsItselfThroughAPlayerMethod_Recursion()
    {
        var result = Assert.IsType<RuntimeError>(await Run(
            "delegate int Brew(int p);\nclass C { public static Brew? Self; public static int Go(int p) => Self!(p); }",
            "C.Self = C.Go; return C.Go(1);"));

        Assert.Equal(Recursion, result.Explanation.En);
    }

    [Fact]
    public async Task Run_PlayerWrittenEventAccessors_Work() =>
        Assert.IsType<Passed>(await Run(
            """
            class Bell
            {
                private System.Action<int>? handlers;
                public event System.Action<int> Rang
                {
                    add { handlers += value; }
                    remove { handlers -= value; }
                }
                public void Ring(int n) { handlers?.Invoke(n); }
            }
            """,
            "var b = new Bell(); int t = 0; System.Action<int> h = n => t += n; b.Rang += h; b.Ring(2); b.Rang -= h; b.Ring(5); return t;",
            "2"));

    [Theory]
    [InlineData("class Bell { System.Action? h; public event System.Action Rang { add { Rang += value; } remove { h -= value; } } }", "var b = new Bell(); b.Rang += () => { }; return 1;")]
    [InlineData("class Bell { System.Action? h; public event System.Action Rang { add { h += value; } remove { Rang -= value; } } }", "var b = new Bell(); b.Rang -= () => { }; return 1;")]
    public async Task Run_PlayerEventAccessorThatRecurses_RecursionAndNextRunPasses(string playerCode, string probe)
    {
        var result = Assert.IsType<RuntimeError>(await Run(playerCode, probe));

        Assert.Equal(Recursion, result.Explanation.En);
        Assert.IsType<Passed>(await Run("class Bell { }", "return new Bell() is not null;", "True"));
    }

    [Theory]
    [InlineData("class Bell { System.Action? h; public event System.Action Rang { add { while (true) { } } remove { h -= value; } } }", "var b = new Bell(); b.Rang += () => { }; return 1;")]
    [InlineData("class Bell { System.Action? h; public event System.Action Rang { add { h += value; } remove { while (true) { } } } }", "var b = new Bell(); b.Rang -= () => { }; return 1;")]
    public async Task Run_PlayerEventAccessorWithAnInfiniteLoop_TimedOut(string playerCode, string probe) =>
        Assert.IsType<TimedOut>(await Run(playerCode, probe));

    [Fact]
    public async Task Run_WorldFourNullableContext_StringQuestionMarkWithoutErrors() =>
        Assert.IsType<Passed>(await Run(
            "class A { public static string Name(string? s) => s ?? \"none\"; public static int Len(int? n) => n ?? 0; }",
            "return A.Name(null) + A.Len(null);",
            "none0"));

    [Fact]
    public async Task Run_NullableWarningsAreNotShownToThePlayer() =>
        Assert.IsType<Passed>(await Run(
            "class A { public static int Len(string? s) => s!.Length; public static string Bad() { string s = null; return s ?? \"x\"; } }",
            "return A.Bad();",
            "x"));

    [Fact]
    public async Task Run_StringQuestionMarkInWorldThree_StillOnlyAWarningAsBefore() =>
        Assert.IsType<Passed>(await Run(
            "class A { public static string? Name(string? s) => s; }",
            "return A.Name(\"ok\");",
            "ok",
            world: 3));

    // ---- Fix round: a record (or struct) can hold itself without a `this` token, so its generated or reflection-based
    // Equals/GetHashCode/ToString must be guarded. These programs overflowed the stack before the guard was injected.
    private const string Mutable = "interface IMut { void Set(object o); }\nstruct Cell : IMut { public object? V; public void Set(object o) { V = o; } }\n";

    [Theory]
    [InlineData("record R { public readonly object O; public R() { O = Me(); } object Me() => this; }", "return new R().GetHashCode();")]
    [InlineData("record R { public readonly object O; public R() { O = Me(); } object Me() => this; }", "return new R().ToString();")]
    [InlineData("record R { public readonly object O; public R() { O = Me(); } object Me() => this; }", "return new R() == new R();")]
    [InlineData("record R { public readonly object O; public R Self => this; public R() { O = Self; } }", "return new R() == new R();")]
    [InlineData("record R { public object? O { get; init; } public R() { O = Me(); } object Me() => this; }", "return new R().GetHashCode();")]
    [InlineData("record R(object O);\nrecord D(object O, int X) : R(O);\n" + Mutable, "object b = new Cell(); var r = new D(b, 1); ((IMut)b).Set(r); return r.GetHashCode();")]
    [InlineData("record R(object O);\n" + Mutable, "object box = new Cell(); var r = new R(box); ((IMut)box).Set(r); return r.GetHashCode();")]
    [InlineData("record R(object O);\n" + Mutable, "object b1 = new Cell(); var r1 = new R(b1); ((IMut)b1).Set(r1); object b2 = new Cell(); var r2 = new R(b2); ((IMut)b2).Set(r2); return r1 == r2;")]
    [InlineData("record struct S(object? O) : IMut { public void Set(object o) { O = o; } }\ninterface IMut { void Set(object o); }", "object box = new S(null); ((IMut)box).Set(box); return box.GetHashCode();")]
    [InlineData("record struct S(object? O) : IMut { public void Set(object o) { O = o; } }\ninterface IMut { void Set(object o); }", "object box = new S(null); ((IMut)box).Set(box); return box.Equals(box);")]
    [InlineData("record struct S(object? O) : IMut { public void Set(object o) { O = o; } }\ninterface IMut { void Set(object o); }", "object box = new S(null); ((IMut)box).Set(box); return box.ToString();")]
    public async Task Run_RecordHoldingItself_RecursionNotACrash(string playerCode, string probe)
    {
        var result = Assert.IsType<RuntimeError>(await Run(playerCode, probe));

        Assert.Equal(Recursion, result.Explanation.En);
        Assert.IsType<Passed>(await Run("record R(int X);", "return new R(1).X;"));
    }

    // Worlds 1-3 have structs too: ValueType.Equals/GetHashCode recurse through reflection with no player frame.
    [Theory]
    [InlineData("static class K { public static bool H() { object a = new Cell(); ((IMut)a).Set(a); object b = new Cell(); ((IMut)b).Set(b); return a.Equals(b); } }", "return K.H();")]
    [InlineData("static class K { public static int H() { object box = new Cell(); ((IMut)box).Set(box); return box.GetHashCode(); } }", "return K.H();")]
    public async Task Run_StructHoldingItselfThroughABox_RecursionNotACrash(string playerCode, string probe)
    {
        var result = Assert.IsType<RuntimeError>(await Run(Mutable + playerCode, probe, world: 3));

        Assert.Equal(Recursion, result.Explanation.En);
        Assert.IsType<Passed>(await Run("class A { }", "return 1;", world: 3));
    }

    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    public async Task Run_LazyIsForbiddenInEveryWorld(int world) =>
        Assert.IsType<CodeRejected>(await Run(
            "static class K { public static object H() { System.Lazy<object> l = null!; l = new System.Lazy<object>(() => System.Tuple.Create<object>(l)); _ = l.Value; return l.ToString()!; } }",
            "return K.H();",
            world: world));

    [Fact]
    public async Task Run_StructsKeepTheirValueEquality() =>
        Assert.IsType<Passed>(await Run(
            "struct P { public int X; public string S; }\nstruct Q : System.IEquatable<Q> { public int X; public bool Equals(Q o) => X == o.X; }",
            "var a = new P { X = 1, S = \"a\" }; var b = new P { X = 1, S = \"a\" }; object oa = a; var s = new HashSet<P> { a }; return a.Equals(b) && oa.Equals(b) && s.Contains(b) && a.GetHashCode() == b.GetHashCode() && !a.Equals(new P()) && new Q { X = 2 }.Equals(new Q { X = 2 });",
            "True",
            world: 3));

    // Compile-only: anonymous delegate types (ref or default parameters) hide a type parameter just like anonymous objects.
    [Theory]
    [InlineData("class A { public static int F<T>(T v, int n) { var g = (ref T a) => a; return n == 0 ? 1 : F(g, n - 1); } }")]
    [InlineData("class A { public static int F<T>(T v, int n) { var g = (T a, int b = 1) => a; return n == 0 ? 1 : F(g, n - 1); } }")]
    public void Compile_AnonymousDelegateTypeThatHidesATypeParameter_RejectedAndNeverRuns(string playerCode)
    {
        var rejected = _compiler.Compile(new RunRequest(Template, playerCode, ValidationFor("return 1;", "1"), World: 4)).Rejected!;

        Assert.Contains("\"F\" calls itself with an ever larger type", rejected.Reason.En);
    }

    // Only generics the player declared can grow a type; library generics around a type parameter are harmless.
    [Theory]
    [InlineData("class Flask<T> : System.IEquatable<Flask<T>> { public bool Equals(Flask<T>? o) => true; }", "return new Flask<int>().Equals(new Flask<int>());", "True")]
    [InlineData("class Shelf<T> { readonly Dictionary<string, List<T>> d = new(); public int Count => d.Count; }", "return new Shelf<int>().Count;", "0")]
    [InlineData("class A { public static int F<T>(T v) { var q = Enumerable.Range(0, 2).Select(i => new List<T> { v }).ToList(); return q.Count; } }", "return A.F(1);", "2")]
    public async Task Run_LibraryGenericsAroundATypeParameter_Passed(string playerCode, string probe, string expected) =>
        Assert.IsType<Passed>(await Run(playerCode, probe, expected));

    [Theory]
    [InlineData("class P<T> { public T a = default!; }\nclass A { public static int F<T>(int n) { var l = new List<P<List<T>>>(); return n == 0 ? 1 : F<P<List<T>>>(n - 1); } }")]
    [InlineData("class P<T> { public T a = default!; }\nclass A { public static void F<T>() { var l = new List<P<List<T>>>(); } }")]
    public void Compile_PlayerGenericInsideALibraryGenericStillCaught(string playerCode) =>
        Assert.NotNull(_compiler.Compile(new RunRequest(Template, playerCode, ValidationFor("return 1;", "1"), World: 4)).Rejected);

    [Fact]
    public async Task Run_NullableOfATypeParameterStruct_Passed() =>
        Assert.IsType<Passed>(await Run(
            "class A { public static int F<T>(T v) where T : struct { T? x = v; return x.HasValue ? 1 : 0; } }",
            "return A.F(5);"));

    // ---- Fix round 2: hiding object's members (instead of overriding them) would skip the guarded override.
    [Theory]
    [InlineData("struct Cell { public new int GetHashCode() => 1; }", "GetHashCode")]
    [InlineData("struct Cell { public int GetHashCode() => 1; }", "GetHashCode")]
    [InlineData("struct Cell { public new bool Equals(object o) => true; }", "Equals")]
    [InlineData("struct Cell { public bool Equals(object? o) => true; }", "Equals")]
    [InlineData("struct Cell { public bool Equals(System.Object o) => true; }", "Equals")]
    [InlineData("class Cell { public new string ToString() => \"x\"; }", "ToString")]
    [InlineData("class Cell { public string ToString() => \"x\"; }", "ToString")]
    [InlineData("struct Cell { public int G\\u0065tHashCode() => 1; }", "GetHashCode")]
    [InlineData("class Cell { public string ToStr\\u0069ng() => \"x\"; }", "ToString")]
    public async Task Run_MemberThatHidesAnObjectMember_Rejected(string playerCode, string name)
    {
        foreach (var world in new[] { 3, 4 })
        {
            var rejected = Assert.IsType<CodeRejected>(await Run(playerCode, world: world));

            Assert.Equal($"\"{name}\" already exists on every object: write override to replace it.", rejected.Reason.En);
            Assert.Equal($"\"{name}\" já existe em todos os objetos: escreve override para o substituir.", rejected.Reason.Pt);
            Assert.Equal(1, rejected.Line);
        }
    }

    // The parameter type is resolved by meaning: an alias of object is still object (it used to slip through to an
    // unexplained duplicate-method error at a column inside the injected guard).
    [Fact]
    public async Task Run_EqualsHidingThroughAnAliasOfObject_RejectedOnThePlayersLine()
    {
        var rejected = Assert.IsType<CodeRejected>(await Run("using O = System.Object;\nstruct Cell { public bool Equals(O o) => true; }", world: 4));

        Assert.Equal("\"Equals\" already exists on every object: write override to replace it.", rejected.Reason.En);
        Assert.Equal(2, rejected.Line);
    }

    [Fact]
    public async Task Run_EqualsTakingAnotherTypeNamedObject_StillAllowed() =>
        Assert.IsType<Passed>(await Run("class Object { }\nclass A { public bool Equals(Object o) => true; }", world: 3));

    [Theory]
    [InlineData("class A { public override bool Equals(object? o) => true; public override int GetHashCode() => 1; public override string ToString() => \"a\"; public bool Equals(A other) => true; public static bool Equals(A a, A b) => true; public int GetHashCode(int seed) => seed; public string ToString(string f) => f; }")]
    [InlineData("interface I { string ToString(); }\nclass A : I { }")]
    public async Task Run_OverridesAndOtherOverloads_StillAllowed(string playerCode) =>
        Assert.IsType<Passed>(await Run(playerCode, world: 3));

    [Theory]
    [InlineData("struct Cell : IMut { public object? V; public void Set(object o) { V = o; } public override int GetHashCode() => V?.GetHashCode() ?? 0; }", "object b = new Cell(); ((IMut)b).Set(b); return b.GetHashCode();")]
    [InlineData("struct Cell : IMut { public object? V; public void Set(object o) { V = o; } public override bool Equals(object? o) => o is Cell c && Equals(V, c.V); }", "object a = new Cell(); ((IMut)a).Set(a); object b = new Cell(); ((IMut)b).Set(b); return a.Equals(b);")]
    public async Task Run_StructThatOverridesEqualityInACycle_StillRecursionNotACrash(string cell, string probe)
    {
        var result = Assert.IsType<RuntimeError>(await Run("interface IMut { void Set(object o); }\n" + cell, probe, world: 3));

        Assert.Equal(Recursion, result.Explanation.En);
    }
}
