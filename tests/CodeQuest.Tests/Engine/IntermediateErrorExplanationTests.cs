using CodeQuest.Core.Running;
using CodeQuest.Engine;

namespace CodeQuest.Tests.Engine;

// World 4: friendly explanations for the mistakes of generics, delegates, events, records and nullable values.
// "Hidden" cases are raised by the Validation (no line); the others sit in the player's own code (with a line).
// Every rule has negative tests: it must not fire for look-alike errors or in the earlier worlds.
public class IntermediateErrorExplanationTests
{
    private const string Template = "// {{PLAYER_CODE}}";

    private readonly PlayerCompiler _compiler = new();

    private static string Validation(string probe) => $$"""
        public static class Validation
        {
            public static global::System.Collections.Generic.IEnumerable<(string Case, string Expected, string Actual)> Run()
            {
                yield return ("case", "1", global::System.Convert.ToString(Probe(), global::System.Globalization.CultureInfo.InvariantCulture)!);
            }

            private static object Probe()
            {
                {{probe}}
            }
        }
        """;

    private IReadOnlyList<CompilationError> Errors(string playerCode, string probe = "return 1;", int world = 4) =>
        _compiler.Compile(new RunRequest(Template, playerCode, Validation(probe), world)).Errors;

    private CompilationError Explained(string playerCode, bool insidePlayerCode = true, string probe = "return 1;", int world = 4) =>
        Assert.Single(Errors(playerCode, probe, world), error => (error.Line is not null) == insidePlayerCode);

    private static void AssertExplained(CompilationError error, string en, string pt)
    {
        Assert.Equal(en, error.Explanation!.En);
        Assert.Equal(pt, error.Explanation.Pt);
    }

    // CS0411

    private const string Larger = "static class S { public static T Larger<T>(T a, T b) => a; static void M() { var x = Larger(1, \"a\"); } }";

    [Fact]
    public void CannotInferTypeArguments_InPlayerCode_Explained()
    {
        var error = Explained(Larger);

        AssertExplained(
            error,
            "I can't guess the T of \"Larger\": write it out, Larger<int>(...)",
            "Não consigo adivinhar o T de \"Larger\": escreve-o, Larger<int>(...)");
        Assert.Equal(1, error.Line);
    }

    [Fact]
    public void CannotInferTypeArguments_RaisedByValidation_Explained() =>
        AssertExplained(
            Explained("static class S { public static T Make<T>() => default!; }", insidePlayerCode: false, probe: "return S.Make();"),
            "The T of \"Make\" doesn't appear in its parameters, so it can't be guessed.",
            "O T de \"Make\" não aparece nos parâmetros, por isso não se consegue adivinhar.");

    // With the T in the parameters the fix is in the Validation's call, which the player cannot see: no advice.
    [Fact]
    public void CannotInferTypeArguments_RaisedByValidationWithTInParameters_NotExplained()
    {
        var error = Explained("static class S { public static T Larger<T>(T a, T b) => a; }", insidePlayerCode: false, probe: "return S.Larger(1, \"a\");");

        Assert.DoesNotContain("write it out", error.Explanation!.En);
        Assert.DoesNotContain("doesn't appear", error.Explanation.En);
    }

    [Fact]
    public void CannotInferTypeArguments_WithTwoTypeParameters_ListsBoth() =>
        AssertExplained(
            Explained("static class S { public static string Show<A, B>() => \"\"; static void M() { Show(); } }"),
            "I can't guess the types A, B of \"Show\": write them out, Show<type, type>(...)",
            "Não consigo adivinhar os tipos A, B de \"Show\": escreve-os, Show<tipo, tipo>(...)");

    // A library method that cannot infer its types is not the player's generic: no explanation.
    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(4)]
    public void CannotInferTypeArguments_OfALibraryMethod_NotExplained(int world)
    {
        var error = Explained("class U { static void M() { var e = Enumerable.Empty(); } }", world: world);

        Assert.Contains("cannot be inferred", error.Message);
        Assert.Null(error.Explanation);
    }

    // CS0311, CS0314, CS0315

    private const string Rock = "class Rock { }\n";

    [Fact]
    public void ConstraintNotMet_ByAMethodCall_Explained() =>
        AssertExplained(
            Explained(Rock + "static class S { public static T Larger<T>(T a, T b) where T : IComparable<T> => a; static void M() { var x = Larger(new Rock(), new Rock()); } }"),
            "\"Larger\" needs a T that is IComparable<T>; \"Rock\" is not.",
            "\"Larger\" pede um T que seja IComparable<T>; \"Rock\" não é.");

    [Fact]
    public void ConstraintNotMet_ByAGenericClass_Explained() =>
        AssertExplained(
            Explained(Rock + "class Shelf<T> where T : IComparable<T> { }\nclass U { Shelf<Rock> s = null!; }"),
            "\"Shelf\" needs a T that is IComparable<T>; \"Rock\" is not.",
            "\"Shelf\" pede um T que seja IComparable<T>; \"Rock\" não é.");

    [Fact]
    public void ConstraintNotMet_ByABoxedValueType_Explained() =>
        AssertExplained(
            Explained("class Beast { }\nclass Shelf<T> where T : Beast { }\nclass U { Shelf<int> s = null!; }"),
            "\"Shelf\" needs a T that is Beast; \"int\" is not.",
            "\"Shelf\" pede um T que seja Beast; \"int\" não é.");

    [Fact]
    public void ConstraintNotMet_ByAnotherTypeParameter_Explained() =>
        AssertExplained(
            Explained("class Shelf<T> where T : IComparable<T> { }\nclass U<V> { Shelf<V> s = null!; }"),
            "\"Shelf\" needs a T that is IComparable<T>; \"V\" is not.",
            "\"Shelf\" pede um T que seja IComparable<T>; \"V\" não é.");

    [Fact]
    public void ConstraintNotMet_RaisedByValidation_Explained() =>
        AssertExplained(
            Explained(
                Rock + "static class S { public static T Larger<T>(T a, T b) where T : IComparable<T> => a; }",
                insidePlayerCode: false,
                probe: "return S.Larger(new Rock(), new Rock());"),
            "\"Larger\" needs a T that is IComparable<T>; \"Rock\" is not.",
            "\"Larger\" pede um T que seja IComparable<T>; \"Rock\" não é.");

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(4)]
    public void ConstraintNotMet_OfALibraryMethod_NotExplained(int world)
    {
        var error = Explained("class U { static void M() { var values = Enum.GetValues<int>(); } }", world: world);

        Assert.Contains("cannot be used as type parameter", error.Message);
        Assert.Null(error.Explanation);
    }

    // CS1593

    private const string Brew = "delegate int Brew(int p);\n";

    [Fact]
    public void LambdaWithWrongParameterCount_ForAPlayerDelegate_Explained()
    {
        var error = Explained(Brew + "class U { static int Run(Brew b) => b(1); static int M() => Run((x, y) => x); }");

        AssertExplained(
            error,
            "\"Brew\" takes 1 parameter, but the lambda has 2.",
            "\"Brew\" recebe 1 parâmetro, mas a lambda tem 2.");
        Assert.Equal(2, error.Line);
    }

    [Fact]
    public void LambdaWithWrongParameterCount_WithASingleParameterAndNoneExpected_Explained() =>
        AssertExplained(
            Explained("class U { System.Action a = x => { }; }"),
            "\"Action\" takes 0 parameters, but the lambda has 1.",
            "\"Action\" recebe 0 parâmetros, mas a lambda tem 1.");

    [Fact]
    public void LambdaWithWrongParameterCount_ForFunc_Explained() =>
        AssertExplained(
            Explained("class U { System.Func<int, int> f = (a, b, c) => a; }"),
            "\"Func<int, int>\" takes 1 parameter, but the lambda has 3.",
            "\"Func<int, int>\" recebe 1 parâmetro, mas a lambda tem 3.");

    [Fact]
    public void LambdaWithWrongParameterCount_InALinqCallOfWorldThree_Explained() =>
        AssertExplained(
            Explained("class U { static int M() { var xs = new List<int>(); return xs.Where((a, b, c) => true).Count(); } }", world: 3),
            "\"Func<int, bool>\" takes 1 parameter, but the lambda has 3.",
            "\"Func<int, bool>\" recebe 1 parâmetro, mas a lambda tem 3.");

    [Fact]
    public void LambdaWithWrongParameterCount_RaisedByValidation_Explained() =>
        AssertExplained(
            Explained(Brew + "static class S { public static int Run(Brew b) => b(1); }", insidePlayerCode: false, probe: "return S.Run((x, y) => x);"),
            "\"Brew\" takes 1 parameter, but the lambda has 2.",
            "\"Brew\" recebe 1 parâmetro, mas a lambda tem 2.");

    // Calling a delegate with the wrong number of arguments, or writing an anonymous method, is not a lambda mistake.
    [Theory]
    [InlineData(3, "class U { static int Run(System.Func<int, int> f) => f(1, 2); }")]
    [InlineData(4, "class U { System.Action a = delegate(int x) { }; }")]
    public void WrongDelegateParameterCount_NotALambda_NotExplained(int world, string playerCode)
    {
        var error = Explained(playerCode, world: world);

        Assert.Contains("does not take", error.Message);
        Assert.Null(error.Explanation);
    }

    // A delegate or event called with the wrong number of arguments (CS1593 and CS1501)

    [Theory]
    [InlineData("Rang(times);")]
    [InlineData("Rang.Invoke(times);")]
    [InlineData("Rang?.Invoke(times);")]
    public void ActionEventCalledWithAValue_Explained(string call)
    {
        var error = Explained("class Bell { public event Action? Rang; public void Ring(int times) { " + call + " } }");

        AssertExplained(
            error,
            "\"Rang\" is an Action: it takes no values. To send an int, use Action<int>.",
            "\"Rang\" é um Action: não leva valores. Para enviar um int, usa Action<int>.");
        Assert.Equal(1, error.Line);
    }

    [Fact]
    public void ActionCalledWithTwoValues_SuggestsBothTypes() =>
        AssertExplained(
            Explained("class U { static void M(Action a) { a(1, \"x\"); } }"),
            "\"a\" is an Action: it takes no values. To send 2 values, use Action<int, string>.",
            "\"a\" é um Action: não leva valores. Para enviar 2 valores, usa Action<int, string>.");

    [Fact]
    public void ActionOfIntCalledWithTwoValues_SaysHowManyItTakes() =>
        AssertExplained(
            Explained("class U { static void M(Action<int> a) { a(1, 2); } }"),
            "\"a\" is an Action<int>: it takes 1 value. To send 2 values, use Action<int, int>.",
            "\"a\" é um Action<int>: leva 1 valor. Para enviar 2 valores, usa Action<int, int>.");

    [Fact]
    public void PlayerDelegateCalledWithTooManyValues_NamesTheDelegateWithoutSuggestingAction() =>
        AssertExplained(
            Explained("delegate int Brew(int p);\nclass U { static int Run(Brew b) => b(1, 2); }"),
            "\"b\" is a Brew: it takes 1 value.",
            "\"b\" é um Brew: leva 1 valor.");

    [Fact]
    public void FuncCalledWithTooManyValues_Explained() =>
        AssertExplained(
            Explained("class U { static int Run(Func<int, int> f) => f.Invoke(1, 2); }"),
            "\"f\" is a Func<int, int>: it takes 1 value.",
            "\"f\" é um Func<int, int>: leva 1 valor.");

    [Fact]
    public void FuncCalledWithNoValues_NamesTheVariableNotTheType()
    {
        var error = Explained("class U { static int Run(Func<int, int> f) => f(); }");

        Assert.Contains("\"f\"", error.Explanation!.En);
        Assert.DoesNotContain("\"Func\"", error.Explanation.En);
    }

    [Fact]
    public void DelegateFieldOfAnotherObjectCalledWithTooManyValues_Explained() =>
        AssertExplained(
            Explained("class Box { public Action? Done; }\nclass U { static void M(Box box) { box.Done?.Invoke(1); } }"),
            "\"Done\" is an Action: it takes no values. To send an int, use Action<int>.",
            "\"Done\" é um Action: não leva valores. Para enviar um int, usa Action<int>.");

    [Theory]
    [InlineData("class U { static void M(System.Action a) { a(1); } }")]
    [InlineData("class U { static void M(System.Action a) { a.Invoke(1); } }")]
    [InlineData("class U { static int M(System.Func<int, int> f) { return f(1, 2); } }")]
    public void DelegateCalledWithTooManyValues_InEarlierWorlds_IsNotGivenTheDelegateExplanation(string playerCode)
    {
        var error = Explained(playerCode, world: 3);

        Assert.DoesNotContain("takes", error.Explanation?.En ?? "");
    }

    [Fact]
    public void MethodCalledWithTooManyValues_StillExplainedAsAMethod()
    {
        var error = Explained("class U { static void Hit() { }\nstatic void M() { Hit(3); } }");

        Assert.Equal("The method \"Hit\" doesn't take 1 argument.", error.Explanation!.En);
    }

    // CS0070

    [Theory]
    [InlineData("b.Rang = null;")]
    [InlineData("b.Rang();")]
    [InlineData("b.Rang = () => { };")]
    public void EventUsedFromOutsideItsClass_Explained(string statement)
    {
        var error = Explained("class Bell { public event System.Action? Rang; }\nclass U { static void M() { var b = new Bell(); " + statement + " } }");

        AssertExplained(
            error,
            "Outside the class \"Bell\" you can only use += or -= on the event \"Rang\".",
            "Fora da classe \"Bell\" só podes fazer += ou -= no evento \"Rang\".");
        Assert.Equal(2, error.Line);
    }

    [Fact]
    public void EventInvokedByADerivedClass_Explained() =>
        AssertExplained(
            Explained("class Bell { public event System.Action? Rang; }\nclass Gong : Bell { void M() { Rang(); } }"),
            "Outside the class \"Bell\" you can only use += or -= on the event \"Rang\".",
            "Fora da classe \"Bell\" só podes fazer += ou -= no evento \"Rang\".");

    [Fact]
    public void EventSubscribedFromOutsideAndRaisedInside_CompilesWithoutErrors() =>
        Assert.Empty(Errors(
            "class Bell { public event System.Action? Rang; public void Ring() { Rang = null; Rang?.Invoke(); } }\nclass U { static void M() { var b = new Bell(); b.Rang += () => { }; b.Rang -= () => { }; } }"));

    // A plain field that is not an event stays assignable, and a read-only property keeps its own explanation.
    [Fact]
    public void AssigningAReadOnlyProperty_KeepsItsOwnExplanation() =>
        Assert.Equal(
            "\"Name\" can't be changed here: it has no set (or its set is private).",
            Explained("class P { public string Name { get; } = \"\"; }\nclass U { static void M() { var p = new P(); p.Name = \"b\"; } }").Explanation!.En);

    // CS0266 and CS0029 from int? to int

    [Theory]
    [InlineData("static int M(int? power) { int x = power; return x; }")]
    [InlineData("static int M(int? power) { return power; }")]
    public void NullableValueUsedAsItsValueType_Explained(string method)
    {
        var error = Explained("class U { " + method + " }", world: 4);

        AssertExplained(
            error,
            "\"power\" can be null (int?): use power ?? 0 or power.Value.",
            "\"power\" pode ser null (int?): usa power ?? 0 ou power.Value.");
        Assert.Equal(1, error.Line);
    }

    [Fact]
    public void NullableValueUsedAsItsValueType_InWorldThree_Explained() =>
        AssertExplained(
            Explained("class U { static int M(int? power) { int x = power; return x; } }", world: 3),
            "\"power\" can be null (int?): use power ?? 0 or power.Value.",
            "\"power\" pode ser null (int?): usa power ?? 0 ou power.Value.");

    [Fact]
    public void NullableMemberUsedAsItsValueType_ExplainedWithTheMemberPath() =>
        AssertExplained(
            Explained("class P { public int? Power; }\nclass U { static int M(P p) { return p.Power; } }"),
            "\"p.Power\" can be null (int?): use p.Power ?? 0 or p.Power.Value.",
            "\"p.Power\" pode ser null (int?): usa p.Power ?? 0 ou p.Power.Value.");

    [Fact]
    public void NullableStructUsedAsItsStruct_SuggestsDefault() =>
        AssertExplained(
            Explained("struct Rune { }\nclass U { static Rune M(Rune? r) { return r; } }"),
            "\"r\" can be null (Rune?): use r ?? default or r.Value.",
            "\"r\" pode ser null (Rune?): usa r ?? default ou r.Value.");

    // Only Nullable<T> to T: other conversions keep the generic type message.
    [Theory]
    [InlineData("static void M(double power) { int x = power; }", "double", "int")]
    [InlineData("static void M() { int x = 5.5; }", "double", "int")]
    public void OtherTypeMismatches_KeepTheTypeMessage(string method, string from, string to)
    {
        var error = Explained("class U { " + method + " }");

        Assert.Equal($"is of type {from}, but {to} is needed here.", error.Explanation!.En[(error.Explanation.En.IndexOf("is of type", StringComparison.Ordinal))..]);
    }

    [Fact]
    public void NullableValueInAnExpression_KeepsTheTypeMessage()
    {
        var error = Explained("class U { static int M(int? power) { int x = power + 1; return x; } }");

        Assert.DoesNotContain("can be null", error.Explanation!.En);
    }

    // CS8852

    [Theory]
    [InlineData("record P(string Name);", "new P(\"a\")")]
    [InlineData("readonly record struct P(string Name);", "new P(\"a\")")]
    [InlineData("struct P { public string Name { get; init; } }", "new P()")]
    public void InitPropertyChangedAfterCreation_OfARecordOrStruct_SuggestsWith(string declaration, string creation)
    {
        var error = Explained(declaration + "\nclass U { static void M() { var p = " + creation + "; p.Name = \"b\"; } }");

        AssertExplained(
            error,
            "\"Name\" can only be set when the object is created (init): use with to make a changed copy.",
            "\"Name\" só se define ao criar o objeto (init): usa with para fazer uma cópia mudada.");
        Assert.Equal(2, error.Line);
    }

    // `with` only exists for records and structs, so a plain class gets the advice that works for it.
    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    public void InitPropertyChangedAfterCreation_OfAClass_SuggestsTheInitializer(int world) =>
        AssertExplained(
            Explained("class P { public string Name { get; init; } = \"\"; }\nclass U { static void M() { var p = new P(); p.Name = \"b\"; } }", world: world),
            "\"Name\" can only be set when the object is created (init): set it in the new (new P { Name = ... }) or change init to set.",
            "\"Name\" só se define ao criar o objeto (init): escreve-o no new (new P { Name = ... }) ou troca o init por set.");

    [Fact]
    public void InitPropertyChangedInsideItsClass_Explained() =>
        AssertExplained(
            Explained("class P { public string Name { get; init; } = \"\"; void M() { Name = \"b\"; } }"),
            "\"Name\" can only be set when the object is created (init): set it in the new (new P { Name = ... }) or change init to set.",
            "\"Name\" só se define ao criar o objeto (init): escreve-o no new (new P { Name = ... }) ou troca o init por set.");

    [Fact]
    public void InitPropertyChangedByValidation_Explained() =>
        AssertExplained(
            Explained("record P(string Name);", insidePlayerCode: false, probe: "var p = new P(\"a\"); p.Name = \"b\"; return 1;"),
            "\"Name\" can only be set when the object is created (init): use with to make a changed copy.",
            "\"Name\" só se define ao criar o objeto (init): usa with para fazer uma cópia mudada.");

    [Fact]
    public void InitPropertyInAnObjectInitializer_CompilesWithoutErrors() =>
        Assert.Empty(Errors("record P(string Name);\nclass U { static P M() { var p = new P(\"a\") with { Name = \"b\" }; return new P(\"c\") { Name = \"d\" }; } }"));

    // CS8509 is a warning (the switch is not exhaustive): it is not an error, so nothing is explained or blocked.
    [Fact]
    public void NonExhaustiveSwitchExpression_IsOnlyAWarning() =>
        Assert.Empty(Errors("enum Color { Red, Blue }\nclass U { static int M(Color c) => c switch { Color.Red => 1 }; }"));

    // Fix round: lambdas subscribed to an event, and what the Validation's code must not advise

    [Theory]
    [InlineData("b.Rang += n => got = n;")]
    [InlineData("b.Rang -= n => got = n;")]
    [InlineData("b.Rang += (n, m) => got = n;")]
    public void LambdaSubscribedToAnEventWithoutParameters_InPlayerCode_Explained(string statement)
    {
        var error = Explained("class Bell { public event Action? Rang; }\nclass U { static void M() { var b = new Bell(); int got = 0; " + statement + " } }");

        Assert.StartsWith("\"Action\" takes 0 parameters, but the lambda has ", error.Explanation!.En);
        Assert.StartsWith("\"Action\" recebe 0 parâmetros, mas a lambda tem ", error.Explanation.Pt);
        Assert.Equal(2, error.Line);
    }

    [Fact]
    public void LambdaSubscribedToAnEvent_RaisedByValidation_Explained() =>
        AssertExplained(
            Explained("class Bell { public event Action? Rang; }", insidePlayerCode: false, probe: "var b = new Bell(); int got = 0; b.Rang += n => got = n; return got;"),
            "\"Action\" takes 0 parameters, but the lambda has 1.",
            "\"Action\" recebe 0 parâmetros, mas a lambda tem 1.");

    [Fact]
    public void LambdaSubscribedToAnEvent_ThatTakesAnInt_CompilesWithoutErrors() =>
        Assert.Empty(Errors("class Bell { public event Action<int>? Rang; }", "var b = new Bell(); int got = 0; b.Rang += n => got = n; return 1;"));

    [Fact]
    public void LambdaSubscribedToAnEvent_ToAFuncOfWorldThree_Explained()
    {
        // A library delegate on a plain field: += is also how a lambda is added to a delegate in Worlds 1 to 3.
        var error = Explained("class U { static Func<int, int>? f; static void M() { f += (a, b) => a; } }", world: 3);

        Assert.Equal("\"Func<int, int>\" takes 1 parameter, but the lambda has 2.", error.Explanation!.En);
    }

    [Fact]
    public void NullableValue_RaisedByValidation_NotAdvised()
    {
        var error = Explained("class U { }", insidePlayerCode: false, probe: "int? p = null; int x = p; return x;");

        Assert.DoesNotContain("can be null", error.Explanation!.En);
    }

    [Fact]
    public void NullableBool_SuggestsFalse() =>
        AssertExplained(
            Explained("class U { static bool M(bool? b) { bool x = b; return x; } }"),
            "\"b\" can be null (bool?): use b ?? false or b.Value.",
            "\"b\" pode ser null (bool?): usa b ?? false ou b.Value.");

    [Theory]
    [InlineData("power == null ? 0 : power")]
    [InlineData("power.HasValue ? power : 0")]
    public void NullableInAConditional_ExplainedThroughItsIdentifierBranch(string conditional) =>
        AssertExplained(
            Explained("class U { static int M(int? power) { int x = " + conditional + "; return x; } }"),
            "\"power\" can be null (int?): use power ?? 0 or power.Value.",
            "\"power\" pode ser null (int?): usa power ?? 0 ou power.Value.");

    [Fact]
    public void NullableInAConditional_WithTwoIdentifierBranches_KeepsTheTypeMessage() =>
        Assert.DoesNotContain(
            "can be null",
            Explained("class U { static int M(int? a, int? b) { int x = a == null ? b : a; return x; } }").Explanation!.En);

    [Fact]
    public void NullableValuePassedAsAnArgument_Explained()
    {
        var error = Explained("class U { static void F(int x) { } static void M(int? power) { F(power); } }");

        AssertExplained(
            error,
            "\"power\" can be null (int?): use power ?? 0 or power.Value.",
            "\"power\" pode ser null (int?): usa power ?? 0 ou power.Value.");
    }

    [Fact]
    public void NullableValuePassedAsANonNumericType_KeepsTheTypeMessage() =>
        Assert.Contains(
            "is of type int?, but string is needed",
            Explained("class U { static void F(string x) { } static void M(int? power) { F(power); } }").Explanation!.En);

    // CS0070 and CS8852 look-alikes in the earlier worlds keep their own messages (events are rejected there).
    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public void ReadOnlyPropertyAssigned_InEarlierWorlds_IsNotTakenForAnEventOrInit(int world)
    {
        var error = Explained("class P { public string Name { get; } = \"\"; }\nclass U { static void M() { var p = new P(); p.Name = \"b\"; } }", world: world);

        Assert.Equal("\"Name\" can't be changed here: it has no set (or its set is private).", error.Explanation!.En);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public void EventDeclaration_InEarlierWorlds_IsRejectedBeforeAnyEventExplanation(int world)
    {
        var outcome = _compiler.Compile(new RunRequest(Template, "class Bell { public event Action? Rang; }\nclass U { static void M() { new Bell().Rang = null; } }", Validation("return 1;"), world));

        Assert.NotNull(outcome.Rejected);
        Assert.Empty(outcome.Errors);
    }

    [Fact]
    public void InitPropertyOfAClass_ChangedByValidation_Explained() =>
        AssertExplained(
            Explained("class P { public string Name { get; init; } = \"\"; }", insidePlayerCode: false, probe: "var p = new P(); p.Name = \"b\"; return 1;"),
            "\"Name\" can only be set when the object is created (init): set it in the new (new P { Name = ... }) or change init to set.",
            "\"Name\" só se define ao criar o objeto (init): escreve-o no new (new P { Name = ... }) ou troca o init por set.");

    // CS8510 and CS8120

    private const string UnreachablePatternEn = "This pattern is never reached: an arm above it already matches everything it would match. Put the more specific pattern first and the more general one after it, or remove it if the arms above already cover everything.";

    private const string UnreachablePatternPt = "Este padrão nunca é alcançado: um braço mais acima já serve tudo o que ele serviria. Põe o padrão mais específico primeiro e o mais geral depois, ou apaga-o, se os de cima já cobrem tudo.";

    private const string UnreachableCaseEn = "This pattern is never reached: a case above it already matches everything it would match. Put the more specific pattern first and the more general one after it, or remove it if the cases above already cover everything.";

    private const string UnreachableCasePt = "Este padrão nunca é alcançado: um caso mais acima já serve tudo o que ele serviria. Põe o padrão mais específico primeiro e o mais geral depois, ou apaga-o, se os de cima já cobrem tudo.";

    [Fact]
    public void SwitchExpressionArmAfterAMoreGeneralOne_Explained()
    {
        var error = Explained("class U { static string M(object o) => o switch { object x => \"a\", int n => \"b\" }; }");

        Assert.Contains("unreachable", error.Message);
        AssertExplained(error, UnreachablePatternEn, UnreachablePatternPt);
    }

    [Fact]
    public void SwitchStatementCaseAfterAMoreGeneralOne_Explained()
    {
        var error = Explained("class U { static string M(object o) { switch (o) { case object x: return \"a\"; case int n: return \"b\"; } return \"c\"; } }");

        Assert.Contains("unreachable", error.Message);
        AssertExplained(error, UnreachableCaseEn, UnreachableCasePt);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public void UnreachablePattern_InEarlierWorlds_IsLeftUnexplained(int world) =>
        Assert.Null(Explained("class U { static string M(object o) => o switch { object x => \"a\", int n => \"b\" }; }", world: world).Explanation);

    // CS8858 and CS8780

    [Theory]
    [InlineData("class P { }", "P")]
    [InlineData("class Potion { public int Power { get; } }", "Potion")]
    public void WithOnAClass_NamesTheTypeAndSuggestsARecord(string declaration, string type) =>
        AssertExplained(
            Explained(declaration + "\nclass U { static void M() { var p = new " + type + "(); var q = p with { }; } }"),
            $"with only works on a record (or a struct): write record {type}(...).",
            $"O with só funciona num record (ou numa struct): escreve record {type}(...).");

    [Fact]
    public void WithOnAClass_InTheEarlierWorlds_IsLeftUnexplained() =>
        Assert.Null(Explained("class P { }\nclass U { static void M() { var p = new P(); var q = p with { }; } }", world: 3).Explanation);

    [Theory]
    [InlineData("int n or string => \"a\"")]
    [InlineData("not int n => \"a\"")]
    public void VariableInsideAnOrOrNotPattern_Explained(string arm) =>
        AssertExplained(
            Explained("class U { static string M(object o) => o switch { " + arm + ", _ => \"b\" }; }"),
            "You can't create a variable inside a pattern with or/not: remove the name or split the cases.",
            "Não podes criar uma variável dentro de um padrão com or/not: tira o nome ou separa os casos.");

    [Fact]
    public void VariableInsideAnOrPattern_InTheEarlierWorlds_IsLeftUnexplained() =>
        Assert.Null(Explained("class U { static string M(object o) => o switch { int n or string => \"a\", _ => \"b\" }; }", world: 3).Explanation);

    // Level 18: generics

    private const string Compare = "static class S { public static T Larger<T>(T a, T b) { return a.CompareTo(b) > 0 ? a : b; } }";

    [Fact]
    public void CompareToOnAnUnconstrainedTypeParameter_Explained() =>
        AssertExplained(
            Explained(Compare),
            "\"T\" can't compare itself yet: add where T : IComparable<T> to the declaration.",
            "\"T\" ainda não sabe comparar: acrescenta where T : IComparable<T> à declaração.");

    [Fact]
    public void CompareToOnAConstrainedTypeParameter_CompilesWithoutErrors() =>
        Assert.Empty(Errors("static class S { public static T Larger<T>(T a, T b) where T : IComparable<T> { return a.CompareTo(b) > 0 ? a : b; } }"));

    [Theory]
    [InlineData(3, "static class S { static int K(int[] a) => a.CompareTo(); }")]
    [InlineData(4, "static class S { static int K<T>(T[] a) => a.CompareTo(); }")]
    public void MissingArgumentOfALibraryExtensionMethod_NotExplained(int world, string playerCode)
    {
        var error = Explained(playerCode, world: world);

        Assert.Contains("There is no argument given", error.Message);
        Assert.Null(error.Explanation);
    }

    [Fact]
    public void MissingArgumentOfThePlayersOwnExtensionMethod_StillExplained() =>
        Assert.Equal(
            "Missing arguments in the call to method \"Twice\": no value for \"by\".",
            Explained("static class Ext { public static int Twice(this int x, int by) => x; static int M() => 5.Twice(); }", world: 3).Explanation!.En);

    [Fact]
    public void RelationalOperatorOnATypeParameter_Explained() =>
        AssertExplained(
            Explained("static class S { public static T Larger<T>(T a, T b) { return a > b ? a : b; } }"),
            "The operators <, > don't work on just any T: use a.CompareTo(b) with where T : IComparable<T>.",
            "Os operadores <, > não funcionam com um T qualquer: usa a.CompareTo(b) com where T : IComparable<T>.");

    [Theory]
    [InlineData(1, "class U { static bool M() { return true > false; } }")]
    [InlineData(3, "class U { static bool M(string a, int b) { return a > b; } }")]
    public void OperatorOnOtherTypes_NotExplainedAsATypeParameter(int world, string playerCode)
    {
        var error = Explained(playerCode, world: world);

        Assert.Contains("cannot be applied to operands", error.Message);
        Assert.Null(error.Explanation);
    }

    [Fact]
    public void NullReturnedForATypeParameter_Explained() =>
        AssertExplained(
            Explained("static class S { public static T Pick<T>(T a) { return null; } }"),
            "A T may not accept null: use default.",
            "Um T pode não aceitar null: usa default.");

    [Fact]
    public void NullReturnedForAClassConstrainedTypeParameter_CompilesWithoutErrors() =>
        Assert.Empty(Errors("static class S { public static T? Pick<T>(T a) where T : class { return null; } }"));

    // Final wave: `with` advice only where `record X(...)` is a real fix

    [Theory]
    [InlineData("class U { static void M() { var s = \"a\"; var q = s with { }; } }")]
    [InlineData("class U { static void M<T>(T s) { var q = s with { }; } }")]
    [InlineData("class U { static void M(List<int> s) { var q = s with { }; } }")]
    [InlineData("interface I { }\nclass U { static void M(I s) { var q = s with { }; } }")]
    [InlineData("class Box<T> { }\nclass U { static void M(Box<int> s) { var q = s with { }; } }")]
    public void WithOnSomethingThatCannotBecomeARecord_DoesNotSuggestOne(string playerCode) =>
        AssertExplained(
            Explained(playerCode),
            "with only works on a record or a struct.",
            "O with só funciona num record ou numa struct.");

    // A method group wanted, a call given

    [Theory]
    [InlineData("static int Double(int x) => x * 2; static int ApplyTwice(Func<int, int> f, int x) => f(f(x)); static int M() => ApplyTwice(Double(3), 3);", "Double")]
    [InlineData("delegate int Op(int x);\nclass V { public static int Double(int x) => x * 2; }\nclass W { static int Apply(Op f, int x) => f(x); static int M() => Apply(V.Double(3), 3); }", "Double")]
    public void CallGivenWhereADelegateIsWanted_SuggestsTheMethodWithoutParentheses(string members, string method) =>
        AssertExplained(
            Explained(members.StartsWith("delegate", StringComparison.Ordinal) ? members : "class U { " + members + " }"),
            $"Pass the method without parentheses: {method}.",
            $"Passa o método sem parênteses: {method}.");

    [Fact]
    public void WrongValueWhereADelegateIsWanted_KeepsTheTypeMessage() =>
        Assert.DoesNotContain(
            "without parentheses",
            Explained("class U { static int ApplyTwice(Func<int, int> f, int x) => f(f(x)); static int Three() => 3; static int M() => ApplyTwice(5, 3); }").Explanation!.En);

    [Fact]
    public void CallGivenWhereADelegateIsWanted_InTheEarlierWorlds_IsLeftAlone() =>
        Assert.DoesNotContain(
            "without parentheses",
            Explained("class U { static int Double(int x) => x * 2; static int ApplyTwice(Func<int, int> f, int x) => f(f(x)); static int M() => ApplyTwice(Double(3), 3); }", world: 3).Explanation!.En);

    // int? to any numeric type: `?? 0`

    [Theory]
    [InlineData("static int M(int? power) => Math.Abs(power);")]
    [InlineData("static long M(int? power) { long x = power; return x; }")]
    [InlineData("int? p; int M() { return this.p; }")]
    public void NullableIntWhereANumberIsNeeded_SuggestsTheFallback(string members)
    {
        var explanation = Explained("class U { " + members + " }").Explanation!;

        Assert.Contains("can be null (int?): use ", explanation.En);
        Assert.Contains(" ?? 0 or ", explanation.En);
    }

    [Fact]
    public void NullableIntWhereAStringIsNeeded_KeepsTheTypeMessage() =>
        Assert.DoesNotContain("can be null", Explained("class U { static string M(int? power) { string s = power; return s; } }").Explanation!.En);

    [Fact]
    public void ThisMemberThatIsNullable_NamesThisInTheAdvice() =>
        Assert.Equal(
            "\"this.p\" can be null (int?): use this.p ?? 0 or this.p.Value.",
            Explained("class U { int? p; int M() { return this.p; } }").Explanation!.En);

    // One mistake, one explanation: calling an event from outside

    [Fact]
    public void EventCalledFromOutsideWithTheWrongNumberOfArguments_IsExplainedOnce()
    {
        var errors = Errors("class Bell { public event System.Action? Rang; }\nclass U { static void M() { var b = new Bell(); b.Rang(1); } }");

        var only = Assert.Single(errors);
        Assert.Equal("Outside the class \"Bell\" you can only use += or -= on the event \"Rang\".", only.Explanation!.En);
    }
}
