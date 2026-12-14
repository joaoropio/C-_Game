using CodeQuest.Core;
using CodeQuest.Core.Levels;
using CodeQuest.Core.Running;
using CodeQuest.Engine;

namespace CodeQuest.Tests.Levels;

public class LevelSolutionTests
{
    private static readonly IReadOnlyList<Level> Levels = LevelRepository.Load(
        Path.Combine(AppContext.BaseDirectory, "content", "levels"));

    private readonly RoslynCodeRunner _runner = new();

    public static TheoryData<string> LevelIds()
    {
        var data = new TheoryData<string>();
        foreach (var level in Levels)
        {
            data.Add(level.Id);
        }

        return data;
    }

    private static Level Find(string id) => Levels.Single(level => level.Id == id);

    private Task<RunResult> Run(Level level, string playerCode) =>
        _runner.RunAsync(
            new RunRequest(level.Template, playerCode, level.ValidationSource, level.World),
            Language.En,
            CancellationToken.None);

    [Fact]
    public void RealContent_HasTheSixWorld1LevelsInOrder() =>
        Assert.Equal(
            ["01-variables", "02-operators", "03-conditions", "04-loops", "05-arrays", "06-strings"],
            Levels.Where(level => level.World == 1).Select(level => level.Id));

    [Theory]
    [MemberData(nameof(LevelIds))]
    public async Task Solution_Passes(string id)
    {
        var level = Find(id);

        var result = await Run(level, level.Solution);

        Assert.IsType<Passed>(result);
    }

    [Theory]
    [MemberData(nameof(LevelIds))]
    public async Task Solution_EveryCheckPasses(string id)
    {
        var level = Find(id);

        var result = Assert.IsType<Passed>(await Run(level, level.Solution));

        Assert.NotEmpty(result.Checks);
        Assert.All(result.Checks, check => Assert.True(check.Passed, $"{check.Case}: {check.Actual} vs {check.Expected}"));
    }

    [Theory]
    [MemberData(nameof(LevelIds))]
    public async Task Starter_DoesNotPass(string id)
    {
        var level = Find(id);

        var result = await Run(level, level.StarterCode);

        Assert.IsNotType<Passed>(result);
    }

    [Theory]
    [MemberData(nameof(LevelIds))]
    public async Task Solution_FitsThreeStarLimit(string id)
    {
        var level = Find(id);

        var result = Assert.IsType<Passed>(await Run(level, level.Solution));

        Assert.True(
            result.StatementCount <= level.MaxStatementsForThreeStars,
            $"{result.StatementCount} statements, limit {level.MaxStatementsForThreeStars}");
    }

    [Theory]
    [MemberData(nameof(LevelIds))]
    public void AllTexts_HavePtAndEn(string id)
    {
        var level = Find(id);
        var texts = new[] { level.Title, level.Story, level.Concept }.Concat(level.Hints);

        Assert.All(texts, text =>
        {
            Assert.False(string.IsNullOrWhiteSpace(text.Pt));
            Assert.False(string.IsNullOrWhiteSpace(text.En));
        });
    }

    [Theory]
    [MemberData(nameof(LevelIds))]
    public void EachLevel_HasTwoHints(string id) =>
        Assert.Equal(2, Find(id).Hints.Count);

    [Theory]
    [InlineData("01-variables", "string name = null;\nint health = 100;\ndouble mana = 50.5;\nbool isAlive = true;", "name")]
    [InlineData("03-conditions", "return null;", "rune = \"fire\"")]
    [InlineData("06-strings", "return null;", "name = \"merlin\"")]
    public async Task NullResult_IsShownAsNullNotAsEmptyString(string id, string playerCode, string failingCase)
    {
        var level = Find(id);

        var result = Assert.IsType<ChecksFailed>(await Run(level, playerCode));

        Assert.Equal("null", result.Checks.First(check => check.Case == failingCase).Actual);
    }

    [Fact]
    public async Task Level2_UnqualifiedMathMax_Passed()
    {
        var level = Find("02-operators");

        var result = await Run(level, "return Math.Max(0, attack * multiplier - defense);");

        Assert.IsType<Passed>(result);
    }

    private async Task<LocalizedText> ExplanationFor(string levelId, string playerCode)
    {
        var level = Find(levelId);

        var result = Assert.IsType<CompilationFailed>(await Run(level, playerCode));

        return Assert.Single(result.Errors).Explanation!;
    }

    [Fact]
    public async Task Level1_DoubleHealth_ExplainsTypeMismatch()
    {
        var explanation = await ExplanationFor(
            "01-variables",
            "string name = \"Merlin\";\ndouble health = 100;\ndouble mana = 50.5;\nbool isAlive = true;");

        Assert.Contains("health", explanation.Pt);
        Assert.Contains("double", explanation.Pt);
        Assert.Contains("int", explanation.Pt);
        Assert.Contains("health", explanation.En);
        Assert.Contains("int", explanation.En);
    }

    [Fact]
    public async Task Level1_DecimalHealthLiteral_ExplainsTypeMismatch()
    {
        var explanation = await ExplanationFor(
            "01-variables",
            "string name = \"Merlin\";\nint health = 50.5;\ndouble mana = 50.5;\nbool isAlive = true;");

        Assert.Contains("\"health\"", explanation.Pt);
        Assert.Contains("double", explanation.Pt);
        Assert.Contains("int", explanation.Pt);
        Assert.Contains("\"health\"", explanation.En);
        Assert.Contains("double", explanation.En);
        Assert.Contains("int", explanation.En);
    }

    [Fact]
    public async Task Level1_UnassignedHealth_ExplainsUnassignedVariable()
    {
        var explanation = await ExplanationFor(
            "01-variables",
            "string name = \"Merlin\";\nint health;\ndouble mana = 50.5;\nbool isAlive = true;");

        Assert.Contains("health", explanation.Pt);
        Assert.Contains("valor", explanation.Pt);
        Assert.Contains("a value", explanation.En);
    }

    [Fact]
    public async Task Level2_InfiniteRecursion_RuntimeErrorAndServerSurvives()
    {
        var level = Find("02-operators");

        var result = Assert.IsType<RuntimeError>(await Run(level, "return Damage(attack, defense, multiplier);"));

        Assert.Equal("The spell keeps calling itself and never stops (infinite recursion).", result.Explanation.En);
        Assert.Equal("O feitiço chama-se a si próprio sem parar (recursão infinita).", result.Explanation.Pt);
        Assert.Equal(1, result.Line);
        Assert.IsType<Passed>(await Run(level, level.Solution));
    }

    [Fact]
    public async Task Level2_MissingReturn_ExplainsReturn()
    {
        var explanation = await ExplanationFor("02-operators", "int x = attack;");

        Assert.Contains("return", explanation.Pt);
        Assert.Contains("return", explanation.En);
    }

    [Fact]
    public async Task Level3_SwitchWithoutDefault_ExplainsReturn()
    {
        var explanation = await ExplanationFor(
            "03-conditions",
            "switch (rune)\n{\n    case \"fire\":\n        return \"left\";\n}");

        Assert.Contains("return", explanation.Pt);
        Assert.Contains("return", explanation.En);
    }

    [Fact]
    public async Task Level4_OffByOne_ExplainsExpectedAndActual()
    {
        var level = Find("04-loops");

        var result = Assert.IsType<ChecksFailed>(await Run(
            level,
            "int mana = 0;\nfor (int turn = 1; turn < turns; turn++)\n{\n    mana += turn;\n}\nreturn mana;"));

        Assert.Contains(new CheckOutcome("turns = 3", "6", "3"), result.Checks);
    }

    [Fact]
    public async Task Level4_InfiniteLoop_TimedOut()
    {
        var level = Find("04-loops");

        var result = await Run(level, "while (true) { }");

        Assert.IsType<TimedOut>(result);
    }

    [Fact]
    public async Task Level5_EmptyShelf_IsChecked()
    {
        var level = Find("05-arrays");

        var result = Assert.IsType<ChecksFailed>(await Run(
            level,
            "if (potions.Length == 0)\n{\n    return 1;\n}\n\nint total = 0;\nforeach (int count in potions)\n{\n    total += count;\n}\n\nreturn total;"));

        Assert.Contains(new CheckOutcome("potions = { }", "0", "1"), result.Checks);
    }

    [Fact]
    public async Task Level5_IndexPastEnd_ExplainsPosition()
    {
        var level = Find("05-arrays");

        var result = Assert.IsType<RuntimeError>(await Run(level, "return potions[potions.Length];"));

        Assert.Contains("position that doesn't exist", result.Explanation.En);
        Assert.Contains("posição que não existe", result.Explanation.Pt);
    }

    [Fact]
    public async Task Level6_CharPlusInt_ExplainsWhatWentWrong()
    {
        var level = Find("06-strings");

        var result = Assert.IsType<ChecksFailed>(await Run(
            level,
            "return (char.ToUpper(name[0]) + name.Length).ToString();"));

        Assert.Contains(new CheckOutcome("name = \"merlin\"", "\"M6\"", "\"83\""), result.Checks);
    }

    [Fact]
    public async Task Level6_CharPlusInt_WithoutToString_ExplainsTypeMismatch()
    {
        var explanation = await ExplanationFor("06-strings", "return char.ToUpper(name[0]) + name.Length;");

        Assert.Contains("int", explanation.Pt);
        Assert.Contains("string", explanation.Pt);
        Assert.Contains("int", explanation.En);
        Assert.Contains("string", explanation.En);
    }

    [Fact]
    public async Task Level6_ThreeStatementSolution_FitsThreeStarLimit()
    {
        var level = Find("06-strings");

        var result = Assert.IsType<Passed>(await Run(
            level,
            "char first = char.ToUpper(name[0]);\nint letters = name.Length;\nreturn $\"{first}{letters}\";"));

        Assert.True(result.StatementCount <= level.MaxStatementsForThreeStars);
    }

    [Fact]
    public async Task Level6_Interpolation_Passes()
    {
        var level = Find("06-strings");

        var result = await Run(level, "return $\"{char.ToUpper(name[0])}{name.Length}\";");

        Assert.IsType<Passed>(result);
    }

    [Fact]
    public async Task Level6_CharToUpperWithoutArguments_FailsToCompile()
    {
        var level = Find("06-strings");

        var result = await Run(level, "return $\"{name[0].ToUpper()}{name.Length}\";");

        Assert.IsType<CompilationFailed>(result);
    }

    [Fact]
    public async Task Level2_WrongDamage_ReportsExpectedAndObtained()
    {
        var level = Find("02-operators");

        var result = Assert.IsType<ChecksFailed>(await Run(level, "return attack + multiplier - defense;"));

        Assert.Contains(new CheckOutcome("attack = 10, defense = 3, multiplier = 2", "17", "9"), result.Checks);
    }

    [Fact]
    public async Task Level3_WrongDoor_ReportsExpectedAndObtained()
    {
        var level = Find("03-conditions");

        var result = Assert.IsType<ChecksFailed>(await Run(level, "return \"center\";"));

        Assert.Contains(new CheckOutcome("rune = \"fire\"", "\"left\"", "\"center\""), result.Checks);
    }

    [Fact]
    public async Task Level1_WrongHealth_ReportsExpectedAndObtained()
    {
        var level = Find("01-variables");

        var result = Assert.IsType<ChecksFailed>(await Run(
            level,
            "string name = \"Merlin\";\nint health = 90;\ndouble mana = 50.5;\nbool isAlive = true;"));

        Assert.Equal(new CheckOutcome("health", "100", "90"), Assert.Single(result.Checks, check => !check.Passed));
        Assert.Equal(["name", "health", "mana", "isAlive"], result.Checks.Select(check => check.Case));
    }

    [Fact]
    public async Task Level1_MissingVariable_ExplainsWhichOne()
    {
        var level = Find("01-variables");

        var result = Assert.IsType<CompilationFailed>(await Run(level, level.StarterCode));

        Assert.Contains(result.Errors, error => error.Explanation?.En.Contains("health") == true);
    }

    [Fact]
    public async Task Level7_WrongCap_ReportsExpectedAndObtained()
    {
        var level = Find("07-methods");

        var result = Assert.IsType<ChecksFailed>(await Run(level, "static int Heal(int health, int potion) => health + potion;"));

        Assert.Contains(new CheckOutcome("Heal(90, 30)", "100", "120"), result.Checks);
    }

    [Fact]
    public async Task Level7_MissingStatic_Explains()
    {
        var level = Find("07-methods");

        var result = Assert.IsType<CompilationFailed>(await Run(level, "int Heal(int health, int potion) => Math.Min(health + potion, 100);"));

        Assert.Equal("The method \"Heal\" needs to be static.", Assert.Single(result.Errors).Explanation!.En);
    }

    [Fact]
    public async Task Level7_WrongName_ExplainsMissingMethod()
    {
        var level = Find("07-methods");

        var result = Assert.IsType<CompilationFailed>(await Run(level, "static int Cure(int health, int potion) => Math.Min(health + potion, 100);"));

        Assert.Equal("The method \"Heal\" is missing.", Assert.Single(result.Errors).Explanation!.En);
    }

    [Fact]
    public async Task Level7_TwoStatementSolution_Passes()
    {
        var level = Find("07-methods");

        var result = Assert.IsType<Passed>(await Run(
            level,
            "static int Heal(int health, int potion)\n{\n    int total = health + potion;\n    return Math.Min(total, 100);\n}"));

        Assert.True(result.StatementCount <= level.MaxStatementsForThreeStars);
    }

    private const string Level8Shield = "static int Shield(int strength, int turns = 1) => strength * turns;";

    [Fact]
    public async Task Level8_Solution_RunsTheFiveOverloadChecksWithinTheStarLimit()
    {
        var level = Find("08-overloads");

        var result = Assert.IsType<Passed>(await Run(level, level.Solution));

        Assert.Equal(["Fireball(5)", "Fireball(2)", "Fireball(\"goblin\")", "Shield(4)", "Shield(4, 3)"], result.Checks.Select(check => check.Case));
        Assert.Equal(3, level.MaxStatementsForThreeStars);
        Assert.True(result.StatementCount <= level.MaxStatementsForThreeStars);
    }

    [Fact]
    public async Task Level8_WrongText_ReportsExpectedAndObtained()
    {
        var level = Find("08-overloads");

        var result = Assert.IsType<ChecksFailed>(await Run(
            level,
            "static int Fireball(int power) => power * 2;\nstatic string Fireball(string target) => \"Fireball \" + target;\n" + Level8Shield));

        Assert.Contains(new CheckOutcome("Fireball(\"goblin\")", "\"Fireball at goblin\"", "\"Fireball goblin\""), result.Checks);
    }

    [Theory]
    [InlineData("static int Fireball(int power, int targets = 1) => power * 2 * targets;\n" + Level8Shield)]
    [InlineData("static int Fireball(int power) => power * 2;\n" + Level8Shield)]
    public async Task Level8_WithoutTheTextOverload_DoesNotPass(string playerCode)
    {
        var level = Find("08-overloads");

        var result = await Run(level, playerCode);

        Assert.IsType<CompilationFailed>(result);
    }

    [Fact]
    public async Task Level8_SameSignatureTwice_Explains()
    {
        var level = Find("08-overloads");

        var result = Assert.IsType<CompilationFailed>(await Run(
            level,
            "static int Fireball(int power) => power * 2;\nstatic int Fireball(int energy) => energy * 2;\nstatic string Fireball(string target) => \"Fireball at \" + target;\n" + Level8Shield));

        var error = Assert.Single(result.Errors);
        Assert.Equal(2, error.Line);
        Assert.Equal("There is already a method \"Fireball\" with these same parameters.", error.Explanation!.En);
    }

    [Fact]
    public async Task Level8_MissingOptional_ExplainsArguments()
    {
        var level = Find("08-overloads");

        var result = Assert.IsType<CompilationFailed>(await Run(
            level,
            "static int Fireball(int power) => power * 2;\nstatic string Fireball(string target) => \"Fireball at \" + target;\nstatic int Shield(int strength, int turns) => strength * turns;"));

        Assert.Equal("Missing arguments in the call to method \"Shield\": no value for \"turns\".", result.Errors[0].Explanation!.En);
    }

    private const string SplitManaThatThrows =
        "static int SplitMana(int mana, int wizards)\n{\n    if (wizards <= 0)\n    {\n        throw new ArgumentException(\"no wizards\");\n    }\n\n    return mana / wizards;\n}\n";

    private const string SafeSplitWithRealCatch =
        "static int SafeSplit(int mana, int wizards)\n{\n    try { return SplitMana(mana, wizards); }\n    catch (ArgumentException) { return 0; }\n}";

    [Fact]
    public async Task Level9_Solution_RunsTheFiveExceptionChecksWithinTheStarLimit()
    {
        var level = Find("09-exceptions");

        var result = Assert.IsType<Passed>(await Run(level, level.Solution));

        Assert.Equal(
            ["SplitMana(10, 2)", "SplitMana(10, 0)", "SplitMana(10, -1)", "SafeSplit(10, 0)", "SafeSplit(9, 3)"],
            result.Checks.Select(check => check.Case));
        Assert.Equal(
            ["returns 5", "throws ArgumentException", "throws ArgumentException", "catches ArgumentException, returns 0", "returns 3"],
            result.Checks.Select(check => check.Expected));
        Assert.Equal(6, level.MaxStatementsForThreeStars);
        Assert.True(result.StatementCount <= level.MaxStatementsForThreeStars);
    }

    [Fact]
    public async Task Level9_CompactThrowExpressionSolution_FitsTheStarLimit()
    {
        var level = Find("09-exceptions");

        var result = Assert.IsType<Passed>(await Run(
            level,
            "static int SplitMana(int mana, int wizards) => wizards <= 0 ? throw new ArgumentException(\"no wizards\") : mana / wizards;\n" + SafeSplitWithRealCatch));

        Assert.True(result.StatementCount <= level.MaxStatementsForThreeStars);
    }

    [Fact]
    public async Task Level9_NoGuardClause_ReportsWhichExceptionWasThrownInstead()
    {
        var level = Find("09-exceptions");

        var result = Assert.IsType<ChecksFailed>(await Run(
            level,
            "static int SplitMana(int mana, int wizards) => mana / wizards;\nstatic int SafeSplit(int mana, int wizards) => 0;"));

        Assert.Contains(new CheckOutcome("SplitMana(10, 0)", "throws ArgumentException", "throws DivideByZeroException"), result.Checks);
        Assert.Contains(new CheckOutcome("SplitMana(10, -1)", "throws ArgumentException", "returns -10"), result.Checks);
    }

    [Theory]
    [InlineData("static int SafeSplit(int mana, int wizards)\n{\n    if (wizards <= 0)\n    {\n        return 0;\n    }\n\n    return SplitMana(mana, wizards);\n}")]
    [InlineData("static int SafeSplit(int mana, int wizards) => wizards <= 0 ? 0 : SplitMana(mana, wizards);")]
    public async Task Level9_IfInsteadOfCatch_IsRejected(string safeSplit)
    {
        var level = Find("09-exceptions");

        var result = Assert.IsType<ChecksFailed>(await Run(level, SplitManaThatThrows + safeSplit));

        Assert.Contains(
            new CheckOutcome("SafeSplit(10, 0)", "catches ArgumentException, returns 0", "returns 0 without catching anything"),
            result.Checks);
    }

    [Fact]
    public async Task Level9_CatchingTheWrongType_ReportsTheExceptionThatEscaped()
    {
        var level = Find("09-exceptions");

        var result = Assert.IsType<ChecksFailed>(await Run(
            level,
            SplitManaThatThrows +
            "static int SafeSplit(int mana, int wizards)\n{\n    try { return SplitMana(mana, wizards); }\n    catch (DivideByZeroException) { return 0; }\n}"));

        Assert.Contains(
            new CheckOutcome("SafeSplit(10, 0)", "catches ArgumentException, returns 0", "throws ArgumentException"),
            result.Checks);
    }

    [Fact]
    public async Task Level9_UncaughtException_IsReportedPerCaseNotACrash()
    {
        var level = Find("09-exceptions");

        var result = Assert.IsType<ChecksFailed>(await Run(
            level,
            SplitManaThatThrows + "static int SafeSplit(int mana, int wizards) => SplitMana(mana, wizards);"));

        Assert.Contains(
            new CheckOutcome("SafeSplit(10, 0)", "catches ArgumentException, returns 0", "throws ArgumentException"),
            result.Checks);
        Assert.Contains(new CheckOutcome("SafeSplit(9, 3)", "returns 3", "returns 3"), result.Checks);
    }

    [Fact]
    public async Task Level9_ConsecutiveRuns_EachWatchTheirOwnCatch()
    {
        var level = Find("09-exceptions");
        var ifVersion = SplitManaThatThrows + "static int SafeSplit(int mana, int wizards) => wizards <= 0 ? 0 : SplitMana(mana, wizards);";

        Assert.IsType<Passed>(await Run(level, level.Solution));
        Assert.IsType<ChecksFailed>(await Run(level, ifVersion));
        Assert.IsType<Passed>(await Run(level, level.Solution));
        Assert.IsType<ChecksFailed>(await Run(level, ifVersion));
    }

    [Fact]
    public async Task Level9_GuardTripInsideAChecked_StaysARuntimeErrorBecauseOfTheValidationFilter()
    {
        var level = Find("09-exceptions");

        var result = Assert.IsType<RuntimeError>(await Run(
            level,
            "static int SplitMana(int mana, int wizards) => SplitMana(mana, wizards);\n" + SafeSplitWithRealCatch));

        Assert.Equal("The spell keeps calling itself and never stops (infinite recursion).", result.Explanation.En);
    }

    [Fact]
    public async Task Level9_InfiniteLoopInCheckedSpell_IsTimedOutNotAThrowsText()
    {
        var level = Find("09-exceptions");

        Assert.IsType<TimedOut>(await Run(
            level,
            "static int SplitMana(int mana, int wizards)\n{\n    while (true) { }\n}\nstatic int SafeSplit(int mana, int wizards) => 0;"));
    }

    [Fact]
    public async Task Level10_Solution_RunsTheFourListChecksWithinTheStarLimit()
    {
        var level = Find("10-lists");

        var result = Assert.IsType<Passed>(await Run(level, level.Solution));

        Assert.Equal(
            ["PackBag({ \"ruby\", \"stone\", \"key\" })", "PackBag({ \"stone\" })", "PackBag({ })", "PackBag({ \"key\", \"key\" })"],
            result.Checks.Select(check => check.Case));
        Assert.Equal(["{ \"ruby\", \"key\" }", "{ }", "{ }", "{ \"key\", \"key\" }"], result.Checks.Select(check => check.Expected));
        Assert.Equal(5, level.MaxStatementsForThreeStars);
        Assert.True(result.StatementCount <= level.MaxStatementsForThreeStars);
    }

    [Fact]
    public async Task Level10_ReturnsNull_ShowsNull()
    {
        var level = Find("10-lists");

        var result = Assert.IsType<ChecksFailed>(await Run(level, "static List<string> PackBag(string[] loot)\n{\n    return null;\n}"));

        Assert.Equal("null", result.Checks.First().Actual);
    }

    [Fact]
    public async Task Level10_KeepsEverything_ReportsExpectedAndObtained()
    {
        var level = Find("10-lists");

        var result = Assert.IsType<ChecksFailed>(await Run(
            level,
            "static List<string> PackBag(string[] loot)\n{\n    return new List<string>(loot);\n}"));

        Assert.Contains(new CheckOutcome("PackBag({ \"ruby\", \"stone\", \"key\" })", "{ \"ruby\", \"key\" }", "{ \"ruby\", \"stone\", \"key\" }"), result.Checks);
        Assert.Contains(new CheckOutcome("PackBag({ })", "{ }", "{ }"), result.Checks);
    }

    [Fact]
    public async Task Level10_ReversedOrder_DoesNotPass()
    {
        var level = Find("10-lists");

        Assert.IsType<ChecksFailed>(await Run(
            level,
            "static List<string> PackBag(string[] loot)\n{\n    var bag = new List<string>();\n    foreach (var item in loot)\n    {\n        if (item != \"stone\")\n        {\n            bag.Insert(0, item);\n        }\n    }\n\n    return bag;\n}"));
    }

    [Fact]
    public async Task Level10_LinqOneLiner_Passes()
    {
        var level = Find("10-lists");

        var result = Assert.IsType<Passed>(await Run(
            level,
            "static List<string> PackBag(string[] loot)\n{\n    return loot.Where(item => item != \"stone\").ToList();\n}"));

        Assert.Equal(1, result.StatementCount);
    }

    [Theory]
    [InlineData("static string[] PackBag(string[] loot) => Array.FindAll(loot, item => item != \"stone\");")]
    [InlineData("static IEnumerable<string> PackBag(string[] loot)\n{\n    foreach (var item in loot)\n    {\n        if (item != \"stone\")\n        {\n            yield return item;\n        }\n    }\n}")]
    public async Task Level10_ArrayInsteadOfList_IsRejected(string playerCode)
    {
        var level = Find("10-lists");

        var result = Assert.IsType<ChecksFailed>(await Run(level, playerCode));

        Assert.All(result.Checks, check => Assert.Equal("not a List<string>", check.Actual));
    }

    [Fact]
    public async Task Level10_NullItem_IsShownAsNull()
    {
        var level = Find("10-lists");

        var result = Assert.IsType<ChecksFailed>(await Run(
            level,
            "static List<string> PackBag(string[] loot)\n{\n    return new List<string> { null };\n}"));

        Assert.Equal("{ null }", result.Checks.First().Actual);
    }

    [Fact]
    public async Task Level11_Solution_RunsTheFourDictionaryChecksWithinTheStarLimit()
    {
        var level = Find("11-dictionaries");

        var result = Assert.IsType<Passed>(await Run(level, level.Solution));

        Assert.Equal(
            ["CountPotions({ \"heal\", \"mana\", \"heal\" })", "CountPotions({ })", "CountPotions({ \"fire\" })", "CountPotions({ \"mana\", \"fire\", \"mana\", \"mana\" })"],
            result.Checks.Select(check => check.Case));
        Assert.Equal(["{ [\"heal\"] = 2, [\"mana\"] = 1 }", "{ }", "{ [\"fire\"] = 1 }", "{ [\"fire\"] = 1, [\"mana\"] = 3 }"], result.Checks.Select(check => check.Expected));
        Assert.Equal(6, level.MaxStatementsForThreeStars);
        Assert.True(result.StatementCount <= level.MaxStatementsForThreeStars);
    }

    [Fact]
    public async Task Level11_ReturnsNull_ShowsNull()
    {
        var level = Find("11-dictionaries");

        var result = Assert.IsType<ChecksFailed>(await Run(level, "static Dictionary<string, int> CountPotions(string[] potions)\n{\n    return null;\n}"));

        Assert.Equal("null", result.Checks.First().Actual);
    }

    [Fact]
    public async Task Level11_CountsEverythingAsOne_ReportsExpectedAndObtained()
    {
        var level = Find("11-dictionaries");

        var result = Assert.IsType<ChecksFailed>(await Run(
            level,
            "static Dictionary<string, int> CountPotions(string[] potions)\n{\n    var counts = new Dictionary<string, int>();\n    foreach (var potion in potions)\n    {\n        counts[potion] = 1;\n    }\n\n    return counts;\n}"));

        Assert.Contains(new CheckOutcome("CountPotions({ \"heal\", \"mana\", \"heal\" })", "{ [\"heal\"] = 2, [\"mana\"] = 1 }", "{ [\"heal\"] = 1, [\"mana\"] = 1 }"), result.Checks);
        Assert.Contains(new CheckOutcome("CountPotions({ })", "{ }", "{ }"), result.Checks);
    }

    [Fact]
    public async Task Level11_LinqOneLiner_Passes()
    {
        var level = Find("11-dictionaries");

        var result = Assert.IsType<Passed>(await Run(
            level,
            "static Dictionary<string, int> CountPotions(string[] potions)\n{\n    return potions.GroupBy(potion => potion).ToDictionary(group => group.Key, group => group.Count());\n}"));

        Assert.Equal(1, result.StatementCount);
    }

    [Fact]
    public async Task Level11_TryGetValueSolution_Passes()
    {
        var level = Find("11-dictionaries");

        var result = Assert.IsType<Passed>(await Run(
            level,
            "static Dictionary<string, int> CountPotions(string[] potions)\n{\n    var counts = new Dictionary<string, int>();\n    foreach (var potion in potions)\n    {\n        counts.TryGetValue(potion, out var seen);\n        counts[potion] = seen + 1;\n    }\n\n    return counts;\n}"));

        Assert.True(result.StatementCount <= level.MaxStatementsForThreeStars);
    }

    [Theory]
    [InlineData("static SortedDictionary<string, int> CountPotions(string[] potions)\n{\n    var counts = new SortedDictionary<string, int>();\n    foreach (var potion in potions)\n    {\n        counts[potion] = counts.GetValueOrDefault(potion) + 1;\n    }\n\n    return counts;\n}")]
    [InlineData("static List<KeyValuePair<string, int>> CountPotions(string[] potions)\n{\n    return potions.GroupBy(potion => potion).Select(group => new KeyValuePair<string, int>(group.Key, group.Count())).ToList();\n}")]
    [InlineData("static IEnumerable<IGrouping<string, string>> CountPotions(string[] potions)\n{\n    return potions.GroupBy(potion => potion);\n}")]
    public async Task Level11_NotADictionary_IsRejected(string playerCode)
    {
        var level = Find("11-dictionaries");

        var result = Assert.IsType<ChecksFailed>(await Run(level, playerCode));

        Assert.All(result.Checks, check => Assert.Equal("not a Dictionary<string, int>", check.Actual));
    }

    [Fact]
    public async Task Level11_KeyNotFound_Explains()
    {
        var level = Find("11-dictionaries");

        var result = Assert.IsType<RuntimeError>(await Run(
            level,
            "static Dictionary<string, int> CountPotions(string[] potions)\n{\n    var counts = new Dictionary<string, int>();\n    foreach (var potion in potions)\n    {\n        counts[potion]++;\n    }\n\n    return counts;\n}"));

        Assert.Equal("You asked for a key the dictionary does not have. Check with ContainsKey or TryGetValue before reading it.", result.Explanation.En);
        Assert.Equal(6, result.Line);
    }

    private const string StaticHealthSlime = "class Slime\n{\n    public string Name;\n    public static int Health;\n\n    public void Hit(int damage)\n    {\n        Health -= damage;\n        if (Health < 0)\n        {\n            Health = 0;\n        }\n    }\n\n    public bool IsAlive()\n    {\n        return Health > 0;\n    }\n}";

    [Fact]
    public async Task Level12_Solution_RunsTheTenSlimeChecksWithinTheStarLimit()
    {
        var level = Find("12-classes");

        var result = Assert.IsType<Passed>(await Run(level, level.Solution));

        Assert.Equal(
            [
                "typeof(Slime)",
                "new Slime { Health = 10 }; Hit(3); Health",
                "new Slime { Health = 10 }; Hit(20); Health",
                "new Slime { Health = 6 }; Hit(2); Health",
                "new Slime { Health = 10 }; Hit(3); Hit(3); Health",
                "new Slime { Health = 0 }.IsAlive()",
                "new Slime { Health = 4 }.IsAlive()",
                "a, b = new Slime { Health = 10 }; a.Hit(5); a.Health",
                "a, b = new Slime { Health = 10 }; a.Hit(5); b.Health",
                "a = new Slime { Name = \"Blob\" }, b = new Slime { Name = \"Goo\" }; a.Name",
            ],
            result.Checks.Select(check => check.Case));
        Assert.Equal(["class", "7", "0", "4", "4", "false", "true", "5", "10", "\"Blob\""], result.Checks.Select(check => check.Expected));
        Assert.Equal(4, level.MaxStatementsForThreeStars);
        Assert.True(result.StatementCount <= level.MaxStatementsForThreeStars);
    }

    [Fact]
    public async Task Level12_MathMaxSolution_Passes()
    {
        var level = Find("12-classes");

        var result = Assert.IsType<Passed>(await Run(
            level,
            "class Slime\n{\n    public string Name;\n    public int Health;\n\n    public void Hit(int damage)\n    {\n        Health = Math.Max(0, Health - damage);\n    }\n\n    public bool IsAlive() => Health > 0;\n}"));

        Assert.Equal(2, result.StatementCount);
    }

    [Fact]
    public async Task Level12_HitWithoutClamp_ReportsExpectedAndObtained()
    {
        var level = Find("12-classes");

        var result = Assert.IsType<ChecksFailed>(await Run(
            level,
            "class Slime\n{\n    public string Name;\n    public int Health;\n\n    public void Hit(int damage)\n    {\n        Health -= damage;\n    }\n\n    public bool IsAlive()\n    {\n        return Health > 0;\n    }\n}"));

        Assert.Contains(new CheckOutcome("new Slime { Health = 10 }; Hit(20); Health", "0", "-10"), result.Checks);
    }

    [Fact]
    public async Task Level12_StaticHealth_IsRejected()
    {
        var level = Find("12-classes");

        var result = Assert.IsType<ChecksFailed>(await Run(level, StaticHealthSlime));

        Assert.Contains(new CheckOutcome("a, b = new Slime { Health = 10 }; a.Hit(5); b.Health", "10", "5"), result.Checks);
    }

    [Fact]
    public async Task Level12_IsAliveAlwaysTrue_IsRejected()
    {
        var level = Find("12-classes");

        var result = Assert.IsType<ChecksFailed>(await Run(
            level,
            "class Slime\n{\n    public string Name;\n    public int Health;\n\n    public void Hit(int damage)\n    {\n        Health = Math.Max(0, Health - damage);\n    }\n\n    public bool IsAlive()\n    {\n        return true;\n    }\n}"));

        Assert.Contains(new CheckOutcome("new Slime { Health = 0 }.IsAlive()", "false", "true"), result.Checks);
    }

    [Fact]
    public async Task Level12_PrivateFields_AreReportedAsNotPublic()
    {
        var level = Find("12-classes");

        var result = Assert.IsType<ChecksFailed>(await Run(
            level,
            "class Slime\n{\n    string Name;\n    int Health;\n\n    public void Hit(int damage)\n    {\n        Health = Math.Max(0, Health - damage);\n    }\n\n    public bool IsAlive()\n    {\n        return Health > 0;\n    }\n}"));

        Assert.Contains(result.Checks, check => check.Actual == "no public field Health");
    }

    [Fact]
    public async Task Level12_MissingClass_Explains()
    {
        var level = Find("12-classes");

        var result = Assert.IsType<CompilationFailed>(await Run(level, "class Blob\n{\n    public int Health;\n}"));

        Assert.All(result.Errors, error =>
        {
            Assert.Equal("The class \"Slime\" is missing.", error.Explanation!.En);
            Assert.Equal("Falta a classe \"Slime\".", error.Explanation.Pt);
        });
    }

    [Theory]
    [InlineData("Health = Math.Max(0, 10 - damage);")]
    [InlineData("Health = damage == 3 ? 7 : damage == 20 ? 0 : 10;")]
    public async Task Level12_IgnoresCurrentHealth_IsRejected(string hitBody)
    {
        var level = Find("12-classes");

        var result = Assert.IsType<ChecksFailed>(await Run(
            level,
            $"class Slime\n{{\n    public string Name;\n    public int Health;\n\n    public void Hit(int damage)\n    {{\n        {hitBody}\n    }}\n\n    public bool IsAlive()\n    {{\n        return Health > 0;\n    }}\n}}"));

        Assert.Contains(result.Checks, check => check.Case == "new Slime { Health = 6 }; Hit(2); Health" && !check.Passed);
        Assert.Contains(result.Checks, check => check.Case == "new Slime { Health = 10 }; Hit(3); Hit(3); Health" && !check.Passed);
    }

    [Fact]
    public async Task Level12_StaticName_IsRejected()
    {
        var level = Find("12-classes");

        var result = Assert.IsType<ChecksFailed>(await Run(level, level.Solution.Replace("public string Name;", "public static string Name;")));

        Assert.Contains(new CheckOutcome("a = new Slime { Name = \"Blob\" }, b = new Slime { Name = \"Goo\" }; a.Name", "\"Blob\"", "\"Goo\""), result.Checks);
    }

    [Fact]
    public async Task Level12_StructSlime_IsToldItMustBeAClass()
    {
        var level = Find("12-classes");

        var result = Assert.IsType<ChecksFailed>(await Run(level, level.Solution.Replace("class Slime", "struct Slime")));

        Assert.Contains(new CheckOutcome("typeof(Slime)", "class", "struct"), result.Checks);
    }

    [Fact]
    public async Task Level12_StaticMethods_Explains()
    {
        var level = Find("12-classes");

        var result = Assert.IsType<CompilationFailed>(await Run(level, level.StarterCode.Replace("public void Hit", "public static void Hit")));

        Assert.Single(result.Errors);
        Assert.All(result.Errors, error => Assert.Equal("\"Hit\" é static: pertence à classe e não a cada objeto. Tira o static.", error.Explanation!.Pt));
        Assert.All(result.Errors, error => Assert.Null(error.Line));
    }

    private const string GolemName = "public string Name { get; }";
    private const string GolemArmor = "public int Armor { get; private set; }";
    private const string GolemConstructorBody = "Name = name;\n        Armor = armor < 0 ? 0 : armor;";
    private const string GolemCrackBody = "if (Armor > 0)\n        {\n            Armor--;\n        }";

    private static string Golem(
        string name = GolemName,
        string armor = GolemArmor,
        string constructorBody = GolemConstructorBody,
        string crackBody = GolemCrackBody,
        string crackModifier = "public",
        string constructorModifier = "public") =>
        $"class Golem\n{{\n    {name}\n    {armor}\n\n    {constructorModifier} Golem(string name, int armor)\n    {{\n        {constructorBody}\n    }}\n\n    {crackModifier} void Crack()\n    {{\n        {crackBody}\n    }}\n}}";

    [Fact]
    public async Task Level13_Solution_RunsTheSixteenGolemChecksWithinTheStarLimit()
    {
        var level = Find("13-constructors");

        var result = Assert.IsType<Passed>(await Run(level, level.Solution));

        Assert.Equal(
            [
                "typeof(Golem)",
                "new Golem(\"Rocky\", 3); Armor",
                "new Golem(\"Pebble\", 5); Armor",
                "new Golem(\"Pebble\", -2); Armor",
                "new Golem(\"Rocky\", 3); Name",
                "new Golem(\"Pebble\", 5); Name",
                "new Golem(\"Rocky\", 3); Crack(); Armor",
                "new Golem(\"Pebble\", 5); Crack(); Crack(); Armor",
                "new Golem(\"Rocky\", 3); Crack() x4; Armor",
                "new Golem(\"Chip\", 0); Crack(); Armor",
                "a = new Golem(\"A\", 4), b = new Golem(\"B\", 4); a.Crack(); a.Armor",
                "a = new Golem(\"A\", 4), b = new Golem(\"B\", 4); a.Crack(); b.Armor",
                "a = new Golem(\"A\", 4), b = new Golem(\"B\", 4); a.Crack(); a.Name",
                "Armor setter",
                "Name setter",
                "public fields",
            ],
            result.Checks.Select(check => check.Case));
        Assert.Equal(["class", "3", "5", "0", "\"Rocky\"", "\"Pebble\"", "2", "3", "0", "0", "3", "4", "\"A\"", "private set", "no public set", "none"], result.Checks.Select(check => check.Expected));
        Assert.Equal(4, level.MaxStatementsForThreeStars);
        Assert.True(result.StatementCount <= level.MaxStatementsForThreeStars);
    }

    [Fact]
    public async Task Level13_MathMaxSolution_Passes()
    {
        var level = Find("13-constructors");

        var result = Assert.IsType<Passed>(await Run(level, Golem(constructorBody: "Name = name;\n        Armor = Math.Max(0, armor);", crackBody: "Armor = Math.Max(0, Armor - 1);")));

        Assert.Equal(3, result.StatementCount);
    }

    [Fact]
    public async Task Level13_NegativeArmorKept_ReportsExpectedAndObtained()
    {
        var level = Find("13-constructors");

        var result = Assert.IsType<ChecksFailed>(await Run(level, Golem(constructorBody: "Name = name;\n        Armor = armor;")));

        Assert.Contains(new CheckOutcome("new Golem(\"Pebble\", -2); Armor", "0", "-2"), result.Checks);
    }

    [Fact]
    public async Task Level13_PublicSetter_IsRejected()
    {
        var level = Find("13-constructors");

        var result = Assert.IsType<ChecksFailed>(await Run(level, Golem(armor: "public int Armor { get; set; }")));

        Assert.Contains(new CheckOutcome("Armor setter", "private set", "public set"), result.Checks);
    }

    [Fact]
    public async Task Level13_PublicNameSetter_IsRejected()
    {
        var level = Find("13-constructors");

        var result = Assert.IsType<ChecksFailed>(await Run(level, Golem(name: "public string Name { get; set; }")));

        Assert.Contains(new CheckOutcome("Name setter", "no public set", "public set"), result.Checks);
    }

    [Fact]
    public async Task Level13_PublicFieldsInsteadOfProperties_AreReported()
    {
        var level = Find("13-constructors");

        var result = Assert.IsType<ChecksFailed>(await Run(level, Golem(name: "public string Name;", armor: "public int Armor;")));

        Assert.Contains(new CheckOutcome("Armor setter", "private set", "no property Armor"), result.Checks);
        Assert.Contains(new CheckOutcome("new Golem(\"Rocky\", 3); Armor", "3", "no public property Armor"), result.Checks);
    }

    [Fact]
    public async Task Level13_ConstructorIgnoringItsArguments_IsRejected()
    {
        var level = Find("13-constructors");

        var result = Assert.IsType<ChecksFailed>(await Run(level, Golem(constructorBody: "Name = \"Rocky\";\n        Armor = 3;")));

        Assert.Contains(result.Checks, check => check.Case == "new Golem(\"Pebble\", 5); Armor" && !check.Passed);
        Assert.Contains(result.Checks, check => check.Case == "new Golem(\"Pebble\", 5); Name" && !check.Passed);
    }

    [Fact]
    public async Task Level13_CrackIgnoringCurrentArmor_IsRejected()
    {
        var level = Find("13-constructors");

        var result = Assert.IsType<ChecksFailed>(await Run(level, Golem(crackBody: "Armor = 2;")));

        Assert.Contains(result.Checks, check => check.Case == "new Golem(\"Pebble\", 5); Crack(); Crack(); Armor" && !check.Passed);
        Assert.Contains(result.Checks, check => check.Case == "new Golem(\"Rocky\", 3); Crack() x4; Armor" && !check.Passed);
    }

    [Fact]
    public async Task Level13_CrackWithoutFloor_ReportsExpectedAndObtained()
    {
        var level = Find("13-constructors");

        var result = Assert.IsType<ChecksFailed>(await Run(level, Golem(crackBody: "Armor--;")));

        Assert.Contains(new CheckOutcome("new Golem(\"Rocky\", 3); Crack() x4; Armor", "0", "-1"), result.Checks);
    }

    [Fact]
    public async Task Level13_StaticArmor_IsRejected()
    {
        var level = Find("13-constructors");

        var result = Assert.IsType<ChecksFailed>(await Run(level, Golem(armor: "public static int Armor { get; private set; }")));

        Assert.Contains(new CheckOutcome("a = new Golem(\"A\", 4), b = new Golem(\"B\", 4); a.Crack(); b.Armor", "4", "3"), result.Checks);
    }

    [Fact]
    public async Task Level13_MissingConstructor_Explains()
    {
        var level = Find("13-constructors");

        var result = Assert.IsType<CompilationFailed>(await Run(level, "class Golem\n{\n    public string Name { get; }\n    public int Armor { get; private set; }\n\n    public void Crack()\n    {\n    }\n}"));

        Assert.All(result.Errors, error =>
        {
            Assert.Equal("\"Golem\" has no constructor that takes 2 arguments.", error.Explanation!.En);
            Assert.Equal("\"Golem\" não tem um construtor que receba 2 argumentos.", error.Explanation.Pt);
        });
    }

    [Fact]
    public async Task Level13_PrivateMemberUsedOutside_Explains()
    {
        var level = Find("13-constructors");

        var result = Assert.IsType<CompilationFailed>(await Run(level, Golem(crackModifier: "")));

        Assert.NotEmpty(result.Errors);
        Assert.All(result.Errors, error => Assert.Equal("\"Crack\" não é public, por isso não se pode usar aqui, fora da classe \"Golem\". Falta public?", error.Explanation!.Pt));
    }

    private const string CreatureClass = "class Creature\n{\n    public string Name { get; }\n    public int Health { get; }\n\n    public Creature(string name, int health)\n    {\n        Name = name;\n        Health = health;\n    }\n\n    public string Describe()\n    {\n        return Name + \" (\" + Health + \")\";\n    }\n}\n\n";

    private static string Dragon(
        string creature = CreatureClass,
        string header = "class Dragon : Creature",
        string baseCall = " : base(name, health)",
        string extraMembers = "",
        string breatheBody = "return fire * 2;") =>
        $"{creature}{header}\n{{\n    private int fire;\n{extraMembers}\n    public Dragon(string name, int health, int fire){baseCall}\n    {{\n        this.fire = fire;\n    }}\n\n    public int Breathe()\n    {{\n        {breatheBody}\n    }}\n}}";

    [Fact]
    public async Task Level14_Solution_RunsTheThirteenDragonChecksWithinTheStarLimit()
    {
        var level = Find("14-inheritance");

        var result = Assert.IsType<Passed>(await Run(level, level.Solution));

        Assert.Equal(
            [
                "new Dragon(\"Smaug\", 50, 7).Describe()",
                "new Dragon(\"Ember\", 30, 4).Describe()",
                "new Creature(\"Rat\", 5).Describe()",
                "new Dragon(\"Smaug\", 50, 7).Breathe()",
                "new Dragon(\"Ember\", 30, 4).Breathe()",
                "new Dragon(\"Wisp\", 9, 0).Breathe()",
                "new Dragon(\"Smaug\", 50, 7).Name",
                "new Dragon(\"Smaug\", 50, 7).Health",
                "new Dragon(\"Ember\", 30, 4).Health",
                "new Dragon(\"Smaug\", 50, 7) is Creature",
                "typeof(Creature)",
                "typeof(Dragon).GetMethod(\"Describe\").DeclaringType",
                "typeof(Dragon).GetMethod(\"Breathe\").DeclaringType",
            ],
            result.Checks.Select(check => check.Case));
        Assert.Equal(["\"Smaug (50)\"", "\"Ember (30)\"", "\"Rat (5)\"", "14", "8", "0", "\"Smaug\"", "50", "30", "true", "class", "Creature", "Dragon"], result.Checks.Select(check => check.Expected));
        Assert.Equal(5, level.MaxStatementsForThreeStars);
        Assert.True(result.StatementCount <= level.MaxStatementsForThreeStars);
    }

    [Fact]
    public async Task Level14_FieldsInsteadOfProperties_Pass()
    {
        var level = Find("14-inheritance");
        var creature = CreatureClass.Replace("Name { get; }", "Name;", StringComparison.Ordinal).Replace("Health { get; }", "Health;", StringComparison.Ordinal);

        Assert.IsType<Passed>(await Run(level, Dragon(creature: creature)));
    }

    [Fact]
    public async Task Level14_HardCodedBreathe_IsRejected()
    {
        var level = Find("14-inheritance");

        var result = Assert.IsType<ChecksFailed>(await Run(level, Dragon(breatheBody: "return 14;")));

        Assert.Contains(new CheckOutcome("new Dragon(\"Ember\", 30, 4).Breathe()", "8", "14"), result.Checks);
        Assert.Contains(new CheckOutcome("new Dragon(\"Wisp\", 9, 0).Breathe()", "0", "14"), result.Checks);
    }

    [Fact]
    public async Task Level14_BreatheIgnoringTheDoubling_ReportsExpectedAndObtained()
    {
        var level = Find("14-inheritance");

        var result = Assert.IsType<ChecksFailed>(await Run(level, Dragon(breatheBody: "return fire;")));

        Assert.Contains(new CheckOutcome("new Dragon(\"Smaug\", 50, 7).Breathe()", "14", "7"), result.Checks);
    }

    [Fact]
    public async Task Level14_CopiedInsteadOfInherited_IsRejected()
    {
        var level = Find("14-inheritance");
        var copied = Dragon(
            header: "class Dragon",
            baseCall: "",
            extraMembers: "    public string Name { get; }\n    public int Health { get; }\n\n    public string Describe()\n    {\n        return Name + \" (\" + Health + \")\";\n    }\n")
            .Replace("this.fire = fire;", "Name = name;\n        Health = health;\n        this.fire = fire;", StringComparison.Ordinal);

        var result = Assert.IsType<ChecksFailed>(await Run(level, copied));

        Assert.Contains(new CheckOutcome("new Dragon(\"Smaug\", 50, 7) is Creature", "true", "false"), result.Checks);
        Assert.Contains(new CheckOutcome("typeof(Dragon).GetMethod(\"Describe\").DeclaringType", "Creature", "Dragon"), result.Checks);
        Assert.Contains(new CheckOutcome("new Dragon(\"Smaug\", 50, 7).Describe()", "\"Smaug (50)\"", "not a Creature"), result.Checks);
    }

    [Theory]
    [InlineData("public new string Describe() { return Name + \" (\" + Health + \")\"; }", false)]
    [InlineData("public override string Describe() { return Name + \" (\" + Health + \")\"; }", true)]
    public async Task Level14_DescribeDeclaredAgainInDragon_IsRejected(string member, bool virtualInCreature)
    {
        var level = Find("14-inheritance");
        var creature = virtualInCreature
            ? CreatureClass.Replace("public string Describe", "public virtual string Describe", StringComparison.Ordinal)
            : CreatureClass;

        var result = Assert.IsType<ChecksFailed>(await Run(level, Dragon(creature: creature, extraMembers: $"    {member}\n")));

        Assert.Contains(new CheckOutcome("typeof(Dragon).GetMethod(\"Describe\").DeclaringType", "Creature", "Dragon"), result.Checks);
    }

    [Fact]
    public async Task Level14_BaseCallWithWrongHealth_IsRejected()
    {
        var level = Find("14-inheritance");

        var result = Assert.IsType<ChecksFailed>(await Run(level, Dragon(baseCall: " : base(name, 0)")));

        Assert.Contains(new CheckOutcome("new Dragon(\"Smaug\", 50, 7).Describe()", "\"Smaug (50)\"", "\"Smaug (0)\""), result.Checks);
        Assert.Contains(new CheckOutcome("new Dragon(\"Ember\", 30, 4).Health", "30", "0"), result.Checks);
    }

    [Fact]
    public async Task Level14_MissingBaseCall_Explains()
    {
        var level = Find("14-inheritance");

        var result = Assert.IsType<CompilationFailed>(await Run(level, Dragon(baseCall: "")));

        Assert.NotEmpty(result.Errors);
        Assert.All(result.Errors, error =>
        {
            Assert.Equal("Falta passar \"name\" ao construtor de \"Creature\": usa : base(...) no construtor de \"Dragon\".", error.Explanation!.Pt);
            Assert.Equal("\"name\" must be passed to the constructor of \"Creature\": use : base(...) in the constructor of \"Dragon\".", error.Explanation.En);
        });
    }

    [Fact]
    public async Task Level14_NoColonCreature_ShowsThatTheDragonIsNotACreature()
    {
        var level = Find("14-inheritance");

        var result = Assert.IsType<ChecksFailed>(await Run(level, Dragon(header: "class Dragon", baseCall: "")));

        Assert.Contains(new CheckOutcome("new Dragon(\"Smaug\", 50, 7) is Creature", "true", "false"), result.Checks);
        Assert.Contains(new CheckOutcome("new Dragon(\"Smaug\", 50, 7).Describe()", "\"Smaug (50)\"", "not a Creature"), result.Checks);
    }

    [Fact]
    public async Task Level14_BaseCallWithoutColonCreature_Explains()
    {
        var level = Find("14-inheritance");

        var result = Assert.IsType<CompilationFailed>(await Run(level, Dragon(header: "class Dragon")));

        Assert.NotEmpty(result.Errors);
        Assert.All(result.Errors, error =>
        {
            Assert.Equal("\"Dragon\" ainda não herda de nenhuma classe, por isso base(...) não tem para onde ir: acrescenta \": ClasseBase\" depois do nome.", error.Explanation!.Pt);
            Assert.Equal("\"Dragon\" doesn't inherit from any class yet, so base(...) has nowhere to go: add \": BaseClass\" after its name.", error.Explanation.En);
        });
    }

    [Fact]
    public async Task Level14_DragonConstructorNotPublic_Explains()
    {
        var level = Find("14-inheritance");

        var result = Assert.IsType<CompilationFailed>(await Run(level, Dragon().Replace("public Dragon(", "Dragon(", StringComparison.Ordinal)));

        Assert.NotEmpty(result.Errors);
        Assert.All(result.Errors, error => Assert.Equal("O construtor de \"Dragon\" não é public, por isso new não o pode usar fora da classe. Põe public antes de Dragon(...).", error.Explanation!.Pt));
    }

    [Fact]
    public async Task Level14_CreatureConstructorNotPublic_Explains()
    {
        var level = Find("14-inheritance");
        var creature = CreatureClass.Replace("public Creature(", "Creature(", StringComparison.Ordinal);

        var result = Assert.IsType<CompilationFailed>(await Run(level, Dragon(creature: creature)));

        Assert.NotEmpty(result.Errors);
        Assert.All(result.Errors, error => Assert.Equal("O construtor de \"Creature\" não é public, por isso new não o pode usar fora da classe. Põe public antes de Creature(...).", error.Explanation!.Pt));
    }

    [Fact]
    public async Task Level14_StaticFire_IsRejected()
    {
        var level = Find("14-inheritance");

        var result = Assert.IsType<ChecksFailed>(await Run(level, Dragon().Replace("private int fire;", "private static int fire;", StringComparison.Ordinal).Replace("this.fire", "Dragon.fire", StringComparison.Ordinal)));

        Assert.Contains(new CheckOutcome("new Dragon(\"Smaug\", 50, 7).Breathe()", "14", "0"), result.Checks);
    }

    [Fact]
    public async Task Level14_BreatheLeftToCreature_IsRejected()
    {
        var level = Find("14-inheritance");
        var creature = CreatureClass.Replace("    public string Describe", "    public int Breathe()\n    {\n        return 14;\n    }\n\n    public string Describe", StringComparison.Ordinal);
        var withoutOwnBreathe = Dragon(creature: creature).Replace("    public int Breathe()\n    {\n        return fire * 2;\n    }", "", StringComparison.Ordinal);

        var result = Assert.IsType<ChecksFailed>(await Run(level, withoutOwnBreathe));

        Assert.Contains(new CheckOutcome("typeof(Dragon).GetMethod(\"Breathe\").DeclaringType", "Dragon", "Creature"), result.Checks);
    }

    [Fact]
    public async Task Level14_NameHiddenInDragon_IsReportedNotThrown()
    {
        var level = Find("14-inheritance");

        var result = Assert.IsType<ChecksFailed>(await Run(level, Dragon(extraMembers: "    public new int Name { get; }\n")));

        Assert.Contains(new CheckOutcome("new Dragon(\"Smaug\", 50, 7).Name", "\"Smaug\"", "Name is declared twice"), result.Checks);
    }

    [Fact]
    public async Task Level14_CreatureAsStruct_IsReportedByAShapeCheck()
    {
        var level = Find("14-inheritance");
        var structCreature = CreatureClass.Replace("class Creature", "struct Creature", StringComparison.Ordinal);

        var result = Assert.IsType<ChecksFailed>(await Run(level, Dragon(creature: structCreature, header: "class Dragon", baseCall: "")));

        Assert.Contains(new CheckOutcome("typeof(Creature)", "class", "struct"), result.Checks);
    }

    private static string Creatures(
        string creatureSpeak = "public virtual string Speak() { return \"...\"; }",
        string catHeader = "class Cat : Creature",
        string catSpeak = "public override string Speak() { return \"Meow\"; }",
        string owlHeader = "class Owl : Creature",
        string owlSpeak = "public override string Speak() { return \"Hoot\"; }") =>
        $"class Creature\n{{\n    {creatureSpeak}\n}}\n\n{catHeader}\n{{\n    {catSpeak}\n}}\n\n{owlHeader}\n{{\n    {owlSpeak}\n}}";

    [Fact]
    public async Task Level15_Solution_RunsTheElevenChoirChecksWithinTheStarLimit()
    {
        var level = Find("15-polymorphism");

        var result = Assert.IsType<Passed>(await Run(level, level.Solution));

        Assert.Equal(
            [
                "typeof(Creature)",
                "typeof(Cat)",
                "typeof(Owl)",
                "typeof(Cat).BaseType",
                "typeof(Owl).BaseType",
                "creatures[0].Speak()",
                "creatures[1].Speak()",
                "creatures[2].Speak()",
                "Creature.Speak",
                "Cat.Speak",
                "Owl.Speak",
            ],
            result.Checks.Select(check => check.Case));
        Assert.Equal(["class", "class", "class", "Creature", "Creature", "\"...\"", "\"Meow\"", "\"Hoot\"", "virtual", "override", "override"], result.Checks.Select(check => check.Expected));
        Assert.Equal(3, level.MaxStatementsForThreeStars);
        Assert.True(result.StatementCount <= level.MaxStatementsForThreeStars);
    }

    [Theory]
    [InlineData("public new string Speak() { return \"Meow\"; }")]
    [InlineData("public string Speak() { return \"Meow\"; }")]
    public async Task Level15_HidingInsteadOfOverride_ShowsWhy(string catSpeak)
    {
        var level = Find("15-polymorphism");

        var result = Assert.IsType<ChecksFailed>(await Run(level, Creatures(catSpeak: catSpeak)));

        Assert.Contains(new CheckOutcome("Cat.Speak", "override", "hides (missing override)"), result.Checks);
        Assert.Contains(new CheckOutcome("creatures[1].Speak()", "\"Meow\"", "\"...\""), result.Checks);
        Assert.Contains(new CheckOutcome("Owl.Speak", "override", "override"), result.Checks);
    }

    [Fact]
    public async Task Level15_NewVirtualInsteadOfOverride_IsStillHiding()
    {
        var level = Find("15-polymorphism");

        var result = Assert.IsType<ChecksFailed>(await Run(level, Creatures(owlSpeak: "public new virtual string Speak() { return \"Hoot\"; }")));

        Assert.Contains(new CheckOutcome("Owl.Speak", "override", "hides (missing override)"), result.Checks);
    }

    [Fact]
    public async Task Level15_SpeakNotVirtual_IsReported()
    {
        var level = Find("15-polymorphism");

        var result = Assert.IsType<ChecksFailed>(await Run(level, Creatures(
            creatureSpeak: "public string Speak() { return \"...\"; }",
            catSpeak: "public new string Speak() { return \"Meow\"; }",
            owlSpeak: "public new string Speak() { return \"Hoot\"; }")));

        Assert.Contains(new CheckOutcome("Creature.Speak", "virtual", "not virtual"), result.Checks);
    }

    [Fact]
    public async Task Level15_OverrideWithoutVirtual_Explains()
    {
        var level = Find("15-polymorphism");

        var result = Assert.IsType<CompilationFailed>(await Run(level, Creatures(creatureSpeak: "public string Speak() { return \"...\"; }")));

        Assert.NotEmpty(result.Errors);
        Assert.All(result.Errors, error =>
        {
            Assert.Equal("\"Speak\" in the base class is neither virtual nor abstract, so it can't be overridden.", error.Explanation!.En);
            Assert.Equal("\"Speak\" na classe base não é virtual nem abstract, por isso não se pode fazer override.", error.Explanation.Pt);
        });
    }

    [Theory]
    [InlineData("override string Speak() { return \"Meow\"; }")]
    [InlineData("protected override string Speak() { return \"Meow\"; }")]
    public async Task Level15_OverrideWithoutPublic_Explains(string catSpeak)
    {
        var level = Find("15-polymorphism");

        var result = Assert.IsType<CompilationFailed>(await Run(level, Creatures(catSpeak: catSpeak)));

        var error = Assert.Single(result.Errors);
        Assert.Equal(8, error.Line);
        Assert.Contains("public", error.Explanation!.En, StringComparison.Ordinal);
        Assert.DoesNotContain("inherits", error.Explanation.En, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Level15_VirtualWithoutPublic_Explains()
    {
        var level = Find("15-polymorphism");

        var result = Assert.IsType<CompilationFailed>(await Run(level, Creatures(creatureSpeak: "virtual string Speak() { return \"...\"; }")));

        var error = Assert.Single(result.Errors);
        Assert.Equal(3, error.Line);
        Assert.Equal("\"Speak\" is virtual, abstract or override, so it must be public.", error.Explanation!.En);
    }

    // Accepted: the base field plus base.Speak() is real overriding (each class still has its own override), it only
    // costs the third star because the solution grows past the limit.
    [Fact]
    public async Task Level15_BaseSpeakWithAProtectedField_PassesWithoutThreeStars()
    {
        var level = Find("15-polymorphism");
        const string code = """
            class Creature
            {
                protected string sound = "...";

                public virtual string Speak()
                {
                    return sound;
                }
            }

            class Cat : Creature
            {
                public Cat()
                {
                    sound = "Meow";
                }

                public override string Speak()
                {
                    return base.Speak();
                }
            }

            class Owl : Creature
            {
                public Owl()
                {
                    sound = "Hoot";
                }

                public override string Speak()
                {
                    return base.Speak();
                }
            }
            """;

        var result = Assert.IsType<Passed>(await Run(level, code));

        Assert.True(result.StatementCount > level.MaxStatementsForThreeStars);
    }

    [Fact]
    public async Task Level15_OverrideOfAMissingMethod_Explains()
    {
        var level = Find("15-polymorphism");

        var result = Assert.IsType<CompilationFailed>(await Run(level, Creatures(creatureSpeak: "public virtual string Talk() { return \"...\"; }")));

        Assert.NotEmpty(result.Errors);
        Assert.All(result.Errors, error => Assert.NotNull(error.Explanation));
    }

    [Fact]
    public async Task Level15_CatAndOwlNotDerivingFromCreature_AreToldSo()
    {
        var level = Find("15-polymorphism");
        var notDeriving = Creatures(catHeader: "class Cat", owlHeader: "class Owl")
            .Replace("override ", "", StringComparison.Ordinal);

        var result = Assert.IsType<ChecksFailed>(await Run(level, notDeriving));

        Assert.Contains(new CheckOutcome("typeof(Cat).BaseType", "Creature", "Object"), result.Checks);
        Assert.Contains(new CheckOutcome("creatures[1].Speak()", "\"Meow\"", "not a Creature"), result.Checks);
        Assert.Contains(new CheckOutcome("creatures[2].Speak()", "\"Hoot\"", "not a Creature"), result.Checks);
        Assert.Contains(new CheckOutcome("Cat.Speak", "override", "not a Creature"), result.Checks);
        Assert.Contains(new CheckOutcome("Owl.Speak", "override", "not a Creature"), result.Checks);
    }

    [Fact]
    public async Task Level15_TypeSwitchInsideCreature_IsRejected()
    {
        var level = Find("15-polymorphism");
        var typeSwitch = Creatures(
            creatureSpeak: "public virtual string Speak() { return this is Cat ? \"Meow\" : this is Owl ? \"Hoot\" : \"...\"; }",
            catSpeak: "",
            owlSpeak: "");

        var result = Assert.IsType<ChecksFailed>(await Run(level, typeSwitch));

        Assert.Contains(new CheckOutcome("creatures[1].Speak()", "\"Meow\"", "\"Meow\""), result.Checks);
        Assert.Contains(new CheckOutcome("Cat.Speak", "override", "inherited (missing override)"), result.Checks);
        Assert.Contains(new CheckOutcome("Owl.Speak", "override", "inherited (missing override)"), result.Checks);
    }

    [Fact]
    public async Task Level15_WrongOverrideText_ReportsExpectedAndObtained()
    {
        var level = Find("15-polymorphism");

        var result = Assert.IsType<ChecksFailed>(await Run(level, Creatures(owlSpeak: "public override string Speak() { return \"Woof\"; }")));

        Assert.Contains(new CheckOutcome("creatures[2].Speak()", "\"Hoot\"", "\"Woof\""), result.Checks);
    }

    [Fact]
    public async Task Level15_EveryoneSharingTheBaseSpeech_IsRejected()
    {
        var level = Find("15-polymorphism");

        var result = Assert.IsType<ChecksFailed>(await Run(level, Creatures(catSpeak: "", owlSpeak: "")));

        Assert.Contains(new CheckOutcome("creatures[1].Speak()", "\"Meow\"", "\"...\""), result.Checks);
        Assert.Contains(new CheckOutcome("Cat.Speak", "override", "inherited (missing override)"), result.Checks);
    }

    private const string FlyerInterface = "interface IFlyer\n{\n    int FlySpeed();\n}";

    private const string AbstractBeast =
        "abstract class Beast\n{\n    public abstract string Sound();\n\n    public string Roar()\n    {\n        return Sound().ToUpper() + \"!\";\n    }\n}";

    private const string WyvernClass = "class Wyvern : Beast\n{\n    public override string Sound()\n    {\n        return \"growl\";\n    }\n}";

    private static string Griffins(
        string flyer = FlyerInterface,
        string beast = AbstractBeast,
        string griffin = "class Griffin : Beast, IFlyer\n{\n    public override string Sound()\n    {\n        return \"screech\";\n    }\n\n    public int FlySpeed()\n    {\n        return 30;\n    }\n}",
        string wyvern = WyvernClass) =>
        $"{flyer}\n\n{beast}\n\n{griffin}\n\n{wyvern}";

    private static string GriffinWith(string header = "class Griffin : Beast, IFlyer", string sound = "public override string Sound() { return \"screech\"; }", string speed = "public int FlySpeed() { return 30; }") =>
        $"{header}\n{{\n    {sound}\n\n    {speed}\n}}";

    [Fact]
    public async Task Level16_Solution_RunsTheMenagerieChecksWithinTheStarLimit()
    {
        var level = Find("16-interfaces");

        var result = Assert.IsType<Passed>(await Run(level, level.Solution));

        Assert.Equal(
            [
                "typeof(Beast)",
                "typeof(IFlyer)",
                "typeof(Griffin)",
                "typeof(Griffin).BaseType",
                "typeof(Wyvern).BaseType",
                "new Griffin() is IFlyer",
                "new Wyvern() is IFlyer",
                "Beast.Sound",
                "IFlyer.FlySpeed",
                "IFlyer.FlySpeed implemented in",
                "typeof(Griffin).GetMethod(\"Roar\").DeclaringType",
                "typeof(Wyvern).GetMethod(\"Roar\").DeclaringType",
                "new Griffin().Sound()",
                "new Griffin().Roar()",
                "new Wyvern().Roar()",
                "((IFlyer)new Griffin()).FlySpeed()",
            ],
            result.Checks.Select(check => check.Case));
        Assert.Equal(
            ["abstract class", "interface", "class", "Beast", "Beast", "true", "false", "abstract", "abstract", "Griffin", "Beast", "Beast", "\"screech\"", "\"SCREECH!\"", "\"GROWL!\"", "30"],
            result.Checks.Select(check => check.Expected));
        Assert.Equal(4, level.MaxStatementsForThreeStars);
        Assert.True(result.StatementCount <= level.MaxStatementsForThreeStars);
    }

    [Fact]
    public async Task Level16_ProtectedSound_Passes()
    {
        var level = Find("16-interfaces");
        var code = Griffins(
            beast: AbstractBeast.Replace("public abstract", "protected abstract", StringComparison.Ordinal),
            griffin: GriffinWith(sound: "protected override string Sound() { return \"screech\"; }"),
            wyvern: WyvernClass.Replace("public override", "protected override", StringComparison.Ordinal));

        Assert.IsType<Passed>(await Run(level, code));
    }

    [Fact]
    public async Task Level16_InterfaceMethodWithBody_IsRejected()
    {
        var level = Find("16-interfaces");
        var withBody = "interface IFlyer\n{\n    int FlySpeed() => 30;\n}";

        var result = Assert.IsType<ChecksFailed>(await Run(level, Griffins(flyer: withBody, griffin: GriffinWith(speed: ""))));

        Assert.Contains(new CheckOutcome("IFlyer.FlySpeed", "abstract", "not abstract"), result.Checks);
        Assert.Contains(new CheckOutcome("IFlyer.FlySpeed implemented in", "Griffin", "IFlyer"), result.Checks);
    }

    [Fact]
    public async Task Level16_BeastImplementsIFlyer_IsRejected()
    {
        var level = Find("16-interfaces");
        var flyingBeast = AbstractBeast.Replace("abstract class Beast", "abstract class Beast : IFlyer", StringComparison.Ordinal)
            .Replace("public string Roar", "public int FlySpeed() { return 30; }\n\n    public string Roar", StringComparison.Ordinal);

        var result = Assert.IsType<ChecksFailed>(await Run(level, Griffins(beast: flyingBeast, griffin: GriffinWith(header: "class Griffin : Beast", speed: ""))));

        Assert.Contains(new CheckOutcome("IFlyer.FlySpeed implemented in", "Griffin", "Beast"), result.Checks);
        Assert.Contains(new CheckOutcome("new Wyvern() is IFlyer", "false", "true"), result.Checks);
    }

    [Fact]
    public async Task Level16_WyvernAlsoFlying_IsRejected()
    {
        var level = Find("16-interfaces");
        var flyingWyvern = WyvernClass.Replace("Wyvern : Beast", "Wyvern : Beast, IFlyer", StringComparison.Ordinal)
            .Replace("\n}", "\n\n    public int FlySpeed() { return 5; }\n}", StringComparison.Ordinal);

        var result = Assert.IsType<ChecksFailed>(await Run(level, Griffins(wyvern: flyingWyvern)));

        Assert.Contains(new CheckOutcome("new Wyvern() is IFlyer", "false", "true"), result.Checks);
    }

    [Fact]
    public async Task Level16_WyvernNotABeast_IsToldSo()
    {
        var level = Find("16-interfaces");
        var loose = "class Wyvern\n{\n    public string Sound() { return \"growl\"; }\n}";

        var result = Assert.IsType<ChecksFailed>(await Run(level, Griffins(wyvern: loose)));

        Assert.Contains(new CheckOutcome("typeof(Wyvern).BaseType", "Beast", "Object"), result.Checks);
        Assert.Contains(new CheckOutcome("new Wyvern().Roar()", "\"GROWL!\"", "not a Beast"), result.Checks);
    }

    [Fact]
    public async Task Level16_RoarHardCodedInBeast_IsRejected()
    {
        var level = Find("16-interfaces");
        var hardCoded = AbstractBeast.Replace("Sound().ToUpper() + \"!\"", "\"SCREECH!\"", StringComparison.Ordinal);

        var result = Assert.IsType<ChecksFailed>(await Run(level, Griffins(beast: hardCoded)));

        Assert.Contains(new CheckOutcome("new Wyvern().Roar()", "\"GROWL!\"", "\"SCREECH!\""), result.Checks);
    }

    [Fact]
    public async Task Level16_RoarOverriddenInWyvern_IsRejected()
    {
        var level = Find("16-interfaces");
        var virtualRoar = AbstractBeast.Replace("public string Roar", "public virtual string Roar", StringComparison.Ordinal)
            .Replace("Sound().ToUpper() + \"!\"", "\"SCREECH!\"", StringComparison.Ordinal);
        var wyvern = WyvernClass.Replace("    public override string Sound()", "    public override string Roar() { return \"GROWL!\"; }\n\n    public override string Sound()", StringComparison.Ordinal);

        var result = Assert.IsType<ChecksFailed>(await Run(level, Griffins(beast: virtualRoar, wyvern: wyvern)));

        Assert.Contains(new CheckOutcome("typeof(Wyvern).GetMethod(\"Roar\").DeclaringType", "Beast", "Wyvern"), result.Checks);
        Assert.Contains(new CheckOutcome("new Wyvern().Roar()", "\"GROWL!\"", "\"GROWL!\""), result.Checks);
    }

    [Fact]
    public async Task Level16_RoarWithAStaticField_IsRejected()
    {
        var level = Find("16-interfaces");
        var shared = AbstractBeast.Replace("    public abstract string Sound();", "    public static string Last = \"SCREECH!\";\n\n    public abstract string Sound();", StringComparison.Ordinal)
            .Replace("return Sound().ToUpper() + \"!\";", "return Last;", StringComparison.Ordinal);

        var result = Assert.IsType<ChecksFailed>(await Run(level, Griffins(beast: shared)));

        Assert.Contains(new CheckOutcome("new Wyvern().Roar()", "\"GROWL!\"", "\"SCREECH!\""), result.Checks);
    }

    // Accepted as a residual: a type switch inside Roar passes (Sound is still overridden by each beast), the same way
    // Level 15 accepts a base.Speak() variant; telling it apart would need a third beast.
    [Fact]
    public async Task Level16_RoarWithATypeSwitch_IsAccepted()
    {
        var level = Find("16-interfaces");
        var typeSwitch = AbstractBeast.Replace("Sound().ToUpper() + \"!\"", "this is Griffin ? \"SCREECH!\" : \"GROWL!\"", StringComparison.Ordinal);

        Assert.IsType<Passed>(await Run(level, Griffins(beast: typeSwitch)));
    }

    [Fact]
    public async Task Level16_InterfaceListedBeforeTheBaseClass_Explains()
    {
        var level = Find("16-interfaces");

        var result = Assert.IsType<CompilationFailed>(await Run(level, Griffins(griffin: GriffinWith(header: "class Griffin : IFlyer, Beast"))));

        var error = Assert.Single(result.Errors);
        Assert.Equal("The base class comes first, then the interfaces: write \": Beast, IFlyer\".", error.Explanation!.En);
        Assert.Equal("A classe base vem primeiro e só depois as interfaces: escreve \": Beast, IFlyer\".", error.Explanation.Pt);
        Assert.Equal(16, error.Line);
    }

    [Fact]
    public async Task Level16_ConcreteBeast_IsRejected()
    {
        var level = Find("16-interfaces");
        var concrete = AbstractBeast.Replace("abstract class", "class", StringComparison.Ordinal)
            .Replace("public abstract string Sound();", "public virtual string Sound() { return \"\"; }", StringComparison.Ordinal);

        var result = Assert.IsType<ChecksFailed>(await Run(level, Griffins(beast: concrete, griffin: GriffinWith(sound: "public override string Sound() { return \"screech\"; }"))));

        Assert.Contains(new CheckOutcome("typeof(Beast)", "abstract class", "class"), result.Checks);
        Assert.Contains(new CheckOutcome("Beast.Sound", "abstract", "virtual"), result.Checks);
    }

    [Fact]
    public async Task Level16_VirtualSoundInAnAbstractBeast_IsRejected()
    {
        var level = Find("16-interfaces");
        var virtualSound = AbstractBeast.Replace("public abstract string Sound();", "public virtual string Sound() { return \"\"; }", StringComparison.Ordinal);

        var result = Assert.IsType<ChecksFailed>(await Run(level, Griffins(beast: virtualSound)));

        Assert.Contains(new CheckOutcome("Beast.Sound", "abstract", "virtual"), result.Checks);
        Assert.Contains(new CheckOutcome("typeof(Beast)", "abstract class", "abstract class"), result.Checks);
    }

    [Fact]
    public async Task Level16_SoundWithoutAbstractAndWithoutBody_Explains()
    {
        var level = Find("16-interfaces");
        var bodiless = AbstractBeast.Replace("public abstract string Sound();", "public string Sound();", StringComparison.Ordinal);

        var result = Assert.IsType<CompilationFailed>(await Run(level, Griffins(beast: bodiless)));

        Assert.All(result.Errors, error => Assert.NotNull(error.Explanation));
    }

    [Fact]
    public async Task Level16_AbstractMemberInANonAbstractClass_Explains()
    {
        var level = Find("16-interfaces");
        var notAbstract = AbstractBeast.Replace("abstract class", "class", StringComparison.Ordinal);

        var result = Assert.IsType<CompilationFailed>(await Run(level, Griffins(beast: notAbstract)));

        var error = Assert.Single(result.Errors);
        Assert.Equal(8, error.Line);
        Assert.Contains("abstract", error.Explanation!.En, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Level16_AbstractSoundWithoutPublic_Explains()
    {
        var level = Find("16-interfaces");
        var hidden = AbstractBeast.Replace("public abstract string Sound();", "abstract string Sound();", StringComparison.Ordinal);

        var result = Assert.IsType<CompilationFailed>(await Run(level, Griffins(beast: hidden)));

        Assert.NotEmpty(result.Errors);
        Assert.All(result.Errors, error => Assert.Equal("\"Sound\" is virtual, abstract or override, so it must be public.", error.Explanation!.En));
        Assert.Equal(8, Assert.Single(result.Errors).Line);
    }

    [Theory]
    [InlineData("abstract class IFlyer\n{\n    public abstract int FlySpeed();\n}", "class Griffin : Beast")]
    [InlineData("class IFlyer\n{\n    public int FlySpeed() { return 30; }\n}", "class Griffin : Beast")]
    public async Task Level16_FlyerAsAClass_IsRejected(string flyer, string header)
    {
        var level = Find("16-interfaces");

        var result = Assert.IsType<ChecksFailed>(await Run(level, Griffins(flyer: flyer, griffin: GriffinWith(header: header, speed: "public int FlySpeed() { return 30; }"))));

        Assert.Single(result.Checks, check => check.Case == "typeof(IFlyer)" && check.Expected == "interface" && check.Actual != "interface");
        Assert.Contains(new CheckOutcome("((IFlyer)new Griffin()).FlySpeed()", "30", "not an IFlyer"), result.Checks);
    }

    [Fact]
    public async Task Level16_FlyerAsAClassListedAsBase_Explains()
    {
        var level = Find("16-interfaces");
        var result = Assert.IsType<CompilationFailed>(await Run(level, Griffins(flyer: "abstract class IFlyer\n{\n    public abstract int FlySpeed();\n}")));

        Assert.Equal("A class inherits from a single base, and \"IFlyer\" is a class: to list it after the base, \"IFlyer\" must be an interface.", Assert.Single(result.Errors).Explanation!.En);
    }

    [Fact]
    public async Task Level16_GriffinNotImplementingTheInterface_IsToldSo()
    {
        var level = Find("16-interfaces");

        var result = Assert.IsType<ChecksFailed>(await Run(level, Griffins(griffin: GriffinWith(header: "class Griffin : Beast"))));

        Assert.Contains(new CheckOutcome("new Griffin() is IFlyer", "true", "false"), result.Checks);
        Assert.Contains(new CheckOutcome("((IFlyer)new Griffin()).FlySpeed()", "30", "not an IFlyer"), result.Checks);
    }

    [Fact]
    public async Task Level16_RoarOverriddenInGriffin_IsRejected()
    {
        var level = Find("16-interfaces");
        var virtualRoar = AbstractBeast.Replace("public string Roar", "public virtual string Roar", StringComparison.Ordinal);
        var griffin = GriffinWith(sound: "public override string Sound() { return \"screech\"; }\n\n    public override string Roar() { return \"SCREECH!\"; }");

        var result = Assert.IsType<ChecksFailed>(await Run(level, Griffins(beast: virtualRoar, griffin: griffin)));

        Assert.Contains(new CheckOutcome("typeof(Griffin).GetMethod(\"Roar\").DeclaringType", "Beast", "Griffin"), result.Checks);
        Assert.Contains(new CheckOutcome("new Griffin().Roar()", "\"SCREECH!\"", "\"SCREECH!\""), result.Checks);
    }

    [Fact]
    public async Task Level16_RoarHiddenInGriffin_IsRejected()
    {
        var level = Find("16-interfaces");
        var griffin = GriffinWith(sound: "public override string Sound() { return \"screech\"; }\n\n    public new string Roar() { return \"SCREECH!\"; }");

        var result = Assert.IsType<ChecksFailed>(await Run(level, Griffins(griffin: griffin)));

        Assert.Contains(new CheckOutcome("typeof(Griffin).GetMethod(\"Roar\").DeclaringType", "Beast", "Griffin"), result.Checks);
    }

    [Fact]
    public async Task Level16_RoarMissing_IsReportedNotThrown()
    {
        var level = Find("16-interfaces");
        var noRoar = "abstract class Beast\n{\n    public abstract string Sound();\n}";

        var result = Assert.IsType<ChecksFailed>(await Run(level, Griffins(beast: noRoar)));

        Assert.Contains(new CheckOutcome("new Griffin().Roar()", "\"SCREECH!\"", "no public Roar()"), result.Checks);
        Assert.Contains(new CheckOutcome("typeof(Griffin).GetMethod(\"Roar\").DeclaringType", "Beast", "no public Roar()"), result.Checks);
    }

    [Fact]
    public async Task Level16_RoarNotUsingSound_ReportsExpectedAndObtained()
    {
        var level = Find("16-interfaces");
        var lower = AbstractBeast.Replace("Sound().ToUpper() + \"!\"", "Sound() + \"!\"", StringComparison.Ordinal);

        var result = Assert.IsType<ChecksFailed>(await Run(level, Griffins(beast: lower)));

        Assert.Contains(new CheckOutcome("new Griffin().Roar()", "\"SCREECH!\"", "\"screech!\""), result.Checks);
    }

    [Fact]
    public async Task Level16_WrongFlySpeed_ReportsExpectedAndObtained()
    {
        var level = Find("16-interfaces");

        var result = Assert.IsType<ChecksFailed>(await Run(level, Griffins(griffin: GriffinWith(speed: "public int FlySpeed() { return 31; }"))));

        Assert.Contains(new CheckOutcome("((IFlyer)new Griffin()).FlySpeed()", "30", "31"), result.Checks);
    }

    [Fact]
    public async Task Level16_GriffinAsAStruct_IsRejected()
    {
        var level = Find("16-interfaces");
        var griffin = "struct Griffin : IFlyer\n{\n    public string Sound() { return \"screech\"; }\n\n    public int FlySpeed() { return 30; }\n}";

        var result = Assert.IsType<ChecksFailed>(await Run(level, Griffins(griffin: griffin)));

        Assert.Contains(new CheckOutcome("typeof(Griffin)", "class", "struct"), result.Checks);
        Assert.Contains(new CheckOutcome("new Griffin().Roar()", "\"SCREECH!\"", "not a Beast"), result.Checks);
    }

    [Fact]
    public async Task Level16_MissingImplementation_Explains()
    {
        var level = Find("16-interfaces");

        var noSound = Assert.IsType<CompilationFailed>(await Run(level, Griffins(griffin: GriffinWith(sound: ""))));
        var noSpeed = Assert.IsType<CompilationFailed>(await Run(level, Griffins(griffin: GriffinWith(speed: ""))));

        Assert.Equal("\"Griffin\" doesn't implement \"Sound\" yet (required by \"Beast\").", Assert.Single(noSound.Errors).Explanation!.En);
        Assert.Equal("\"Griffin\" doesn't implement \"FlySpeed\" yet (required by \"IFlyer\").", Assert.Single(noSpeed.Errors).Explanation!.En);
    }

    [Fact]
    public async Task Level16_InterfaceMethodWithoutPublic_Explains()
    {
        var level = Find("16-interfaces");

        var result = Assert.IsType<CompilationFailed>(await Run(level, Griffins(griffin: GriffinWith(speed: "int FlySpeed() { return 30; }"))));

        var error = Assert.Single(result.Errors);
        Assert.Equal("\"FlySpeed\" comes from an interface, so it must be public.", error.Explanation!.En);
        Assert.Equal("\"FlySpeed\" vem de uma interface, por isso tem de ser public.", error.Explanation.Pt);
        Assert.Equal(16, error.Line);
    }

    [Fact]
    public async Task Level16_NewAbstract_Explains()
    {
        var level = Find("16-interfaces");
        var abstractGriffin = GriffinWith(header: "abstract class Griffin : Beast, IFlyer");

        var result = Assert.IsType<CompilationFailed>(await Run(level, Griffins(griffin: abstractGriffin)));

        var error = Assert.Single(result.Errors);
        Assert.Equal("You can't use new on \"Griffin\": it is abstract (or an interface).", error.Explanation!.En);
    }


    private static string RuneMathWith(string total, string strongest) =>
        $"static class RuneMath\n{{\n    public static int Total(Rune[] runes)\n    {{\n        {total}\n    }}\n\n    public static Element Strongest(Rune[] runes)\n    {{\n        {strongest}\n    }}\n}}";

    private const string EnumAndStruct =
        "enum Element { Fire, Water, Earth }\n\nstruct Rune\n{\n    public Element Element;\n    public int Power;\n}\n\n";

    private const string SumRunes = "int total = 0; foreach (Rune rune in runes) { total += rune.Power; } return total;";

    private const string PickStrongest =
        "Rune best = runes[0]; foreach (Rune rune in runes) { if (rune.Power > best.Power) { best = rune; } } return best.Element;";

    [Fact]
    public async Task Level17_Solution_RunsTheFourteenRuneChecksWithinTheStarLimit()
    {
        var level = Find("17-static-enum-struct");

        var result = Assert.IsType<Passed>(await Run(level, level.Solution));

        Assert.Equal(14, result.Checks.Count);
        Assert.Equal(
            ["enum", "struct", "Element", "static class", "1", "10", "4", "20", "0", "Element.Water", "Element.Fire", "Element.Earth", "Element.Fire", "Element.Water"],
            result.Checks.Select(check => check.Expected));
        Assert.Equal(9, level.MaxStatementsForThreeStars);
        Assert.True(result.StatementCount <= level.MaxStatementsForThreeStars);
    }

    [Fact]
    public async Task Level17_RuneAsClass_IsRejected()
    {
        var level = Find("17-static-enum-struct");

        var result = Assert.IsType<ChecksFailed>(await Run(level, level.Solution.Replace("struct Rune", "class Rune")));

        Assert.Contains(new CheckOutcome("typeof(Rune)", "struct", "class"), result.Checks);
        Assert.Contains(new CheckOutcome("var a = new Rune { Power = 1 }; var b = a; b.Power = 9; a.Power", "1", "9"), result.Checks);
    }

    [Fact]
    public async Task Level17_RuneMathNotStatic_IsRejected()
    {
        var level = Find("17-static-enum-struct");
        var code = level.Solution.Replace("static class RuneMath", "class RuneMath").Replace("public static ", "public ");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome("typeof(RuneMath)", "static class", "class"), result.Checks);
        Assert.Contains(new CheckOutcome("RuneMath.Total([Earth 4])", "4", "Total is not static"), result.Checks);
    }

    [Fact]
    public async Task Level17_StrongestReturningAFixedElement_IsRejected()
    {
        var level = Find("17-static-enum-struct");
        var code = EnumAndStruct + RuneMathWith(SumRunes, "return Element.Water;");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome("RuneMath.Strongest([Fire 7, Water 2, Earth 4])", "Element.Fire", "Element.Water"), result.Checks);
        Assert.Contains(new CheckOutcome("RuneMath.Strongest([Fire 1, Earth 9, Water 4])", "Element.Earth", "Element.Water"), result.Checks);
    }

    [Fact]
    public async Task Level17_TotalIgnoringTheInput_IsRejected()
    {
        var level = Find("17-static-enum-struct");
        var code = EnumAndStruct + RuneMathWith("return 10;", PickStrongest);

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome("RuneMath.Total([Earth 4])", "4", "10"), result.Checks);
        Assert.Contains(new CheckOutcome("RuneMath.Total([])", "0", "10"), result.Checks);
    }

    [Fact]
    public async Task Level17_TieGoingToTheLastRune_IsRejected()
    {
        var level = Find("17-static-enum-struct");
        var code = EnumAndStruct + RuneMathWith(SumRunes, PickStrongest.Replace(">", ">="));

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome("RuneMath.Strongest([Earth 1, Fire 8, Water 8])", "Element.Fire", "Element.Water"), result.Checks);
    }

    [Fact]
    public async Task Level17_StaticMethodCalledThroughAnObject_Explains()
    {
        var level = Find("17-static-enum-struct");
        var code = level.Solution.Replace("public int Power;", "public int Power;\n    public static int Twice(int n) { return n * 2; }")
            .Replace("return best.Element;", "int unused = best.Twice(1);\n        return best.Element;");

        var result = Assert.IsType<CompilationFailed>(await Run(level, code));

        var error = Assert.Single(result.Errors);
        Assert.Equal("\"Twice\" é static: usa-o pelo nome da classe (\"Rune.Twice\") e não por um objeto, ou tira o static.", error.Explanation!.Pt);
        Assert.NotNull(error.Line);
    }

    [Fact]
    public async Task Level17_InstanceMethodInTheStaticClass_Explains()
    {
        var level = Find("17-static-enum-struct");

        var result = Assert.IsType<CompilationFailed>(await Run(level, level.Solution.Replace("public static int Total", "public int Total")));

        var error = Assert.Single(result.Errors);
        Assert.Equal("\"Total\" está numa classe static, por isso também tem de ser static.", error.Explanation!.Pt);
        Assert.NotNull(error.Line);
    }


    private const string EnumElement = "enum Element\n{\n    Fire,\n    Water,\n    Earth,\n}";

    // The checkout may have CRLF line endings (git autocrlf), so a multi-line pattern needs the text normalised first.
    private static string SolutionWithElement(Level level, string newline, string element) =>
        level.Solution.ReplaceLineEndings(newline).ReplaceLineEndings("\n").Replace(EnumElement, element, StringComparison.Ordinal);

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public async Task Level17_ElementAsAClassOfConstants_IsRejected(string newline)
    {
        var level = Find("17-static-enum-struct");
        var code = SolutionWithElement(
            level,
            newline,
            "class Element\n{\n    public static Element Fire = new Element();\n    public static Element Water = new Element();\n    public static Element Earth = new Element();\n}");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code.ReplaceLineEndings(newline)));

        Assert.Contains(new CheckOutcome("typeof(Element)", "enum", "class"), result.Checks);
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public async Task Level17_ElementAsIntConstants_IsRejected(string newline)
    {
        var level = Find("17-static-enum-struct");
        var code = SolutionWithElement(
                level,
                newline,
                "static class Element\n{\n    public const int Fire = 0;\n    public const int Water = 1;\n    public const int Earth = 2;\n}")
            .Replace("public Element Element;", "public int Element;", StringComparison.Ordinal)
            .Replace("Element Strongest", "int Strongest", StringComparison.Ordinal);

        var result = Assert.IsType<ChecksFailed>(await Run(level, code.ReplaceLineEndings(newline)));

        Assert.Contains(new CheckOutcome("typeof(Element)", "enum", "static class"), result.Checks);
        Assert.Contains(new CheckOutcome("typeof(Rune).Element", "Element", "Int32"), result.Checks);
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public async Task Level17_ElementAsStrings_IsRejected(string newline)
    {
        var level = Find("17-static-enum-struct");
        var code = SolutionWithElement(level, newline, "")
            .Replace("public Element Element;", "public string Element;", StringComparison.Ordinal)
            .Replace("Element Strongest", "string Strongest", StringComparison.Ordinal);

        var result = Assert.IsType<ChecksFailed>(await Run(level, code.ReplaceLineEndings(newline)));

        Assert.Contains(new CheckOutcome("typeof(Element)", "enum", "no Element"), result.Checks);
        Assert.Contains(new CheckOutcome("typeof(Rune).Element", "Element", "String"), result.Checks);
    }

    [Fact]
    public async Task Level17_RuneWithPropertiesInsteadOfFields_Passes()
    {
        var level = Find("17-static-enum-struct");
        var code = level.Solution
            .Replace("public Element Element;", "public Element Element { get; set; }", StringComparison.Ordinal)
            .Replace("public int Power;", "public int Power { get; set; }", StringComparison.Ordinal);

        Assert.IsType<Passed>(await Run(level, code));
    }

    [Fact]
    public async Task Level17_RuneWithoutPower_IsReported()
    {
        var level = Find("17-static-enum-struct");
        var code = $"{EnumAndStruct.Replace("public int Power;", "public int Strength;", StringComparison.Ordinal)}" +
            "static class RuneMath\n{\n    public static int Total(Rune[] runes) { return 0; }\n\n    public static Element Strongest(Rune[] runes) { return Element.Fire; }\n}";

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome("var a = new Rune { Power = 1 }; var b = a; b.Power = 9; a.Power", "1", "no public int Power"), result.Checks);
    }

    [Fact]
    public async Task Level17_PowerAsLong_IsReported()
    {
        var level = Find("17-static-enum-struct");
        var code = EnumAndStruct.Replace("public int Power;", "public long Power;", StringComparison.Ordinal) +
            "static class RuneMath\n{\n    public static int Total(Rune[] runes) { return 0; }\n\n    public static Element Strongest(Rune[] runes) { return Element.Fire; }\n}";

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome("var a = new Rune { Power = 1 }; var b = a; b.Power = 9; a.Power", "1", "no public int Power"), result.Checks);
    }

    [Fact]
    public async Task Level17_ElementComparedWithText_Explains()
    {
        var level = Find("17-static-enum-struct");
        var code = level.Solution.Replace("if (rune.Power > best.Power)", "if (rune.Element == \"Fire\")", StringComparison.Ordinal);

        var result = Assert.IsType<CompilationFailed>(await Run(level, code));

        var error = Assert.Single(result.Errors);
        Assert.Equal("\"Element\" é um enum, não um texto: compara com Element.Fire.", error.Explanation!.Pt);
        Assert.NotNull(error.Line);
    }

    [Fact]
    public async Task Level17_NewOfTheStaticClass_Explains()
    {
        var level = Find("17-static-enum-struct");
        var code = level.Solution.Replace("Rune best = runes[0];", "RuneMath unused = new RuneMath();\n        Rune best = runes[0];", StringComparison.Ordinal);

        var result = Assert.IsType<CompilationFailed>(await Run(level, code));

        Assert.Equal(
            [
                "\"RuneMath\" é static: não se cria com new; chama os seus métodos pelo nome da classe (RuneMath.Método(...)).",
                "\"RuneMath\" é static: não se declaram variáveis desse tipo; usa RuneMath.Método(...) diretamente.",
            ],
            result.Errors.Select(error => error.Explanation!.Pt).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Level13_PrivateConstructor_Explains()
    {
        var level = Find("13-constructors");

        var result = Assert.IsType<CompilationFailed>(await Run(level, Golem(constructorModifier: "")));

        var error = Assert.Single(result.Errors);
        Assert.Equal("O construtor de \"Golem\" não é public, por isso new não o pode usar fora da classe. Põe public antes de Golem(...).", error.Explanation!.Pt);
    }

    [Fact]
    public async Task Level13_StructGolem_IsToldItMustBeAClass()
    {
        var level = Find("13-constructors");

        var result = Assert.IsType<ChecksFailed>(await Run(level, level.Solution.Replace("class Golem", "struct Golem")));

        Assert.Contains(new CheckOutcome("typeof(Golem)", "class", "struct"), result.Checks);
    }

    [Fact]
    public async Task Level13_StaticName_IsRejected()
    {
        var level = Find("13-constructors");

        var result = Assert.IsType<ChecksFailed>(await Run(level, Golem(name: "public static string Name { get; private set; }")));

        Assert.Contains(new CheckOutcome("a = new Golem(\"A\", 4), b = new Golem(\"B\", 4); a.Crack(); a.Name", "\"A\"", "\"B\""), result.Checks);
    }

    [Fact]
    public async Task Level13_PublicBackingField_IsReported()
    {
        var level = Find("13-constructors");

        var result = Assert.IsType<ChecksFailed>(await Run(level, Golem(armor: "public int backing;\n    public int Armor { get => backing; private set => backing = value; }")));

        Assert.Contains(new CheckOutcome("public fields", "none", "backing"), result.Checks);
    }

    private const string FlaskClass =
        "class Flask<T>\n{\n    private T? item;\n\n    public bool IsEmpty { get; private set; } = true;\n\n    public void Put(T value)\n    {\n        item = value;\n        IsEmpty = false;\n    }\n\n    public T Take()\n    {\n        if (IsEmpty)\n        {\n            throw new InvalidOperationException(\"The flask is empty.\");\n        }\n\n        IsEmpty = true;\n        return item!;\n    }\n}\n\n";

    private const string LargerMethod =
        "public static T Larger<T>(T a, T b) where T : IComparable<T> { return a.CompareTo(b) >= 0 ? a : b; }";

    private static string Flasks(string flask = FlaskClass, string larger = LargerMethod) =>
        flask + "static class Shelf\n{\n    " + larger + "\n}";

    [Fact]
    public async Task Level18_Solution_RunsTheTwentyFiveChecksWithinTheStarLimit()
    {
        var level = Find("18-generics");

        var result = Assert.IsType<Passed>(await Run(level, level.Solution));

        Assert.Equal(25, result.Checks.Count);
        Assert.Equal(
            [
                "generic class", "T", "T", "static class", "where T : IComparable<T>",
                "true", "false", "5", "8", "true", "throws InvalidOperationException", "throws InvalidOperationException", "true",
                "\"moon\"", "\"sun\"", "false", "throws InvalidOperationException",
                "2.5", "true",
                "7", "9", "10", "\"bee\"", "\"pear\"", "1.5",
            ],
            result.Checks.Select(check => check.Expected));
        Assert.True(result.StatementCount <= level.MaxStatementsForThreeStars);
        Assert.Equal(7, level.MaxStatementsForThreeStars);
    }

    [Fact]
    public async Task Level18_FlaskOfObject_IsRejected()
    {
        var level = Find("18-generics");
        var flask = "class Flask\n{\n    private object? item;\n    public bool IsEmpty { get; private set; } = true;\n    public void Put(object value) { item = value; IsEmpty = false; }\n    public object Take() { IsEmpty = true; return item!; }\n}\n\n";

        var result = Assert.IsType<ChecksFailed>(await Run(level, Flasks(flask)));

        Assert.Contains(new CheckOutcome("typeof(Flask<>)", "generic class", "not generic"), result.Checks);
        Assert.Contains(new CheckOutcome("var f = new Flask<int>(); f.Put(5); f.Take()", "5", "Flask is not generic"), result.Checks);
    }

    [Fact]
    public async Task Level18_FlaskKeepingEverythingAsText_IsRejected()
    {
        var level = Find("18-generics");
        var code = Flasks(FlaskClass.Replace("private T? item;", "private string? item;").Replace("item = value;", "item = value?.ToString();").Replace("return item!;", "return (T)(object)item!;"));

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome("var f = new Flask<int>(); f.Put(5); f.Take()", "5", "throws InvalidCastException"), result.Checks);
        Assert.Contains(new CheckOutcome("var f = new Flask<string>(); f.Put(\"moon\"); f.Take()", "\"moon\"", "\"moon\""), result.Checks);
    }

    [Fact]
    public async Task Level18_LargerOnlyForInt_IsRejected()
    {
        var level = Find("18-generics");
        var code = Flasks(larger: "public static int Larger(int a, int b) { return a > b ? a : b; }");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome("typeof(Shelf).Larger", "where T : IComparable<T>", "Larger is not generic"), result.Checks);
        Assert.Contains(new CheckOutcome("Shelf.Larger(\"ant\", \"bee\")", "\"bee\"", "Larger is not generic"), result.Checks);
    }

    [Fact]
    public async Task Level18_LargerAlwaysReturningTheFirst_IsRejected()
    {
        var level = Find("18-generics");
        var code = Flasks(larger: "public static T Larger<T>(T a, T b) where T : IComparable<T> { return a; }");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome("Shelf.Larger(3, 7)", "7", "3"), result.Checks);
        Assert.Contains(new CheckOutcome("Shelf.Larger(\"ant\", \"bee\")", "\"bee\"", "\"ant\""), result.Checks);
    }

    [Fact]
    public async Task Level18_LargerWithTheNonGenericIComparable_IsToldTheConstraint()
    {
        var level = Find("18-generics");
        var code = Flasks(larger: "public static T Larger<T>(T a, T b) where T : IComparable { return a.CompareTo(b) >= 0 ? a : b; }");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome("typeof(Shelf).Larger", "where T : IComparable<T>", "where T : IComparable"), result.Checks);
    }

    [Fact]
    public async Task Level18_LargerWithNoConstraint_IsToldTheConstraint()
    {
        var level = Find("18-generics");
        var code = Flasks(larger: "public static T Larger<T>(T a, T b) { return a; }");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome("typeof(Shelf).Larger", "where T : IComparable<T>", "no constraint"), result.Checks);
    }

    [Fact]
    public async Task Level18_TakeOnAnEmptyFlaskReturningDefault_IsRejected()
    {
        var level = Find("18-generics");
        var code = Flasks(FlaskClass.Replace("throw new InvalidOperationException(\"The flask is empty.\");", "return default!;"));

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome("var f = new Flask<int>(); f.Take()", "throws InvalidOperationException", "0"), result.Checks);
        Assert.Contains(new CheckOutcome("var f = new Flask<string>(); f.Take()", "throws InvalidOperationException", "null"), result.Checks);
    }

    [Fact]
    public async Task Level18_TakeThatDoesNotEmptyTheFlask_IsRejected()
    {
        var level = Find("18-generics");
        var code = Flasks(FlaskClass.Replace("        IsEmpty = true;\n        return", "        return"));

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome("var f = new Flask<int>(); f.Put(5); f.Take(); f.IsEmpty", "true", "false"), result.Checks);
        Assert.Contains(new CheckOutcome("var f = new Flask<int>(); f.Put(5); f.Take(); f.Take()", "throws InvalidOperationException", "5"), result.Checks);
    }

    [Fact]
    public async Task Level18_IsEmptyWrittenAsAMethod_IsReported()
    {
        var level = Find("18-generics");
        var code = Flasks(FlaskClass
            .Replace("public bool IsEmpty { get; private set; } = true;", "private bool empty = true;\n\n    public bool IsEmpty() { return empty; }")
            .Replace("IsEmpty = ", "empty = ")
            .Replace("if (IsEmpty)", "if (empty)"));

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome("var f = new Flask<int>(); f.IsEmpty", "true", "IsEmpty is a method: write it without ()"), result.Checks);
    }

    [Fact]
    public async Task Level18_TakeReturningNull_IsExplained()
    {
        var level = Find("18-generics");
        var code = Flasks(FlaskClass.Replace("return item!;", "return null;"));

        var result = Assert.IsType<CompilationFailed>(await Run(level, code));

        var error = Assert.Single(result.Errors);
        Assert.NotNull(error.Line);
        Assert.Equal("Um T pode não aceitar null: usa default.", error.Explanation!.Pt);
        Assert.Contains("Cannot convert null to type parameter 'T'", error.Message);
    }

    [Fact]
    public async Task Level18_LargerComparingWithAnOperator_IsExplained()
    {
        var level = Find("18-generics");
        var code = Flasks(larger: "public static T Larger<T>(T a, T b) where T : IComparable<T> { return a > b ? a : b; }");

        var result = Assert.IsType<CompilationFailed>(await Run(level, code));

        var error = Assert.Single(result.Errors);
        Assert.NotNull(error.Line);
        Assert.Equal("The operators <, > don't work on just any T: use a.CompareTo(b) with where T : IComparable<T>.", error.Explanation!.En);
        Assert.Contains("Operator '>' cannot be applied to operand", error.Message);
    }

    [Fact]
    public async Task Level18_CompareToWithoutTheConstraint_IsExplained()
    {
        var level = Find("18-generics");
        var code = Flasks(larger: "public static T Larger<T>(T a, T b) { return a.CompareTo(b) >= 0 ? a : b; }");

        var result = Assert.IsType<CompilationFailed>(await Run(level, code));

        var error = Assert.Single(result.Errors);
        Assert.Equal("\"T\" ainda não sabe comparar: acrescenta where T : IComparable<T> à declaração.", error.Explanation!.Pt);
        Assert.NotNull(error.Line);
        Assert.Contains("CompareTo", error.Message);
    }

    [Fact]
    public async Task Level18_IsEmptyAsAField_IsToldToMakeItAProperty()
    {
        var level = Find("18-generics");
        var code = Flasks(FlaskClass.Replace("public bool IsEmpty { get; private set; } = true;", "public bool IsEmpty = true;"));

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome("var f = new Flask<int>(); f.IsEmpty", "true", "IsEmpty is a field: make it a property"), result.Checks);
    }

    [Fact]
    public async Task Level18_NonGenericLargerBesideTheGenericOne_Passes()
    {
        var level = Find("18-generics");
        var code = Flasks(larger: "public static int Larger(int a, int b) { return a > b ? a : b; }\n    " + LargerMethod);

        Assert.IsType<Passed>(await Run(level, code));
    }

    [Fact]
    public async Task Level18_TwoGenericLargers_AreReported()
    {
        var level = Find("18-generics");
        var code = Flasks(larger: LargerMethod + "\n    public static T Larger<T>(T a, int b) where T : IComparable<T> { return a; }");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome("Shelf.Larger(3, 7)", "7", "two Larger methods: keep only one"), result.Checks);
        Assert.Contains(new CheckOutcome("typeof(Shelf).Larger", "where T : IComparable<T>", "two Larger methods: keep only one"), result.Checks);
    }

    [Fact]
    public async Task Level18_PutThatReturnsAValue_IsToldItMustReturnVoid()
    {
        var level = Find("18-generics");
        var code = Flasks(FlaskClass.Replace("public void Put(T value)", "public bool Put(T value)").Replace("IsEmpty = false;\n    }", "IsEmpty = false;\n        return true;\n    }"));

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome("var f = new Flask<int>(); f.Put(5); f.Take()", "5", "Put must return void"), result.Checks);
    }

    [Theory]
    [InlineData("public static T Larger<T>(T a, string b) where T : IComparable<T> { return a; }", "Larger must take (T a, T b)")]
    [InlineData("public static T Larger<T, U>(T a, T b) where T : IComparable<T> { return a; }", "Larger must have exactly one type parameter")]
    public async Task Level18_LargerWithTheWrongShape_IsExplainedNotCrashed(string larger, string explained)
    {
        var level = Find("18-generics");

        var result = Assert.IsType<ChecksFailed>(await Run(level, Flasks(larger: larger)));

        Assert.Contains(new CheckOutcome("Shelf.Larger(3, 7)", "7", explained), result.Checks);
    }

    [Fact]
    public async Task Level18_PutOverloadedWithObject_Passes()
    {
        var level = Find("18-generics");
        var code = Flasks(FlaskClass.Replace("    public T Take()", "    public void Put(object value) { }\n\n    public T Take()"));

        Assert.IsType<Passed>(await Run(level, code));
    }

    [Fact]
    public async Task Level18_PutTwiceForTheSameType_IsReported()
    {
        var level = Find("18-generics");
        var code = Flasks(FlaskClass.Replace("    public T Take()", "    public void Put(int value) { }\n\n    public T Take()"));

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome("var f = new Flask<int>(); f.Put(5); f.Take()", "5", "two Put(int) methods: keep only one"), result.Checks);
    }

    [Fact]
    public async Task Level18_FlaskWithTwoTypeParameters_IsReported()
    {
        var level = Find("18-generics");
        var code = Flasks(FlaskClass.Replace("class Flask<T>", "class Flask<T, U>"));

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome("typeof(Flask<>)", "generic class", "Flask must have exactly one type parameter"), result.Checks);
        Assert.Contains(new CheckOutcome("var f = new Flask<int>(); f.Put(5); f.Take()", "5", "Flask must have exactly one type parameter"), result.Checks);
    }

    [Fact]
    public async Task Level18_AbstractFlask_IsReported()
    {
        var level = Find("18-generics");
        var code = Flasks(FlaskClass.Replace("class Flask<T>", "abstract class Flask<T>"));

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome("typeof(Flask<>)", "generic class", "abstract class: Flask must be a plain class"), result.Checks);
        Assert.Contains(new CheckOutcome("var f = new Flask<int>(); f.Put(5); f.Take()", "5", "Flask is abstract: it must be a plain class"), result.Checks);
    }

    [Fact]
    public async Task Level18_FlaskKeepingACopyOfAnArray_IsRejected()
    {
        var level = Find("18-generics");
        var code = Flasks(FlaskClass.Replace("return item!;", "return item is int[] numbers ? (T)(object)numbers.Clone() : item!;"));

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome("var f = new Flask<int[]>(); var a = new[] { 1, 2 }; f.Put(a); f.Take() is a", "true", "false"), result.Checks);
    }

    [Fact]
    public async Task Level18_FlasksSharingTheirContent_AreRejected()
    {
        var level = Find("18-generics");
        var code = Flasks(FlaskClass
            .Replace("private T? item;", "private static T? item;")
            .Replace("public bool IsEmpty { get; private set; } = true;", "private static bool empty = true;\n\n    public bool IsEmpty => empty;")
            .Replace("IsEmpty = ", "empty = ")
            .Replace("if (IsEmpty)", "if (empty)"));

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome("var f = new Flask<int>(); f.Put(1); new Flask<int>().IsEmpty", "true", "false"), result.Checks);
    }

    private const string BrewDelegate = "delegate int Brew(int power);\n\n";

    private static string Cauldron(
        string applyTwice = "return brew(brew(power));",
        string parameters = "Brew brew, int power",
        string brew = BrewDelegate,
        string extra = "") =>
        brew
        + "static class Cauldron\n{\n    public static int Double(int p) { return p * 2; }\n\n    public static int AddOne(int p) { return p + 1; }\n\n"
        + "    public static int ApplyTwice(" + parameters + ") { " + applyTwice + " }\n" + extra + "}";

    private const string CountingCase = "var calls = 0; Cauldron.ApplyTwice(p => { calls++; return p + 1; }, 5)";

    [Fact]
    public async Task Level19_Solution_RunsTheThirteenChecksWithinTheStarLimit()
    {
        var level = Find("19-delegates");

        var result = Assert.IsType<Passed>(await Run(level, level.Solution));

        Assert.Equal(13, result.Checks.Count);
        Assert.Equal(
            ["delegate", "int (int)", "static class", "Brew, int", "8", "5", "12", "5", "20", "12", "22", "7", "2"],
            result.Checks.Select(check => check.Expected));
        Assert.True(result.StatementCount <= level.MaxStatementsForThreeStars);
        Assert.Equal(3, level.MaxStatementsForThreeStars);
    }

    [Fact]
    public async Task Level19_ApplyTwiceIgnoringTheBrew_IsRejected()
    {
        var level = Find("19-delegates");

        var result = Assert.IsType<ChecksFailed>(await Run(level, Cauldron("return power;")));

        Assert.Contains(new CheckOutcome("Cauldron.ApplyTwice(Cauldron.Double, 3)", "12", "3"), result.Checks);
        Assert.Contains(new CheckOutcome(CountingCase + "; calls", "2", "0"), result.Checks);
    }

    [Fact]
    public async Task Level19_ApplyTwiceWithDoubleWrittenInsteadOfTheBrew_IsRejected()
    {
        var level = Find("19-delegates");

        var result = Assert.IsType<ChecksFailed>(await Run(level, Cauldron("return Double(Double(power));")));

        Assert.Contains(new CheckOutcome("Cauldron.ApplyTwice(Cauldron.AddOne, 3)", "5", "12"), result.Checks);
    }

    [Fact]
    public async Task Level19_ApplyTwiceWithTheResultHardCoded_IsRejected()
    {
        var level = Find("19-delegates");

        var result = Assert.IsType<ChecksFailed>(await Run(level, Cauldron("return power * 4;")));

        Assert.Contains(new CheckOutcome("Cauldron.ApplyTwice(Cauldron.AddOne, 3)", "5", "12"), result.Checks);
        Assert.Contains(new CheckOutcome("Cauldron.ApplyTwice(p => p * 3 + 1, 2)", "22", "8"), result.Checks);
    }

    [Fact]
    public async Task Level19_ApplyTwiceCallingTheBrewOnce_IsRejected()
    {
        var level = Find("19-delegates");

        var result = Assert.IsType<ChecksFailed>(await Run(level, Cauldron("return brew(power);")));

        Assert.Contains(new CheckOutcome(CountingCase + "; calls", "2", "1"), result.Checks);
        Assert.Contains(new CheckOutcome("Cauldron.ApplyTwice(Cauldron.AddOne, 3)", "5", "4"), result.Checks);
    }

    [Fact]
    public async Task Level19_ApplyTwiceCallingTheBrewThreeTimes_IsRejected()
    {
        var level = Find("19-delegates");

        var result = Assert.IsType<ChecksFailed>(await Run(level, Cauldron("return brew(brew(brew(power)));")));

        Assert.Contains(new CheckOutcome(CountingCase + "; calls", "2", "3"), result.Checks);
    }

    [Fact]
    public async Task Level19_ApplyTwiceAddingTwoCallsOnTheSameValue_IsRejected()
    {
        var level = Find("19-delegates");

        var result = Assert.IsType<ChecksFailed>(await Run(level, Cauldron("return brew(power) + brew(power);")));

        Assert.Contains(new CheckOutcome("Cauldron.ApplyTwice(Cauldron.AddOne, 3)", "5", "8"), result.Checks);
    }

    [Fact]
    public async Task Level19_ApplyTwiceDroppingTheFirstResult_IsRejected()
    {
        var level = Find("19-delegates");

        var result = Assert.IsType<ChecksFailed>(await Run(level, Cauldron("brew(power); return brew(power);")));

        Assert.Contains(new CheckOutcome("Cauldron.ApplyTwice(Cauldron.AddOne, 3)", "5", "4"), result.Checks);
    }

    [Fact]
    public async Task Level19_BrewAsAnInterface_IsToldItMustBeADelegate()
    {
        var level = Find("19-delegates");
        var code = Cauldron(
            "return brew.Invoke(brew.Invoke(power));",
            brew: "interface Brew\n{\n    int Invoke(int power);\n}\n\n");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome("typeof(Brew)", "delegate", "interface"), result.Checks);
        Assert.Contains(new CheckOutcome("typeof(Brew) signature", "int (int)", "Brew is not a delegate"), result.Checks);
        Assert.Contains(new CheckOutcome("Cauldron.ApplyTwice(Cauldron.Double, 3)", "12", "Brew is not a delegate"), result.Checks);
    }

    [Fact]
    public async Task Level19_BrewAsAClass_IsToldItMustBeADelegate()
    {
        var level = Find("19-delegates");
        var code = Cauldron("return power;", brew: "class Brew\n{\n}\n\n");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome("typeof(Brew)", "delegate", "class"), result.Checks);
    }

    [Fact]
    public async Task Level19_ApplyTwiceTakingAFuncInsteadOfTheBrew_IsToldTheParameters()
    {
        var level = Find("19-delegates");
        var code = Cauldron(parameters: "Func<int, int> brew, int power");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome("Cauldron.ApplyTwice parameters", "Brew, int", "Func<int, int>, int"), result.Checks);
        Assert.Contains(new CheckOutcome("Cauldron.ApplyTwice(Cauldron.Double, 3)", "12", "no ApplyTwice(Brew, int)"), result.Checks);
    }

    [Fact]
    public async Task Level19_ApplyTwiceBesideAnOverloadWithAFunc_Passes()
    {
        var level = Find("19-delegates");
        var code = Cauldron(extra: "\n    public static int ApplyTwice(Func<int, int> brew, int power) { return brew(brew(power)); }\n");

        Assert.IsType<Passed>(await Run(level, code));
    }

    [Fact]
    public async Task Level19_BrewWithTheWrongReturnType_IsToldTheSignature()
    {
        var level = Find("19-delegates");
        var code = Cauldron("brew(power); brew(power);", brew: "delegate void Brew(int power);\n\n").Replace("int ApplyTwice", "void ApplyTwice");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome("typeof(Brew) signature", "int (int)", "void (int)"), result.Checks);
        Assert.Contains(new CheckOutcome("Cauldron.ApplyTwice(Cauldron.Double, 3)", "12", "Brew must take an int and return an int"), result.Checks);
    }

    [Fact]
    public async Task Level19_BrewWithTwoParameters_IsToldTheSignature()
    {
        var level = Find("19-delegates");
        var code = Cauldron("return brew(power, power);", brew: "delegate int Brew(int a, int b);\n\n");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome("typeof(Brew) signature", "int (int)", "int (int, int)"), result.Checks);
    }

    [Fact]
    public async Task Level19_BrewDeclaredInsideTheCauldron_Passes()
    {
        var level = Find("19-delegates");
        var code = Cauldron(brew: "").Replace("static class Cauldron\n{\n", "static class Cauldron\n{\n    public delegate int Brew(int power);\n\n");

        Assert.IsType<Passed>(await Run(level, code));
    }

    [Fact]
    public async Task Level19_CauldronNotStatic_IsToldItMustBeStatic()
    {
        var level = Find("19-delegates");
        var code = Cauldron().Replace("static class Cauldron", "class Cauldron");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome("typeof(Cauldron)", "static class", "class"), result.Checks);
    }

    [Fact]
    public async Task Level19_DoubleOnDoubles_IsToldItMustTakeAnInt()
    {
        var level = Find("19-delegates");
        var code = Cauldron().Replace("int Double(int p) { return p * 2; }", "double Double(double p) { return p * 2; }");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome("Cauldron.Double(4)", "8", "Double must take an int and return an int"), result.Checks);
        Assert.Contains(new CheckOutcome("Cauldron.ApplyTwice(Cauldron.Double, 3)", "12", "Double must take an int and return an int"), result.Checks);
    }

    [Fact]
    public async Task Level19_AddOneMissing_IsReported()
    {
        var level = Find("19-delegates");
        var code = Cauldron().Replace("AddOne", "Increase");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome("Cauldron.AddOne(4)", "5", "no AddOne"), result.Checks);
    }

    [Fact]
    public async Task Level19_ApplyTwiceMissing_IsReported()
    {
        var level = Find("19-delegates");
        var code = Cauldron().Replace("ApplyTwice", "Twice");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome("Cauldron.ApplyTwice parameters", "Brew, int", "no ApplyTwice"), result.Checks);
    }

    [Fact]
    public async Task Level19_ApplyTwiceReturningTheDelegateItself_IsExplained()
    {
        var level = Find("19-delegates");

        var result = Assert.IsType<CompilationFailed>(await Run(level, Cauldron("return brew;")));

        var error = Assert.Single(result.Errors);
        Assert.NotNull(error.Line);
        Assert.NotNull(error.Explanation);
        Assert.Contains("Cannot implicitly convert type 'Brew' to 'int'", error.Message);
    }

    [Fact]
    public async Task Level19_PassingTheResultOfACallInsteadOfTheMethod_IsExplained()
    {
        var level = Find("19-delegates");
        var code = Cauldron(extra: "\n    public static int Demo() { return ApplyTwice(Double(3), 3); }\n");

        var result = Assert.IsType<CompilationFailed>(await Run(level, code));

        var error = Assert.Single(result.Errors);
        Assert.NotNull(error.Line);
        Assert.Contains("cannot convert from 'int' to 'Brew'", error.Message);
        Assert.Equal("Pass the method without parentheses: Double.", error.Explanation!.En);
    }

    [Fact]
    public async Task Level19_LambdaWithTheWrongNumberOfParameters_IsExplained()
    {
        var level = Find("19-delegates");
        var code = Cauldron(extra: "\n    public static int Demo() { return ApplyTwice((a, b) => a + b, 3); }\n");

        var result = Assert.IsType<CompilationFailed>(await Run(level, code));

        var error = Assert.Single(result.Errors);
        Assert.NotNull(error.Line);
        Assert.Contains("Delegate 'Brew' does not take 2 arguments", error.Message);
        Assert.NotNull(error.Explanation);
        Assert.Contains("Brew", error.Explanation!.En);
    }

    private static string Bell(
        string rang = "public event Action<int>? Rang;",
        string ring = "Rang?.Invoke(times);",
        string extra = "",
        string header = "class Bell",
        string ringSignature = "public void Ring(int times)") =>
        header + "\n{\n    " + rang + "\n\n    " + ringSignature + " { " + ring + " }\n" + extra + "}";

    private const string CustomEvent =
        "private Action<int>? handlers;\n\n    public event Action<int>? Rang { add { handlers += value; } remove { handlers -= value; } }";

    private const string OneSubscriberCase = "var b = new Bell(); b.Rang += n => got.Add(n); b.Ring(3); got";

    private const string NoSubscribersCase = "new Bell().Ring(1)";

    private const string UnsubscribedCase = "b.Rang += handler; b.Ring(1); b.Rang -= handler; b.Ring(2); got";

    private const string SecondSubscriberCase = "b.Rang += n => first.Add(n); b.Rang += n => second.Add(n); b.Ring(4); second";

    private const string AnotherBellCase = "var b = new Bell(); var other = new Bell(); b.Rang += n => got.Add(n); other.Ring(5); got";

    [Fact]
    public async Task Level20_Solution_RunsTheTwelveChecksWithinTheStarLimit()
    {
        var level = Find("20-events");

        var result = Assert.IsType<Passed>(await Run(level, level.Solution));

        Assert.Equal(12, result.Checks.Count);
        Assert.Equal(
            ["event", "Action<int>", "int", "{ 3 }", "{ 7, 2 }", "{ 4 }", "{ 4 }", "no exception", "{ 1 }", "{ 1 }", "{ 1, 2 }", "{ }"],
            result.Checks.Select(check => check.Expected));
        Assert.True(result.StatementCount <= level.MaxStatementsForThreeStars);
        Assert.Equal(1, level.MaxStatementsForThreeStars);
    }

    [Fact]
    public async Task Level20_Starter_FailsBecauseThereIsNoEvent()
    {
        var level = Find("20-events");

        var result = Assert.IsType<ChecksFailed>(await Run(level, level.StarterCode));

        Assert.Contains(new CheckOutcome("typeof(Bell).Rang", "event", "no Rang"), result.Checks);
        Assert.Contains(new CheckOutcome(OneSubscriberCase, "{ 3 }", "no Rang"), result.Checks);
    }

    [Fact]
    public async Task Level20_RangAsAPublicDelegateField_IsToldItMustBeAnEvent()
    {
        var level = Find("20-events");

        var result = Assert.IsType<ChecksFailed>(await Run(level, Bell(rang: "public Action<int>? Rang;")));

        Assert.Contains(new CheckOutcome("typeof(Bell).Rang", "event", "field"), result.Checks);
        Assert.Contains(new CheckOutcome(OneSubscriberCase, "{ 3 }", "Rang must be an event"), result.Checks);
    }

    [Fact]
    public async Task Level20_RangAsAProperty_IsToldItMustBeAnEvent()
    {
        var level = Find("20-events");

        var result = Assert.IsType<ChecksFailed>(await Run(level, Bell(rang: "public Action<int>? Rang { get; set; }")));

        Assert.Contains(new CheckOutcome("typeof(Bell).Rang", "event", "property"), result.Checks);
    }

    [Fact]
    public async Task Level20_RangNotPublic_IsToldItMustBePublic()
    {
        var level = Find("20-events");

        var result = Assert.IsType<ChecksFailed>(await Run(level, Bell(rang: "event Action<int>? Rang;")));

        Assert.Contains(new CheckOutcome("typeof(Bell).Rang", "event", "non-public event"), result.Checks);
        Assert.Contains(new CheckOutcome(OneSubscriberCase, "{ 3 }", "Rang must be public"), result.Checks);
    }

    [Fact]
    public async Task Level20_RangAsAnEventWithoutTheInt_IsToldItsType()
    {
        var level = Find("20-events");
        var code = Bell(rang: "public event Action? Rang;", ring: "Rang?.Invoke();");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome("typeof(Bell).Rang type", "Action<int>", "Action"), result.Checks);
        Assert.Contains(new CheckOutcome(OneSubscriberCase, "{ 3 }", "Rang must be an Action<int> event"), result.Checks);
    }

    [Fact]
    public async Task Level20_StaticEvent_IsToldItMustNotBeStatic()
    {
        var level = Find("20-events");

        var result = Assert.IsType<ChecksFailed>(await Run(level, Bell(rang: "public static event Action<int>? Rang;")));

        Assert.Contains(new CheckOutcome("typeof(Bell).Rang", "event", "static event"), result.Checks);
        Assert.Contains(new CheckOutcome(OneSubscriberCase, "{ 3 }", "Rang must not be static"), result.Checks);
    }

    [Fact]
    public async Task Level20_EventSharedByAllBellsThroughAStaticField_IsRejected()
    {
        var level = Find("20-events");
        var code = Bell(
            rang: "private static Action<int>? shared;\n\n    public event Action<int>? Rang { add { shared += value; } remove { shared -= value; } }",
            ring: "shared?.Invoke(times);");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome(AnotherBellCase, "{ }", "{ 5 }"), result.Checks);
    }

    [Fact]
    public async Task Level20_RingWithoutTheQuestionMark_ThrowsWithNoSubscribers()
    {
        var level = Find("20-events");

        var result = Assert.IsType<ChecksFailed>(await Run(level, Bell(ring: "Rang.Invoke(times);")));

        Assert.Contains(new CheckOutcome(NoSubscribersCase, "no exception", "throws NullReferenceException"), result.Checks);
        Assert.Contains(new CheckOutcome(UnsubscribedCase, "{ 1 }", "throws NullReferenceException"), result.Checks);
        Assert.Contains(new CheckOutcome(OneSubscriberCase, "{ 3 }", "{ 3 }"), result.Checks);
    }

    [Fact]
    public async Task Level20_RingNotifyingOnlyTheFirstSubscriber_IsRejected()
    {
        var level = Find("20-events");
        var code = Bell(
            rang: "private Action<int>? only;\n\n    public event Action<int>? Rang { add { only ??= value; } remove { only = null; } }",
            ring: "only?.Invoke(times);");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome(SecondSubscriberCase, "{ 4 }", "{ }"), result.Checks);
        Assert.Contains(new CheckOutcome(OneSubscriberCase, "{ 3 }", "{ 3 }"), result.Checks);
    }

    [Fact]
    public async Task Level20_RingPassingAFixedValue_IsRejected()
    {
        var level = Find("20-events");

        var result = Assert.IsType<ChecksFailed>(await Run(level, Bell(ring: "Rang?.Invoke(3);")));

        Assert.Contains(new CheckOutcome("var b = new Bell(); b.Rang += n => got.Add(n); b.Ring(7); b.Ring(2); got", "{ 7, 2 }", "{ 3, 3 }"), result.Checks);
    }

    [Fact]
    public async Task Level20_RingRingingTheEventOncePerTime_IsRejected()
    {
        var level = Find("20-events");
        var code = Bell(ring: "for (int i = 0; i < times; i++) { Rang?.Invoke(times); }");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome(OneSubscriberCase, "{ 3 }", "{ 3, 3, 3 }"), result.Checks);
    }

    [Fact]
    public async Task Level20_UnsubscribingAlsoRemovingTheOthers_IsRejected()
    {
        var level = Find("20-events");
        var code = Bell(
            rang: "private Action<int>? handlers;\n\n    public event Action<int>? Rang { add { handlers += value; } remove { handlers = null; } }",
            ring: "handlers?.Invoke(times);");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome("b.Rang += a; b.Rang += c; b.Ring(1); b.Rang -= a; b.Ring(2); c", "{ 1, 2 }", "{ 1 }"), result.Checks);
    }

    [Fact]
    public async Task Level20_RingNeverStoppingAfterUnsubscribe_IsRejected()
    {
        var level = Find("20-events");
        var code = Bell(
            rang: "private Action<int>? handlers;\n\n    public event Action<int>? Rang { add { handlers += value; } remove { } }",
            ring: "handlers?.Invoke(times);");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome(UnsubscribedCase, "{ 1 }", "{ 1, 2 }"), result.Checks);
    }

    [Fact]
    public async Task Level20_RingWithoutParameters_IsToldTheParameters()
    {
        var level = Find("20-events");
        var code = Bell(ring: "Rang?.Invoke(1);", ringSignature: "public void Ring()");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome("Bell.Ring parameters", "int", ""), result.Checks);
        Assert.Contains(new CheckOutcome(OneSubscriberCase, "{ 3 }", "Ring must take one int"), result.Checks);
    }

    [Fact]
    public async Task Level20_RingStatic_IsToldItMustNotBeStatic()
    {
        var level = Find("20-events");
        var code = Bell(ring: "", ringSignature: "public static void Ring(int times)");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome("Bell.Ring parameters", "int", "int"), result.Checks);
        Assert.Contains(new CheckOutcome(OneSubscriberCase, "{ 3 }", "Ring must not be static"), result.Checks);
        Assert.Contains(new CheckOutcome(NoSubscribersCase, "no exception", "Ring must not be static"), result.Checks);
    }

    [Fact]
    public async Task Level20_RingGeneric_IsToldItMustNotBeGeneric()
    {
        var level = Find("20-events");
        var code = Bell(ringSignature: "public void Ring<T>(int times)");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome(OneSubscriberCase, "{ 3 }", "Ring must not be generic"), result.Checks);
    }

    [Fact]
    public async Task Level20_RingNotPublic_IsToldItMustBePublic()
    {
        var level = Find("20-events");

        var result = Assert.IsType<ChecksFailed>(await Run(level, Bell(ringSignature: "void Ring(int times)")));

        Assert.Contains(new CheckOutcome(OneSubscriberCase, "{ 3 }", "Ring must be public"), result.Checks);
    }

    [Fact]
    public async Task Level20_RingTakingAByRefInt_IsToldTheParameters()
    {
        var level = Find("20-events");
        var code = Bell(ring: "Rang?.Invoke(times);", ringSignature: "public void Ring(ref int times)");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome("Bell.Ring parameters", "int", "ref int"), result.Checks);
        Assert.Contains(new CheckOutcome(OneSubscriberCase, "{ 3 }", "Ring must take one int"), result.Checks);
    }

    [Fact]
    public async Task Level20_BellWithoutAParameterlessConstructor_IsToldSo()
    {
        var level = Find("20-events");
        var code = Bell(extra: "\n    public Bell(int size) { }\n");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome(OneSubscriberCase, "{ 3 }", "Bell needs a public constructor without parameters"), result.Checks);
    }

    [Fact]
    public async Task Level20_BellAbstract_IsToldItCannotBeCreated()
    {
        var level = Find("20-events");

        var result = Assert.IsType<ChecksFailed>(await Run(level, Bell(header: "abstract class Bell")));

        Assert.Contains(new CheckOutcome(OneSubscriberCase, "{ 3 }", "Bell must not be abstract or static"), result.Checks);
    }

    [Fact]
    public async Task Level20_BellGeneric_IsToldItMustNotBeGeneric()
    {
        var level = Find("20-events");

        var result = Assert.IsType<ChecksFailed>(await Run(level, Bell(header: "class Bell<T>")));

        Assert.Contains(new CheckOutcome("typeof(Bell).Rang", "event", "Bell must not be generic"), result.Checks);
    }

    [Fact]
    public async Task Level20_BellMissing_IsReported()
    {
        var level = Find("20-events");

        var result = Assert.IsType<ChecksFailed>(await Run(level, Bell(header: "class Clapper")));

        Assert.Contains(new CheckOutcome("typeof(Bell).Rang", "event", "no Bell"), result.Checks);
    }

    [Fact]
    public async Task Level20_ConstructorThatThrows_IsReportedAsThrows()
    {
        var level = Find("20-events");
        var code = Bell(extra: "\n    public Bell() { throw new InvalidOperationException(); }\n");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome(OneSubscriberCase, "{ 3 }", "throws InvalidOperationException"), result.Checks);
    }

    [Fact]
    public async Task Level20_AddAccessorThatThrows_IsReportedAsThrows()
    {
        var level = Find("20-events");
        var code = Bell(rang: "public event Action<int>? Rang { add { throw new ArgumentException(\"no\"); } remove { } }", ring: "");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome(OneSubscriberCase, "{ 3 }", "throws ArgumentException"), result.Checks);
    }

    [Fact]
    public async Task Level20_RingThatThrowsAnException_IsReportedAsThrows()
    {
        var level = Find("20-events");

        var result = Assert.IsType<ChecksFailed>(await Run(level, Bell(ring: "throw new InvalidOperationException();")));

        Assert.Contains(new CheckOutcome(NoSubscribersCase, "no exception", "throws InvalidOperationException"), result.Checks);
    }

    [Fact]
    public async Task Level20_IfNotNullThenCall_PassesWithMoreStatements()
    {
        var level = Find("20-events");

        var result = Assert.IsType<Passed>(await Run(level, Bell(ring: "if (Rang != null) { Rang(times); }")));

        Assert.True(result.StatementCount > level.MaxStatementsForThreeStars);
    }

    [Fact]
    public async Task Level20_EventWithItsOwnAccessors_Passes()
    {
        var level = Find("20-events");
        var code = Bell(rang: CustomEvent, ring: "handlers?.Invoke(times);");

        Assert.IsType<Passed>(await Run(level, code));
    }

    [Fact]
    public async Task Level20_RaisingThroughAnOnMethod_Passes()
    {
        var level = Find("20-events");
        var code = Bell(ring: "OnRang(times);", extra: "\n    private void OnRang(int times) { Rang?.Invoke(times); }\n");

        Assert.IsType<Passed>(await Run(level, code));
    }

    [Fact]
    public async Task Level20_SubscribingALambdaThatTakesNothing_IsExplained()
    {
        var level = Find("20-events");
        var code = Bell(extra: "\n    public void Demo() { Rang += () => { }; }\n");

        var result = Assert.IsType<CompilationFailed>(await Run(level, code));

        var error = Assert.Single(result.Errors);
        Assert.NotNull(error.Line);
        Assert.Equal("\"Action<int>\" takes 1 parameter, but the lambda has 0.", error.Explanation!.En);
    }

    [Fact]
    public async Task Level20_AssigningTheEventFromOutsideTheClass_IsExplained()
    {
        var level = Find("20-events");
        var code = Bell() + "\n\nclass Watchman\n{\n    public void Silence(Bell bell) { bell.Rang = null; }\n}";

        var result = Assert.IsType<CompilationFailed>(await Run(level, code));

        var error = Assert.Single(result.Errors);
        Assert.Equal("Outside the class \"Bell\" you can only use += or -= on the event \"Rang\".", error.Explanation!.En);
    }

    [Fact]
    public async Task Level20_RaisingTheEventFromOutsideTheClass_IsExplained()
    {
        var level = Find("20-events");
        var code = Bell() + "\n\nclass Watchman\n{\n    public void Shout(Bell bell) { bell.Rang(1); }\n}";

        var result = Assert.IsType<CompilationFailed>(await Run(level, code));

        var error = Assert.Single(result.Errors);
        Assert.Equal("Outside the class \"Bell\" you can only use += or -= on the event \"Rang\".", error.Explanation!.En);
    }

    [Fact]
    public async Task Level20_SubscriberThatRingsTheSameBell_EndsInInfiniteRecursionAndTheServerSurvives()
    {
        var level = Find("20-events");
        var code = Bell(extra: "\n    public Bell() { Rang += n => Ring(n); }\n");

        var result = Assert.IsType<RuntimeError>(await Run(level, code));

        Assert.Contains("itself", result.Explanation.En);
        Assert.IsType<Passed>(await Run(level, level.Solution));
    }

    [Fact]
    public async Task Level20_SubscriberThatNeverReturns_TimesOut()
    {
        var level = Find("20-events");
        var code = Bell(extra: "\n    public Bell() { Rang += n => { while (true) { } }; }\n");

        Assert.IsType<TimedOut>(await Run(level, code));
        Assert.IsType<Passed>(await Run(level, level.Solution));
    }

    [Fact]
    public async Task Level20_AddAccessorThatSubscribesItself_EndsInInfiniteRecursion()
    {
        var level = Find("20-events");
        var code = Bell(rang: "public event Action<int>? Rang { add { Rang += value; } remove { } }", ring: "");

        Assert.IsType<RuntimeError>(await Run(level, code));
        Assert.IsType<Passed>(await Run(level, level.Solution));
    }

    [Fact]
    public async Task Level20_RingLoopingForever_TimesOut()
    {
        var level = Find("20-events");

        Assert.IsType<TimedOut>(await Run(level, Bell(ring: "while (true) { Rang?.Invoke(times); }")));
    }

    [Fact]
    public async Task Level19_InstanceApplyTwice_IsToldItMustBeStatic()
    {
        var level = Find("19-delegates");
        var code = Cauldron().Replace("static class Cauldron", "class Cauldron").Replace("public static int ApplyTwice", "public int ApplyTwice");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome("Cauldron.ApplyTwice(Cauldron.Double, 3)", "12", "ApplyTwice must be static"), result.Checks);
    }

    [Fact]
    public async Task Level19_CauldronWithInstanceMethods_IsToldTheyMustBeStatic()
    {
        var level = Find("19-delegates");
        var code = Cauldron().Replace("static ", "");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome("Cauldron.Double(4)", "8", "Double must be static"), result.Checks);
        Assert.Contains(new CheckOutcome("Cauldron.AddOne(4)", "5", "AddOne must be static"), result.Checks);
        Assert.Contains(new CheckOutcome("Cauldron.ApplyTwice(Cauldron.AddOne, 3)", "5", "AddOne must be static"), result.Checks);
    }

    [Fact]
    public async Task Level19_GenericDouble_IsToldItMustNotBeGeneric()
    {
        var level = Find("19-delegates");
        var code = Cauldron().Replace("int Double(int p)", "int Double<T>(int p)");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome("Cauldron.Double(4)", "8", "Double must not be generic"), result.Checks);
        Assert.Contains(new CheckOutcome("Cauldron.ApplyTwice(Cauldron.Double, 3)", "12", "Double must not be generic"), result.Checks);
    }

    [Fact]
    public async Task Level19_GenericApplyTwice_IsToldItMustNotBeGeneric()
    {
        var level = Find("19-delegates");
        var code = Cauldron().Replace("int ApplyTwice(", "int ApplyTwice<T>(");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome("Cauldron.ApplyTwice(Cauldron.Double, 3)", "12", "ApplyTwice must not be generic"), result.Checks);
    }

    [Fact]
    public async Task Level19_ApplyTwiceWithARefParameter_ShowsTheRefInTheParameters()
    {
        var level = Find("19-delegates");
        var code = Cauldron(parameters: "Brew brew, ref int power");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome("Cauldron.ApplyTwice parameters", "Brew, int", "Brew, ref int"), result.Checks);
    }

    [Fact]
    public async Task Level19_ApplyTwiceWithAnInParameter_ShowsTheInInTheParameters()
    {
        var level = Find("19-delegates");
        var code = Cauldron(parameters: "Brew brew, in int power");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome("Cauldron.ApplyTwice parameters", "Brew, int", "Brew, in int"), result.Checks);
    }

    private static string Charms(
        string multiplier = "return x => x * factor;",
        string above = "return x => x > limit;",
        string apply = "var result = new List<int>(); foreach (var item in items) { result.Add(f(item)); } return result;",
        string applyParameters = "List<int> items, Func<int, int> f",
        string multiplierType = "Func<int, int>",
        string applyType = "List<int>",
        string header = "static class Charms",
        string extra = "") =>
        header + "\n{\n    public static " + multiplierType + " Multiplier(int factor) { " + multiplier + " }\n\n"
        + "    public static Func<int, bool> Above(int limit) { " + above + " }\n\n"
        + "    public static " + applyType + " Apply(" + applyParameters + ") { " + apply + " }\n" + extra + "}";

    private const string MultiplierThreeCase = "Charms.Multiplier(3)(4)";

    private const string TwoMultipliersCase = "var f3 = Charms.Multiplier(3); var f5 = Charms.Multiplier(5); f3(2)";

    private const string TwoLimitsCase = "var low = Charms.Above(10); var high = Charms.Above(100); high(50)";

    private const string SeenCase = "var seen = { }; Charms.Apply({ 4, 5, 6 }, n => { seen.Add(n); return n; }); seen";

    private const string CallsCase = "var calls = 0; Charms.Apply({ 5, 6, 7 }, n => { calls++; return n; }); calls";

    private const string InputCase = "var items = { 1, 2, 3 }; Charms.Apply(items, n => n * 2); items";

    private const string SameListCase = "var items = { 1, 2, 3 }; ReferenceEquals(Charms.Apply(items, n => n * 2), items)";

    [Fact]
    public async Task Level21_Solution_RunsTheTwentyTwoChecksWithinTheStarLimit()
    {
        var level = Find("21-lambdas");

        var result = Assert.IsType<Passed>(await Run(level, level.Solution));

        Assert.Equal(22, result.Checks.Count);
        Assert.Equal(
            [
                "static class", "Func<int, int>", "Func<int, bool>", "List<int>, Func<int, int>", "List<int>",
                "12", "10", "-14", "6", "15", "true", "false", "false", "true", "false",
                "{ 2, 4, 6 }", "{ 11, 12, 13 }", "{ }", "3", "{ 4, 5, 6 }", "{ 1, 2, 3 }", "false",
            ],
            result.Checks.Select(check => check.Expected));
        Assert.True(result.StatementCount <= level.MaxStatementsForThreeStars);
        Assert.Equal(6, level.MaxStatementsForThreeStars);
    }

    [Fact]
    public async Task Level21_Starter_FailsBecauseTheFunctionsDoNothingAndApplyHasNoFunction()
    {
        var level = Find("21-lambdas");

        var result = Assert.IsType<ChecksFailed>(await Run(level, level.StarterCode));

        Assert.Contains(new CheckOutcome("Charms.Apply parameters", "List<int>, Func<int, int>", "List<int>"), result.Checks);
        Assert.Contains(new CheckOutcome(MultiplierThreeCase, "12", "4"), result.Checks);
    }

    [Fact]
    public async Task Level21_MultiplierIgnoringTheFactor_IsRejected()
    {
        var level = Find("21-lambdas");

        var result = Assert.IsType<ChecksFailed>(await Run(level, Charms(multiplier: "return x => x * 2;")));

        Assert.Contains(new CheckOutcome(MultiplierThreeCase, "12", "8"), result.Checks);
        Assert.Contains(new CheckOutcome(TwoMultipliersCase, "6", "4"), result.Checks);
    }

    [Fact]
    public async Task Level21_MultiplierReturningTheSameFunctionEveryTime_IsRejected()
    {
        var level = Find("21-lambdas");
        var code = Charms(
            multiplier: "cached ??= x => x * factor; return cached;",
            extra: "\n    private static Func<int, int>? cached;\n");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome("Charms.Multiplier(5)(2)", "10", "6"), result.Checks);
        Assert.Contains(new CheckOutcome(TwoMultipliersCase, "6", "6"), result.Checks.Where(check => check.Case == TwoMultipliersCase));
    }

    [Fact]
    public async Task Level21_MultiplierKeepingTheFactorInAStaticField_IsRejected()
    {
        var level = Find("21-lambdas");
        var code = Charms(
            multiplier: "last = factor; return x => x * last;",
            extra: "\n    private static int last;\n");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome(TwoMultipliersCase, "6", "10"), result.Checks);
    }

    [Fact]
    public async Task Level21_MultiplierReturningTheResultInsteadOfAFunction_IsExplained()
    {
        var level = Find("21-lambdas");

        var result = Assert.IsType<CompilationFailed>(await Run(level, Charms(multiplier: "return factor * 2;")));

        var error = Assert.Single(result.Errors);
        Assert.NotNull(error.Line);
        Assert.Contains("Cannot implicitly convert type 'int' to 'System.Func<int, int>'", error.Message);
        Assert.Contains("The value is of type int, but", error.Explanation?.En);
    }

    [Fact]
    public async Task Level21_MultiplierWithoutTheLambdaParameter_IsExplained()
    {
        var level = Find("21-lambdas");

        var result = Assert.IsType<CompilationFailed>(await Run(level, Charms(multiplier: "return factor * x;")));

        var error = Assert.Single(result.Errors);
        Assert.NotNull(error.Line);
        Assert.Contains("'x' does not exist", error.Message);
        Assert.Contains("declare the variable \"x\"", error.Explanation?.En);
    }

    [Fact]
    public async Task Level21_LambdaWithTheWrongNumberOfParameters_IsExplained()
    {
        var level = Find("21-lambdas");

        var result = Assert.IsType<CompilationFailed>(await Run(level, Charms(multiplier: "return (x, y) => x * factor;")));

        var error = Assert.Single(result.Errors);
        Assert.NotNull(error.Line);
        Assert.Contains("does not take 2 arguments", error.Message);
        Assert.NotNull(error.Explanation);
        Assert.Contains("2", error.Explanation!.En);
    }

    [Fact]
    public async Task Level21_MultiplierReturningAFuncOfLongs_IsToldTheReturnType()
    {
        var level = Find("21-lambdas");
        var code = Charms(multiplier: "return x => x * factor;", multiplierType: "Func<long, long>");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome("Charms.Multiplier returns", "Func<int, int>", "Func<long, long>"), result.Checks);
        Assert.Contains(new CheckOutcome(MultiplierThreeCase, "12", "Multiplier must return Func<int, int>"), result.Checks);
    }

    [Fact]
    public async Task Level21_MultiplierReturningACustomDelegate_IsToldTheReturnType()
    {
        var level = Find("21-lambdas");
        var code = "delegate int Times(int x);\n\n" + Charms(multiplierType: "Times");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome("Charms.Multiplier returns", "Func<int, int>", "Times"), result.Checks);
        Assert.Contains(new CheckOutcome(TwoMultipliersCase, "6", "Multiplier must return Func<int, int>"), result.Checks);
    }

    [Fact]
    public async Task Level21_MultiplierReturningNull_IsReported()
    {
        var level = Find("21-lambdas");

        var result = Assert.IsType<ChecksFailed>(await Run(level, Charms(multiplier: "return null!;")));

        Assert.Contains(new CheckOutcome(MultiplierThreeCase, "12", "Multiplier returned null instead of a function"), result.Checks);
    }

    [Fact]
    public async Task Level21_MultiplierTakingALong_IsToldItMustTakeAnInt()
    {
        var level = Find("21-lambdas");
        var code = Charms().Replace("Multiplier(int factor)", "Multiplier(long factor)").Replace("x * factor", "(int)(x * factor)");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome("Charms.Multiplier returns", "Func<int, int>", "Multiplier must take an int"), result.Checks);
    }

    [Fact]
    public async Task Level21_MultiplierBesideAnOverloadOfAnotherShape_Passes()
    {
        var level = Find("21-lambdas");
        var code = Charms(extra: "\n    public static Func<int, int> Multiplier(string name) { return x => x; }\n");

        Assert.IsType<Passed>(await Run(level, code));
    }

    [Fact]
    public async Task Level21_InstanceMultiplier_IsToldItMustBeStatic()
    {
        var level = Find("21-lambdas");
        var code = Charms().Replace("static class Charms", "class Charms").Replace("public static Func<int, int> Multiplier", "public Func<int, int> Multiplier");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome(MultiplierThreeCase, "12", "Multiplier must be static"), result.Checks);
        Assert.Contains(new CheckOutcome("typeof(Charms)", "static class", "class"), result.Checks);
    }

    [Fact]
    public async Task Level21_PrivateMultiplier_IsToldItMustBePublic()
    {
        var level = Find("21-lambdas");
        var code = Charms().Replace("public static Func<int, int> Multiplier", "static Func<int, int> Multiplier");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome(MultiplierThreeCase, "12", "Multiplier must be public"), result.Checks);
    }

    [Fact]
    public async Task Level21_GenericMultiplier_IsToldItMustNotBeGeneric()
    {
        var level = Find("21-lambdas");
        var code = Charms().Replace("Multiplier(int factor)", "Multiplier<T>(int factor)");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome(MultiplierThreeCase, "12", "Multiplier must not be generic"), result.Checks);
    }

    [Fact]
    public async Task Level21_MultiplierMissing_IsReported()
    {
        var level = Find("21-lambdas");
        var code = Charms().Replace("Multiplier", "Scale");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome("Charms.Multiplier returns", "Func<int, int>", "no Multiplier"), result.Checks);
    }

    [Fact]
    public async Task Level21_CharmsMissing_IsReported()
    {
        var level = Find("21-lambdas");
        var code = Charms(header: "static class Spells");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome("typeof(Charms)", "static class", "no Charms"), result.Checks);
        Assert.Contains(new CheckOutcome(MultiplierThreeCase, "12", "no Charms"), result.Checks);
    }

    [Fact]
    public async Task Level21_GenericCharms_IsToldItMustNotBeGeneric()
    {
        var level = Find("21-lambdas");
        var code = Charms(header: "static class Charms<T>");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome("typeof(Charms)", "static class", "Charms must not be generic"), result.Checks);
    }

    [Fact]
    public async Task Level21_AboveWithGreaterOrEqual_IsRejected()
    {
        var level = Find("21-lambdas");

        var result = Assert.IsType<ChecksFailed>(await Run(level, Charms(above: "return x => x >= limit;")));

        Assert.Contains(new CheckOutcome("Charms.Above(10)(10)", "false", "true"), result.Checks);
    }

    [Fact]
    public async Task Level21_AboveWithLessThan_IsRejected()
    {
        var level = Find("21-lambdas");

        var result = Assert.IsType<ChecksFailed>(await Run(level, Charms(above: "return x => x < limit;")));

        Assert.Contains(new CheckOutcome("Charms.Above(10)(11)", "true", "false"), result.Checks);
    }

    [Fact]
    public async Task Level21_AboveIgnoringTheLimit_IsRejected()
    {
        var level = Find("21-lambdas");

        var result = Assert.IsType<ChecksFailed>(await Run(level, Charms(above: "return x => x > 10;")));

        Assert.Contains(new CheckOutcome(TwoLimitsCase, "false", "true"), result.Checks);
    }

    [Fact]
    public async Task Level21_AboveKeepingTheLimitInAStaticField_IsRejected()
    {
        var level = Find("21-lambdas");
        var code = Charms(above: "last = limit; return x => x > last;", extra: "\n    private static int last;\n");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome("var low = Charms.Above(10); var high = Charms.Above(100); low(50)", "true", "false"), result.Checks);
    }

    [Fact]
    public async Task Level21_AboveReturningAnIntFunction_IsToldTheReturnType()
    {
        var level = Find("21-lambdas");
        var code = Charms().Replace("Func<int, bool> Above(int limit) { return x => x > limit; }", "Func<int, int> Above(int limit) { return x => x; }");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome("Charms.Above returns", "Func<int, bool>", "Func<int, int>"), result.Checks);
    }

    [Fact]
    public async Task Level21_ApplyNotCallingTheFunction_IsRejected()
    {
        var level = Find("21-lambdas");
        var code = Charms(apply: "var result = new List<int>(); foreach (var item in items) { result.Add(item); } return result;");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome("Charms.Apply({ 1, 2, 3 }, Charms.Multiplier(2))", "{ 2, 4, 6 }", "{ 1, 2, 3 }"), result.Checks);
        Assert.Contains(new CheckOutcome(CallsCase, "3", "0"), result.Checks);
    }

    [Fact]
    public async Task Level21_ApplyChangingTheInputList_IsRejected()
    {
        var level = Find("21-lambdas");
        var code = Charms(apply: "for (var i = 0; i < items.Count; i++) { items[i] = f(items[i]); } return items;");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome(InputCase, "{ 1, 2, 3 }", "{ 2, 4, 6 }"), result.Checks);
        Assert.Contains(new CheckOutcome(SameListCase, "false", "true"), result.Checks);
    }

    [Fact]
    public async Task Level21_ApplyReturningTheInputListUntouched_IsRejected()
    {
        var level = Find("21-lambdas");

        var result = Assert.IsType<ChecksFailed>(await Run(level, Charms(apply: "return items;")));

        Assert.Contains(new CheckOutcome(SameListCase, "false", "true"), result.Checks);
        Assert.Contains(new CheckOutcome(CallsCase, "3", "0"), result.Checks);
    }

    [Fact]
    public async Task Level21_ApplyCallingTheFunctionTwicePerItem_IsRejected()
    {
        var level = Find("21-lambdas");
        var code = Charms(apply: "var result = new List<int>(); foreach (var item in items) { f(item); result.Add(f(item)); } return result;");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome(CallsCase, "3", "6"), result.Checks);
    }

    [Fact]
    public async Task Level21_ApplyGoingBackwards_IsRejected()
    {
        var level = Find("21-lambdas");
        var code = Charms(apply: "var result = new List<int>(); for (var i = items.Count - 1; i >= 0; i--) { result.Insert(0, f(items[i])); } return result;");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome(SeenCase, "{ 4, 5, 6 }", "{ 6, 5, 4 }"), result.Checks);
        Assert.Contains(new CheckOutcome("Charms.Apply({ 1, 2, 3 }, Charms.Multiplier(2))", "{ 2, 4, 6 }", "{ 2, 4, 6 }"), result.Checks);
    }

    [Fact]
    public async Task Level21_ApplySkippingTheLastItem_IsRejected()
    {
        var level = Find("21-lambdas");
        var code = Charms(apply: "var result = new List<int>(); for (var i = 0; i < items.Count - 1; i++) { result.Add(f(items[i])); } return result;");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome(CallsCase, "3", "2"), result.Checks);
    }

    [Fact]
    public async Task Level21_ApplyWithoutTheFunctionParameter_IsToldTheParameters()
    {
        var level = Find("21-lambdas");
        var code = Charms(apply: "return items;", applyParameters: "List<int> items");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome("Charms.Apply parameters", "List<int>, Func<int, int>", "List<int>"), result.Checks);
        Assert.Contains(new CheckOutcome(CallsCase, "3", "Apply must take a List<int> and a Func<int, int>"), result.Checks);
    }

    [Fact]
    public async Task Level21_ApplyTakingAConverter_IsToldTheParameters()
    {
        var level = Find("21-lambdas");
        var code = Charms(apply: "return items.ConvertAll(f);", applyParameters: "List<int> items, Converter<int, int> f");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome("Charms.Apply parameters", "List<int>, Func<int, int>", "List<int>, Converter<int, int>"), result.Checks);
    }

    [Fact]
    public async Task Level21_ApplyReturningAnEnumerable_IsToldTheReturnType()
    {
        var level = Find("21-lambdas");
        var code = Charms(apply: "return items.Select(f);", applyType: "IEnumerable<int>");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome("Charms.Apply returns", "List<int>", "IEnumerable<int>"), result.Checks);
        Assert.Contains(new CheckOutcome(CallsCase, "3", "Apply must return List<int>"), result.Checks);
    }

    [Fact]
    public async Task Level21_GenericApply_IsToldItMustNotBeGeneric()
    {
        var level = Find("21-lambdas");
        var code = Charms(apply: "return new List<int>();").Replace("Apply(", "Apply<T>(");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome(CallsCase, "3", "Apply must not be generic"), result.Checks);
    }

    [Fact]
    public async Task Level21_ApplyWithAStatementLambdaAndMethodGroups_Passes()
    {
        var level = Find("21-lambdas");
        var code = Charms(
            multiplier: "return x => { var product = x * factor; return product; };",
            above: "return (int x) => x > limit;",
            apply: "return items.ConvertAll(item => f(item));");

        Assert.IsType<Passed>(await Run(level, code));
    }

    [Fact]
    public async Task Level21_FunctionThatThrows_IsReportedAsThrows()
    {
        var level = Find("21-lambdas");

        var result = Assert.IsType<ChecksFailed>(await Run(level, Charms(multiplier: "return x => throw new InvalidOperationException();")));

        Assert.Contains(new CheckOutcome(MultiplierThreeCase, "12", "throws InvalidOperationException"), result.Checks);
    }

    [Fact]
    public async Task Level21_FunctionThatCallsItselfThroughACapturedVariable_EndsInInfiniteRecursionAndTheServerSurvives()
    {
        var level = Find("21-lambdas");
        var code = Charms(multiplier: "Func<int, int>? self = null; self = x => self!(x); return self;");

        var result = Assert.IsType<RuntimeError>(await Run(level, code));

        Assert.Contains("itself", result.Explanation.En);
        Assert.IsType<Passed>(await Run(level, level.Solution));
    }

    [Fact]
    public async Task Level21_LambdaThatCallsItsOwnMethod_EndsInInfiniteRecursion()
    {
        var level = Find("21-lambdas");

        Assert.IsType<RuntimeError>(await Run(level, Charms(above: "return x => Above(limit)(x);")));
        Assert.IsType<Passed>(await Run(level, level.Solution));
    }

    [Fact]
    public async Task Level21_ApplyCallingItself_EndsInInfiniteRecursion()
    {
        var level = Find("21-lambdas");

        Assert.IsType<RuntimeError>(await Run(level, Charms(apply: "return Apply(items, f);")));
        Assert.IsType<Passed>(await Run(level, level.Solution));
    }

    [Fact]
    public async Task Level21_ReturnedFunctionLoopingForever_TimesOut()
    {
        var level = Find("21-lambdas");

        Assert.IsType<TimedOut>(await Run(level, Charms(multiplier: "return x => { while (true) { } };")));
        Assert.IsType<Passed>(await Run(level, level.Solution));
    }

    [Theory]
    [InlineData("Rang(times);")]
    [InlineData("Rang.Invoke(times);")]
    [InlineData("Rang?.Invoke(times);")]
    public async Task Level20_RangAsAnEventWithoutTheInt_RaisedWithTheInt_IsExplained(string raise)
    {
        var level = Find("20-events");
        var code = Bell(rang: "public event Action? Rang;", ring: raise);

        var result = Assert.IsType<CompilationFailed>(await Run(level, code));

        var error = Assert.Single(result.Errors);
        Assert.NotNull(error.Line);
        Assert.Equal("\"Rang\" is an Action: it takes no values. To send an int, use Action<int>.", error.Explanation!.En);
        Assert.Equal("\"Rang\" é um Action: não leva valores. Para enviar um int, usa Action<int>.", error.Explanation.Pt);
    }

    private const string Outer = "class Outer<T>\n{\n    public class In { }\n\n    public delegate void D(int x);\n}\n\n";

    [Fact]
    public async Task Level20_RangOfATypeNestedInAGenericClass_IsToldItsTypeWithoutFailing()
    {
        var level = Find("20-events");
        var code = Outer + Bell(rang: "public event Outer<int>.D? Rang;", ring: "Rang?.Invoke(times);");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome("typeof(Bell).Rang type", "Action<int>", "D"), result.Checks);
        Assert.Contains(new CheckOutcome(OneSubscriberCase, "{ 3 }", "Rang must be an Action<int> event"), result.Checks);
    }

    [Fact]
    public async Task Level20_RangFieldOfATypeNestedInAGenericClass_IsToldItsTypeWithoutFailing()
    {
        var level = Find("20-events");
        var code = Outer + Bell(rang: "public Outer<int>.In? Rang;", ring: "");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome("typeof(Bell).Rang type", "Action<int>", "In"), result.Checks);
        Assert.Contains(new CheckOutcome("typeof(Bell).Rang", "event", "field"), result.Checks);
    }

    [Fact]
    public async Task Level20_RingTakingATypeNestedInAGenericClass_IsToldItsParametersWithoutFailing()
    {
        var level = Find("20-events");
        var code = Outer + Bell(ring: "", ringSignature: "public void Ring(Outer<int>.In times)");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome("Bell.Ring parameters", "int", "In"), result.Checks);
    }

    [Fact]
    public async Task Level20_RangHiddenByTheDerivedBell_IsToldItCannotBeUsed()
    {
        var level = Find("20-events");
        var code = "class Base\n{\n    public Action<int>? Rang { get; set; }\n}\n\n"
            + Bell(header: "class Bell : Base", rang: "public new Func<int>? Rang { get; set; }", ring: "");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome("typeof(Bell).Rang", "event", "Rang is declared twice (new)"), result.Checks);
        Assert.Contains(new CheckOutcome(OneSubscriberCase, "{ 3 }", "Rang is declared twice (new)"), result.Checks);
    }

    [Fact]
    public async Task Level20_RingReturningASpan_IsToldItMustNotReturnARefStruct()
    {
        var level = Find("20-events");
        var code = Bell(ring: "Rang?.Invoke(times); return default;", ringSignature: "public Span<int> Ring(int times)");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome(OneSubscriberCase, "{ 3 }", "Ring must not return a ref struct"), result.Checks);
    }

    [Fact]
    public async Task Level20_BellAsARefStruct_IsToldItMustNotBeOne()
    {
        var level = Find("20-events");
        var code = "ref struct Bell\n{\n    public void Ring(int times) { }\n}";

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome(OneSubscriberCase, "{ 3 }", "Bell must not be a ref struct"), result.Checks);
    }

    [Fact]
    public async Task Level20_NoOpSubscriberInTheConstructor_Passes()
    {
        var level = Find("20-events");
        var code = Bell(rang: "public event Action<int> Rang;", ring: "Rang.Invoke(times);", extra: "\n    public Bell() { Rang += n => { }; }\n");

        Assert.IsType<Passed>(await Run(level, code));
    }

    [Fact]
    public async Task Level20_EventInitialisedWithAnEmptyDelegate_Passes()
    {
        var level = Find("20-events");
        var code = Bell(rang: "public event Action<int> Rang = delegate { };", ring: "Rang(times);");

        Assert.IsType<Passed>(await Run(level, code));
    }

    private const string OuterInt = "class Outer<T>\n{\n    public class In { }\n\n    public delegate int D(int x);\n}\n\n";

    [Fact]
    public async Task Level21_MultiplierReturningATypeNestedInAGenericClass_IsToldTheReturnTypeWithoutFailing()
    {
        var level = Find("21-lambdas");
        var code = OuterInt + Charms(multiplierType: "Outer<int>.In", multiplier: "return new Outer<int>.In();");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome("Charms.Multiplier returns", "Func<int, int>", "In"), result.Checks);
    }

    [Fact]
    public async Task Level21_ApplyTakingATypeNestedInAGenericClass_IsToldTheParametersWithoutFailing()
    {
        var level = Find("21-lambdas");
        var code = OuterInt + Charms(applyParameters: "List<int> items, Outer<int>.In f", apply: "return items;");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome("Charms.Apply parameters", "List<int>, Func<int, int>", "List<int>, In"), result.Checks);
    }

    [Fact]
    public async Task Level21_ApplyTakingADelegateNestedInAGenericClass_IsToldTheParametersWithoutFailing()
    {
        var level = Find("21-lambdas");
        var code = OuterInt + Charms(applyParameters: "List<int> items, Outer<int>.D f", apply: "return items;");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome("Charms.Apply parameters", "List<int>, Func<int, int>", "List<int>, D"), result.Checks);
    }

    [Fact]
    public async Task Level21_CallingTheFunctionWithTwoValues_IsExplained()
    {
        var level = Find("21-lambdas");
        var code = Charms(apply: "var result = new List<int>(); foreach (var i in items) { result.Add(f(i, i)); } return result;");

        var result = Assert.IsType<CompilationFailed>(await Run(level, code));

        var error = Assert.Single(result.Errors);
        Assert.Equal("\"f\" is a Func<int, int>: it takes 1 value.", error.Explanation!.En);
        Assert.Equal("\"f\" é um Func<int, int>: leva 1 valor.", error.Explanation.Pt);
    }

    [Fact]
    public async Task Level19_BrewTakingATypeNestedInAGenericClass_IsToldTheSignatureWithoutFailing()
    {
        var level = Find("19-delegates");
        var code = Cauldron(
            "return 0;",
            parameters: "Brew brew, int power",
            brew: "class Outer<T>\n{\n    public class Item { }\n}\n\ndelegate int Brew(Outer<int>.Item power);\n\n");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome("typeof(Brew) signature", "int (int)", "int (Item)"), result.Checks);
    }

    [Fact]
    public async Task Level18_TakeReturningATypeNestedInAGenericClass_IsToldItsTypeWithoutFailing()
    {
        var level = Find("18-generics");
        var flask = "class Outer<T>\n{\n    public class Item { }\n}\n\nclass Flask<T>\n{\n    public bool IsEmpty { get; private set; } = true;\n\n    public void Put(T value) { IsEmpty = false; }\n\n    public Outer<int>.Item Take() { return new Outer<int>.Item(); }\n}\n\n";

        var result = Assert.IsType<ChecksFailed>(await Run(level, Flasks(flask)));

        Assert.Contains(new CheckOutcome("typeof(Flask<>).Take returns", "T", "Item"), result.Checks);
    }

    [Fact]
    public async Task Level21_ApplyReturningNull_IsToldItReturnedNoList()
    {
        var level = Find("21-lambdas");

        var result = Assert.IsType<ChecksFailed>(await Run(level, Charms(apply: "return null!;")));

        Assert.Contains(new CheckOutcome(CallsCase, "3", "Apply returned null instead of a list"), result.Checks);
    }

    [Theory]
    [InlineData("Multiplier", "12", MultiplierThreeCase)]
    [InlineData("Above", "true", "Charms.Above(10)(11)")]
    public async Task Level21_FunctionNameUsedForAField_IsToldItMustBeAMethod(string name, string expected, string checkCase)
    {
        var level = Find("21-lambdas");
        var code = Charms().Replace("Func<int, int> Multiplier(int factor)", "Func<int, int> Scale(int factor)")
            .Replace("Func<int, bool> Above(int limit)", "Func<int, bool> Beyond(int limit)")
            .Replace("\n}", "\n    public static int " + name + ";\n}");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome(checkCase, expected, name + " must be a method"), result.Checks);
    }

    private const string StrongBody = "return items.Where(item => item.Power >= 5).Select(item => item.Name).OrderBy(name => name).ToList();";

    private const string TotalBody = "return items.Sum(item => item.Power);";

    private const string CountBody = "return items.GroupBy(item => item.Kind).ToDictionary(group => group.Key, group => group.Count());";

    private static string Alchemy(
        string strong = StrongBody,
        string total = TotalBody,
        string count = CountBody,
        string strongType = "List<string>",
        string countType = "Dictionary<string, int>",
        string strongParameters = "List<Ingredient> items",
        string header = "static class Alchemy",
        string extra = "") =>
        header + "\n{\n    public static " + strongType + " StrongNames(" + strongParameters + ") { " + strong + " }\n\n"
        + "    public static int TotalPower(List<Ingredient> items) { " + total + " }\n\n"
        + "    public static " + countType + " CountByKind(List<Ingredient> items) { " + count + " }\n" + extra + "}";

    private const string LoopSolution = """
        static class Alchemy
        {
            public static List<string> StrongNames(List<Ingredient> items)
            {
                var names = new List<string>();
                foreach (var item in items)
                {
                    if (item.Power >= 5)
                    {
                        names.Add(item.Name);
                    }
                }

                names.Sort();
                return names;
            }

            public static int TotalPower(List<Ingredient> items)
            {
                var total = 0;
                foreach (var item in items)
                {
                    total += item.Power;
                }

                return total;
            }

            public static Dictionary<string, int> CountByKind(List<Ingredient> items)
            {
                var counts = new Dictionary<string, int>();
                foreach (var item in items)
                {
                    counts[item.Kind] = counts.GetValueOrDefault(item.Kind) + 1;
                }

                return counts;
            }
        }
        """;

    private const string MixedList = "{ rose:5:herb, iron:3:metal, ash:8:herb, gold:9:metal }";

    private const string StrongMixedCase = "Alchemy.StrongNames(" + MixedList + ")";

    private const string CountMixedCase = "Alchemy.CountByKind(" + MixedList + ")";

    private const string TotalMixedCase = "Alchemy.TotalPower(" + MixedList + ")";

    private const string AshGoldRose = "{ \"ash\", \"gold\", \"rose\" }";

    private const string HerbMetalTwoEach = "{ \"herb\": 2, \"metal\": 2 }";

    [Fact]
    public async Task Level22_Solution_RunsTheTwentySixChecksAtTheStarLimit()
    {
        var level = Find("22-linq");

        var result = Assert.IsType<Passed>(await Run(level, level.Solution));

        Assert.Equal(26, result.Checks.Count);
        Assert.Equal(
            ["static class", "List<string>", "int", "Dictionary<string, int>"],
            result.Checks.Take(4).Select(check => check.Expected));
        Assert.Equal(3, level.MaxStatementsForThreeStars);
        Assert.Equal(3, result.StatementCount);
    }

    [Fact]
    public async Task Level22_LoopSolution_PassesButNeedsMoreStatementsThanTheStarLimit()
    {
        var level = Find("22-linq");

        var result = Assert.IsType<Passed>(await Run(level, LoopSolution));

        Assert.True(result.StatementCount > level.MaxStatementsForThreeStars, $"{result.StatementCount} statements");
    }

    [Fact]
    public async Task Level22_Starter_FailsBecauseTheMethodsReturnNothingUseful()
    {
        var level = Find("22-linq");

        var result = Assert.IsType<ChecksFailed>(await Run(level, level.StarterCode));

        Assert.Contains(new CheckOutcome(StrongMixedCase, AshGoldRose, "{ }"), result.Checks);
        Assert.Contains(new CheckOutcome(TotalMixedCase, "25", "0"), result.Checks);
    }

    [Fact]
    public async Task Level22_FilterWithStrictlyGreaterThanFive_IsRejected()
    {
        var level = Find("22-linq");
        var code = Alchemy(strong: StrongBody.Replace(">= 5", "> 5"));

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome("Alchemy.StrongNames({ zinc:5:metal })", "{ \"zinc\" }", "{ }"), result.Checks);
        Assert.Contains(new CheckOutcome(StrongMixedCase, AshGoldRose, "{ \"ash\", \"gold\" }"), result.Checks);
    }

    [Fact]
    public async Task Level22_NamesNotSorted_AreRejected()
    {
        var level = Find("22-linq");
        var code = Alchemy(strong: StrongBody.Replace(".OrderBy(name => name)", ""));

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome(StrongMixedCase, AshGoldRose, "{ \"rose\", \"ash\", \"gold\" }"), result.Checks);
    }

    [Fact]
    public async Task Level22_NamesSortedDescending_AreRejected()
    {
        var level = Find("22-linq");
        var code = Alchemy(strong: StrongBody.Replace("OrderBy", "OrderByDescending"));

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome(StrongMixedCase, AshGoldRose, "{ \"rose\", \"gold\", \"ash\" }"), result.Checks);
    }

    [Fact]
    public async Task Level22_RepeatedNamesMadeUnique_AreRejected()
    {
        var level = Find("22-linq");
        var code = Alchemy(strong: StrongBody.Replace(".OrderBy", ".Distinct().OrderBy"));

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(
            new CheckOutcome("Alchemy.StrongNames({ sage:6:herb, sage:5:herb, moss:1:herb, sage:7:metal })", "{ \"sage\", \"sage\", \"sage\" }", "{ \"sage\" }"),
            result.Checks);
    }

    [Fact]
    public async Task Level22_NamesOfAllTheItems_AreRejected()
    {
        var level = Find("22-linq");
        var code = Alchemy(strong: StrongBody.Replace(".Where(item => item.Power >= 5)", ""));

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome("Alchemy.StrongNames({ moss:4:herb, iron:1:metal })", "{ }", "{ \"iron\", \"moss\" }"), result.Checks);
    }

    [Fact]
    public async Task Level22_TotalOfTheStrongItemsOnly_IsRejected()
    {
        var level = Find("22-linq");
        var code = Alchemy(total: "return items.Where(item => item.Power >= 5).Sum(item => item.Power);");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome(TotalMixedCase, "25", "22"), result.Checks);
    }

    [Fact]
    public async Task Level22_TotalThatCountsItemsInsteadOfAddingPower_IsRejected()
    {
        var level = Find("22-linq");

        var result = Assert.IsType<ChecksFailed>(await Run(level, Alchemy(total: "return items.Count;")));

        Assert.Contains(new CheckOutcome(TotalMixedCase, "25", "4"), result.Checks);
    }

    [Fact]
    public async Task Level22_TotalThatIgnoresTheItems_IsRejected()
    {
        var level = Find("22-linq");

        var result = Assert.IsType<ChecksFailed>(await Run(level, Alchemy(total: "return 25;")));

        Assert.Contains(new CheckOutcome("Alchemy.TotalPower({ })", "0", "25"), result.Checks);
        Assert.Contains(new CheckOutcome("Alchemy.TotalPower({ zinc:5:metal })", "5", "25"), result.Checks);
    }

    [Fact]
    public async Task Level22_CountingOnlyTheStrongKinds_IsRejected()
    {
        var level = Find("22-linq");
        var code = Alchemy(count: "return items.Where(item => item.Power >= 5).GroupBy(item => item.Kind).ToDictionary(group => group.Key, group => group.Count());");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome(CountMixedCase, HerbMetalTwoEach, "{ \"herb\": 2, \"metal\": 1 }"), result.Checks);
        Assert.Contains(new CheckOutcome("Alchemy.CountByKind({ moss:4:herb, iron:1:metal })", "{ \"herb\": 1, \"metal\": 1 }", "{ }"), result.Checks);
    }

    [Fact]
    public async Task Level22_CountingTheKindsOnce_IsRejected()
    {
        var level = Find("22-linq");
        var code = Alchemy(count: "return items.Select(item => item.Kind).Distinct().ToDictionary(kind => kind, kind => 1);");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome(CountMixedCase, HerbMetalTwoEach, "{ \"herb\": 1, \"metal\": 1 }"), result.Checks);
    }

    [Fact]
    public async Task Level22_AddingThePowerPerKindInsteadOfCountingItems_IsRejected()
    {
        var level = Find("22-linq");
        var code = Alchemy(count: "return items.GroupBy(item => item.Kind).ToDictionary(group => group.Key, group => group.Sum(item => item.Power));");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome(CountMixedCase, HerbMetalTwoEach, "{ \"herb\": 13, \"metal\": 12 }"), result.Checks);
    }

    [Fact]
    public async Task Level22_DictionaryFilledInAnotherOrder_Passes()
    {
        var level = Find("22-linq");
        var code = Alchemy(count: "return items.GroupBy(item => item.Kind).OrderByDescending(group => group.Key).ToDictionary(group => group.Key, group => group.Count());");

        Assert.IsType<Passed>(await Run(level, code));
    }

    [Fact]
    public async Task Level22_SortingTheInputListInPlace_IsRejected()
    {
        var level = Find("22-linq");
        var code = Alchemy(strong: "items.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name)); " + StrongBody);

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(
            new CheckOutcome(
                "var items = " + MixedList + "; Alchemy.StrongNames(items); items",
                "{ rose:5:herb, iron:3:metal, ash:8:herb, gold:9:metal }",
                "{ ash:8:herb, gold:9:metal, iron:3:metal, rose:5:herb }"),
            result.Checks);
    }

    [Fact]
    public async Task Level22_RemovingTheWeakItemsFromTheInput_IsRejected()
    {
        var level = Find("22-linq");
        var code = Alchemy(total: "items.RemoveAll(item => item.Power < 5); " + TotalBody);

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(
            new CheckOutcome(
                "var items = " + MixedList + "; Alchemy.TotalPower(items); Alchemy.CountByKind(items); items",
                "{ rose:5:herb, iron:3:metal, ash:8:herb, gold:9:metal }",
                "{ rose:5:herb, ash:8:herb, gold:9:metal }"),
            result.Checks);
    }

    [Fact]
    public async Task Level22_ReturningAListKeptBetweenCalls_IsRejected()
    {
        var level = Find("22-linq");
        var code = Alchemy(
            strong: "return cached ??= " + StrongBody.Replace("return ", "").TrimEnd(';') + ";",
            extra: "\n    private static List<string>? cached;\n");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(
            new CheckOutcome(
                "var items = " + MixedList + "; var names = Alchemy.StrongNames(items); names.Add(\"x\"); Alchemy.StrongNames(items)",
                AshGoldRose,
                "{ \"ash\", \"gold\", \"rose\", \"x\" }"),
            result.Checks);
    }

    [Fact]
    public async Task Level22_ReturningADictionaryKeptBetweenCalls_IsRejected()
    {
        var level = Find("22-linq");
        var code = Alchemy(
            count: "return cached ??= " + CountBody.Replace("return ", "").TrimEnd(';') + ";",
            extra: "\n    private static Dictionary<string, int>? cached;\n");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(
            new CheckOutcome(
                "var items = " + MixedList + "; var counts = Alchemy.CountByKind(items); counts[\"herb\"] = 9; Alchemy.CountByKind(items)",
                HerbMetalTwoEach,
                "{ \"herb\": 9, \"metal\": 2 }"),
            result.Checks);
    }

    [Fact]
    public async Task Level22_WhereWithoutToList_IsToldTheReturnType()
    {
        var level = Find("22-linq");
        var code = Alchemy(
            strong: "return items.Where(item => item.Power >= 5).Select(item => item.Name).OrderBy(name => name);",
            strongType: "IEnumerable<string>");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome("Alchemy.StrongNames returns", "List<string>", "IEnumerable<string>"), result.Checks);
        Assert.Contains(new CheckOutcome(StrongMixedCase, AshGoldRose, "StrongNames must return List<string>"), result.Checks);
    }

    [Fact]
    public async Task Level22_WhereWithoutToListInAListMethod_IsExplainedAtCompileTime()
    {
        var level = Find("22-linq");
        var code = Alchemy(strong: "return items.Where(item => item.Power >= 5).Select(item => item.Name).OrderBy(name => name);");

        var result = Assert.IsType<CompilationFailed>(await Run(level, code));

        var error = Assert.Single(result.Errors);
        Assert.NotNull(error.Line);
        Assert.Contains("Cannot implicitly convert type", error.Message);
        Assert.Contains("List<string>", error.Message);
        Assert.NotNull(error.Explanation);
    }

    [Fact]
    public async Task Level22_DictionaryWithTheWrongValueType_IsToldTheReturnType()
    {
        var level = Find("22-linq");
        var code = Alchemy(
            count: "return items.GroupBy(item => item.Kind).ToDictionary(group => group.Key, group => (long)group.Count());",
            countType: "Dictionary<string, long>");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome("Alchemy.CountByKind returns", "Dictionary<string, int>", "Dictionary<string, long>"), result.Checks);
        Assert.Contains(new CheckOutcome(CountMixedCase, HerbMetalTwoEach, "CountByKind must return Dictionary<string, int>"), result.Checks);
    }

    [Fact]
    public async Task Level22_LambdaWithTheWrongNumberOfParameters_IsExplained()
    {
        var level = Find("22-linq");
        var code = Alchemy(total: "return items.Sum((item, other) => item.Power);");

        var result = Assert.IsType<CompilationFailed>(await Run(level, code));

        var error = Assert.Single(result.Errors);
        Assert.NotNull(error.Line);
        Assert.Contains("does not take 2 arguments", error.Message);
        Assert.NotNull(error.Explanation);
        Assert.Contains("2", error.Explanation!.En);
    }

    [Fact]
    public async Task Level22_StrongNamesWithAnotherParameter_IsToldWhatItMustTake()
    {
        var level = Find("22-linq");
        var code = Alchemy(strongParameters: "List<Ingredient> items, int minimum");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome("Alchemy.StrongNames returns", "List<string>", "StrongNames must take a List<Ingredient>"), result.Checks);
        Assert.Contains(new CheckOutcome(StrongMixedCase, AshGoldRose, "StrongNames must take a List<Ingredient>"), result.Checks);
    }

    [Fact]
    public async Task Level22_StrongNamesBesideAnOverloadOfAnotherShape_Passes()
    {
        var level = Find("22-linq");
        var code = Alchemy(extra: "\n    public static List<string> StrongNames(string kind) { return new List<string>(); }\n");

        Assert.IsType<Passed>(await Run(level, code));
    }

    [Fact]
    public async Task Level22_InstanceMethodInAClass_IsToldItMustBeStatic()
    {
        var level = Find("22-linq");
        var code = Alchemy(header: "class Alchemy").Replace("public static int TotalPower", "public int TotalPower");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome(TotalMixedCase, "25", "TotalPower must be static"), result.Checks);
        Assert.Contains(new CheckOutcome("typeof(Alchemy)", "static class", "class"), result.Checks);
    }

    [Fact]
    public async Task Level22_PrivateAndGenericMethods_AreToldWhatIsWrong()
    {
        var level = Find("22-linq");
        var code = Alchemy()
            .Replace("public static int TotalPower", "static int TotalPower")
            .Replace("CountByKind(", "CountByKind<T>(");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome(TotalMixedCase, "25", "TotalPower must be public"), result.Checks);
        Assert.Contains(new CheckOutcome(CountMixedCase, HerbMetalTwoEach, "CountByKind must not be generic"), result.Checks);
    }

    [Fact]
    public async Task Level22_MethodMissingAndAlchemyMissing_AreReported()
    {
        var level = Find("22-linq");

        var missingMethod = Assert.IsType<ChecksFailed>(await Run(level, Alchemy().Replace("TotalPower", "Sum")));
        var missingClass = Assert.IsType<ChecksFailed>(await Run(level, Alchemy(header: "static class Potions")));

        Assert.Contains(new CheckOutcome("Alchemy.TotalPower returns", "int", "no TotalPower"), missingMethod.Checks);
        Assert.Contains(new CheckOutcome("typeof(Alchemy)", "static class", "no Alchemy"), missingClass.Checks);
        Assert.Contains(new CheckOutcome(TotalMixedCase, "25", "no Alchemy"), missingClass.Checks);
    }

    [Fact]
    public async Task Level22_GenericAlchemy_IsToldItMustNotBeGeneric()
    {
        var level = Find("22-linq");

        var result = Assert.IsType<ChecksFailed>(await Run(level, Alchemy(header: "static class Alchemy<T>")));

        Assert.Contains(new CheckOutcome("typeof(Alchemy)", "static class", "Alchemy must not be generic"), result.Checks);
    }

    [Fact]
    public async Task Level22_PropertyNamedLikeAMethod_IsToldItMustBeAMethod()
    {
        var level = Find("22-linq");
        var code = Alchemy().Replace("public static int TotalPower(List<Ingredient> items) { " + TotalBody + " }", "public static int TotalPower => 0;");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome("Alchemy.TotalPower returns", "int", "TotalPower must be a method"), result.Checks);
    }

    [Fact]
    public async Task Level22_MethodThatThrows_IsReportedAsThrows()
    {
        var level = Find("22-linq");

        var result = Assert.IsType<ChecksFailed>(await Run(level, Alchemy(total: "return items.First().Power;")));

        Assert.Contains(new CheckOutcome("Alchemy.TotalPower({ })", "0", "throws InvalidOperationException"), result.Checks);
    }

    [Fact]
    public async Task Level22_MethodsReturningNull_AreShownAsNull()
    {
        var level = Find("22-linq");
        var code = Alchemy(strong: "return null!;", count: "return null!;");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome(StrongMixedCase, AshGoldRose, "null"), result.Checks);
        Assert.Contains(new CheckOutcome(CountMixedCase, HerbMetalTwoEach, "null"), result.Checks);
    }

    [Fact]
    public async Task Level22_PlayerDeclaringIngredient_IsToldTheLevelGivesIt()
    {
        var level = Find("22-linq");

        var rejected = Assert.IsType<CodeRejected>(await Run(level, "class Ingredient { }\n\n" + level.Solution));

        Assert.Equal(1, rejected.Line);
        Assert.Equal("\"Ingredient\" is already given by the level: use it, don't declare it.", rejected.Reason.En);
        Assert.Equal("\"Ingredient\" já é dado pelo nível: usa-o, não o declares.", rejected.Reason.Pt);
    }

    [Fact]
    public async Task Level22_IngredientNestedInAlchemy_IsToldTheLevelGivesIt()
    {
        var level = Find("22-linq");
        var code = Alchemy(extra: "\n    class Ingredient { }\n");

        var rejected = Assert.IsType<CodeRejected>(await Run(level, code));

        Assert.Contains("already given by the level", rejected.Reason.En);
    }

    [Theory]
    [InlineData("enum Alchemy { A }", "enum")]
    [InlineData("delegate int Alchemy(int x);", "delegate")]
    [InlineData("struct Alchemy { }", "struct")]
    public async Task Level22_AlchemyOfAnotherKind_IsShownWithItsKind(string header, string kind)
    {
        var level = Find("22-linq");

        var result = Assert.IsType<ChecksFailed>(await Run(level, header));

        Assert.Contains(new CheckOutcome("typeof(Alchemy)", "static class", kind), result.Checks);
    }

    [Fact]
    public async Task Level22_LambdaThatCallsItsOwnMethod_EndsInInfiniteRecursion()
    {
        var level = Find("22-linq");
        var code = Alchemy(total: "return items.Sum(item => TotalPower(items));");

        Assert.IsType<RuntimeError>(await Run(level, code));
        Assert.IsType<Passed>(await Run(level, level.Solution));
    }

    [Fact]
    public async Task Level22_LambdaLoopingForever_TimesOut()
    {
        var level = Find("22-linq");
        var code = Alchemy(strong: "return items.Where(item => { while (true) { } }).Select(item => item.Name).ToList();");

        Assert.IsType<TimedOut>(await Run(level, code));
        Assert.IsType<Passed>(await Run(level, level.Solution));
    }

    private const string RecordPotion = "record Potion(string Name, int Power);";

    private const string StrongArm = "        Potion { Power: >= 10 } potion => \"strong \" + potion.Name,\n";

    private const string WeakArm = "        Potion potion => \"weak \" + potion.Name,\n";

    private const string NumberArm = "        int number => \"number \" + number,\n";

    private const string NothingArm = "        null => \"nothing\",\n";

    private const string UnknownArm = "        _ => \"unknown\",\n";

    private const string AllArms = StrongArm + WeakArm + NumberArm + NothingArm + UnknownArm;

    private static string Oracle(string arms = AllArms, string signature = "public static string Describe(object? thing)", string header = "static class Oracle") =>
        header + "\n{\n    " + signature + " => thing switch\n    {\n" + arms + "    };\n}";

    private static string Recipes(string potion = RecordPotion, string oracle = "") =>
        potion + "\n\n" + (oracle.Length == 0 ? Oracle() : oracle);

    private const string ClassPotion = """
        class Potion
        {
            public Potion(string name, int power)
            {
                Name = name;
                Power = power;
            }

            public string Name { get; }

            public int Power { get; }
        }
        """;

    private const string StructPotion = """
        struct Potion
        {
            public Potion(string name, int power)
            {
                Name = name;
                Power = power;
            }

            public string Name { get; }

            public int Power { get; }
        }
        """;

    private const string IfElseSolution = """
        record Potion(string Name, int Power);

        static class Oracle
        {
            public static string Describe(object? thing)
            {
                if (thing is Potion potion)
                {
                    if (potion.Power >= 10)
                    {
                        return "strong " + potion.Name;
                    }

                    return "weak " + potion.Name;
                }

                if (thing is int number)
                {
                    return "number " + number;
                }

                if (thing is null)
                {
                    return "nothing";
                }

                return "unknown";
            }
        }
        """;

    private const string FixedOracle = "static class Oracle\n{\n    public static string Describe(object? thing) => \"unknown\";\n}";

    private const string TwoFireCase = "new Potion(\"Fire\", 3) == new Potion(\"Fire\", 3)";

    private const string StrongFireCase = "Oracle.Describe(new Potion(\"Fire\", 10))";

    private const string WeakFireCase = "Oracle.Describe(new Potion(\"Fire\", 9))";

    private const string NullCase = "Oracle.Describe(null)";

    private const string WithCase = "var p = new Potion(\"Fire\", 3); var q = p with { Power = 12 }; ";

    [Fact]
    public async Task Level23_Solution_RunsTheTwentyNineChecksAtTheStarLimit()
    {
        var level = Find("23-records");

        var result = Assert.IsType<Passed>(await Run(level, level.Solution));

        Assert.Equal(29, result.Checks.Count);
        Assert.Equal(
            ["record", "static class", "string (object)"],
            result.Checks.Take(3).Select(check => check.Expected));
        Assert.Equal(1, level.MaxStatementsForThreeStars);
        Assert.Equal(1, result.StatementCount);
    }

    [Fact]
    public async Task Level23_IfElseSolution_PassesButNeedsMoreStatementsThanTheStarLimit()
    {
        var level = Find("23-records");

        var result = Assert.IsType<Passed>(await Run(level, IfElseSolution));

        Assert.True(result.StatementCount > level.MaxStatementsForThreeStars, $"{result.StatementCount} statements");
    }

    [Fact]
    public async Task Level23_Starter_FailsBecausePotionIsAClassAndDescribeKnowsNothing()
    {
        var level = Find("23-records");

        var result = Assert.IsType<ChecksFailed>(await Run(level, level.StarterCode));

        Assert.Contains(new CheckOutcome("typeof(Potion)", "record", "class"), result.Checks);
        Assert.Contains(new CheckOutcome(TwoFireCase, "true", "false"), result.Checks);
        Assert.Contains(new CheckOutcome(WithCase + "q.Power", "12", "no with: Potion is not a record"), result.Checks);
        Assert.Contains(new CheckOutcome(NullCase, "\"nothing\"", "\"unknown\""), result.Checks);
    }

    [Fact]
    public async Task Level23_PotionAsAClass_IsToldItIsNotARecordAndEqualityFails()
    {
        var level = Find("23-records");

        var result = Assert.IsType<ChecksFailed>(await Run(level, Recipes(potion: ClassPotion)));

        Assert.Contains(new CheckOutcome("typeof(Potion)", "record", "class"), result.Checks);
        Assert.Contains(new CheckOutcome(TwoFireCase, "true", "false"), result.Checks);
        Assert.Contains(new CheckOutcome(WithCase + "q.Power", "12", "no with: Potion is not a record"), result.Checks);
        Assert.Contains(new CheckOutcome(StrongFireCase, "\"strong Fire\"", "\"strong Fire\""), result.Checks);
    }

    [Fact]
    public async Task Level23_PotionAsAClassWithItsOwnEquals_StillFailsTheShape()
    {
        var level = Find("23-records");
        var potion = ClassPotion.Replace("public int Power { get; }", "public int Power { get; }\n\n    public override bool Equals(object? other) => other is Potion p && p.Name == Name && p.Power == Power;\n\n    public override int GetHashCode() => Power;");

        var result = Assert.IsType<ChecksFailed>(await Run(level, Recipes(potion: potion)));

        Assert.Contains(new CheckOutcome("typeof(Potion)", "record", "class"), result.Checks);
    }

    [Fact]
    public async Task Level23_PotionAsAStruct_IsToldItIsAStructAndCannotUseWith()
    {
        var level = Find("23-records");

        var result = Assert.IsType<ChecksFailed>(await Run(level, Recipes(potion: StructPotion)));

        Assert.Contains(new CheckOutcome("typeof(Potion)", "record", "struct"), result.Checks);
        Assert.Contains(new CheckOutcome(WithCase + "q.Power", "12", "no with: use a record class"), result.Checks);
    }

    [Fact]
    public async Task Level23_PotionAsARecordStruct_IsToldToUseARecordClass()
    {
        var level = Find("23-records");

        var result = Assert.IsType<ChecksFailed>(await Run(level, Recipes(potion: "record struct Potion(string Name, int Power);")));

        Assert.Contains(new CheckOutcome("typeof(Potion)", "record", "record struct"), result.Checks);
        Assert.Contains(new CheckOutcome(TwoFireCase, "true", "true"), result.Checks);
        Assert.Contains(new CheckOutcome(WithCase + "q.Power", "12", "no with: use a record class"), result.Checks);
    }

    [Fact]
    public async Task Level23_DescribeWithAFixedAnswer_IsRejected()
    {
        var level = Find("23-records");
        var code = Recipes(oracle: "static class Oracle\n{\n    public static string Describe(object? thing) => \"unknown\";\n}");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome(StrongFireCase, "\"strong Fire\"", "\"unknown\""), result.Checks);
        Assert.Contains(new CheckOutcome(NullCase, "\"nothing\"", "\"unknown\""), result.Checks);
    }

    [Fact]
    public async Task Level23_StrongMeaningMoreThanTen_IsRejectedAtTheBoundary()
    {
        var level = Find("23-records");
        var code = Recipes(oracle: Oracle(AllArms.Replace(">= 10", "> 10")));

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome(StrongFireCase, "\"strong Fire\"", "\"weak Fire\""), result.Checks);
        Assert.Contains(new CheckOutcome("Oracle.Describe(new Potion(\"Ice\", 11))", "\"strong Ice\"", "\"strong Ice\""), result.Checks);
    }

    [Fact]
    public async Task Level23_StrongMeaningNineOrMore_IsRejectedAtTheBoundary()
    {
        var level = Find("23-records");
        var code = Recipes(oracle: Oracle(AllArms.Replace(">= 10", ">= 9")));

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome(WeakFireCase, "\"weak Fire\"", "\"strong Fire\""), result.Checks);
    }

    [Fact]
    public async Task Level23_DescribeWithoutTheNullArm_IsToldNullGivesUnknown()
    {
        var level = Find("23-records");
        var code = Recipes(oracle: Oracle(AllArms.Replace(NothingArm, "")));

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome(NullCase, "\"nothing\"", "\"unknown\""), result.Checks);
    }

    [Fact]
    public async Task Level23_DescribeWithoutTheFinalArm_ThrowsForWhatNoArmCatches()
    {
        var level = Find("23-records");
        var code = Recipes(oracle: Oracle(AllArms.Replace(UnknownArm, "")));

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome("Oracle.Describe(\"Fire\")", "\"unknown\"", "throws SwitchExpressionException"), result.Checks);
        Assert.Contains(new CheckOutcome(StrongFireCase, "\"strong Fire\"", "\"strong Fire\""), result.Checks);
    }

    [Fact]
    public async Task Level23_DescribeWithoutTheNumberArm_IsRejected()
    {
        var level = Find("23-records");
        var code = Recipes(oracle: Oracle(AllArms.Replace(NumberArm, "")));

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome("Oracle.Describe(7)", "\"number 7\"", "\"unknown\""), result.Checks);
    }

    [Fact]
    public async Task Level23_DescribeShowingThePowerInsteadOfTheName_IsRejected()
    {
        var level = Find("23-records");
        var code = Recipes(oracle: Oracle(AllArms.Replace("\"strong \" + potion.Name", "\"strong \" + potion.Power")));

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome(StrongFireCase, "\"strong Fire\"", "\"strong 10\""), result.Checks);
    }

    [Fact]
    public async Task Level23_StrongPotionsAnsweredWithoutThePropertyPattern_AreCaughtByTheWeakArm()
    {
        var level = Find("23-records");
        var code = Recipes(oracle: Oracle(AllArms.Replace("Potion { Power: >= 10 } potion", "Potion { Power: > 100 } potion")));

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome(StrongFireCase, "\"strong Fire\"", "\"weak Fire\""), result.Checks);
    }

    [Fact]
    public async Task Level23_WeakArmBeforeTheStrongOne_IsAnExplainedCompilationError()
    {
        var level = Find("23-records");
        var code = Recipes(oracle: Oracle(WeakArm + StrongArm + NumberArm + NothingArm + UnknownArm));

        var result = Assert.IsType<CompilationFailed>(await Run(level, code));

        var error = Assert.Single(result.Errors);
        Assert.NotNull(error.Line);
        Assert.Contains("unreachable", error.Message);
        Assert.Contains("more specific pattern first", error.Explanation!.En);
        Assert.Contains("mais específico primeiro", error.Explanation.Pt);
    }

    [Fact]
    public async Task Level23_ChangingAPropertyAfterCreation_IsToldToUseWith()
    {
        var level = Find("23-records");
        var code = Recipes(oracle: Oracle().Replace("\n}", "\n\n    public static void Boost(Potion potion)\n    {\n        potion.Power = 12;\n    }\n}"));

        var result = Assert.IsType<CompilationFailed>(await Run(level, code));

        var error = Assert.Single(result.Errors);
        Assert.NotNull(error.Line);
        Assert.Contains("use with to make a changed copy", error.Explanation!.En);
    }

    [Fact]
    public async Task Level23_RecordWithASetAccessor_IsRejectedAsImmutable()
    {
        var level = Find("23-records");

        var result = Assert.IsType<CodeRejected>(await Run(level, Recipes(potion: "record Potion(string Name, int Power)\n{\n    public int Bonus { get; set; }\n}")));

        Assert.NotNull(result.Line);
        Assert.Contains("set", result.Reason.En);
    }

    [Fact]
    public async Task Level23_RecordWithAMutableField_IsRejectedAsImmutable()
    {
        var level = Find("23-records");

        var result = Assert.IsType<CodeRejected>(await Run(level, Recipes(potion: "record Potion(string Name, int Power)\n{\n    public int Bonus;\n}")));

        Assert.NotNull(result.Line);
    }

    [Fact]
    public async Task Level23_RecordWithOtherNamesForItsProperties_IsToldWhatIsMissing()
    {
        var level = Find("23-records");

        var result = Assert.IsType<ChecksFailed>(await Run(level, Recipes(potion: "record Potion(string Title, int Power);", oracle: FixedOracle)));

        Assert.Contains(new CheckOutcome("new Potion(\"Fire\", 3).Name", "\"Fire\"", "no Name"), result.Checks);
        Assert.Contains(new CheckOutcome("new Potion(\"Fire\", 3).Power", "3", "3"), result.Checks);
    }

    [Fact]
    public async Task Level23_RecordWithTheParametersTheOtherWayRound_IsToldTheConstructor()
    {
        var level = Find("23-records");

        var result = Assert.IsType<ChecksFailed>(await Run(level, Recipes(potion: "record Potion(int Power, string Name);", oracle: FixedOracle)));

        Assert.Contains(new CheckOutcome(TwoFireCase, "true", "Potion needs a constructor (string, int)"), result.Checks);
    }

    [Fact]
    public async Task Level23_GenericPotion_IsToldItMustNotBeGeneric()
    {
        var level = Find("23-records");

        var result = Assert.IsType<ChecksFailed>(await Run(level, Recipes(potion: "record Potion<T>(string Name, int Power);", oracle: FixedOracle)));

        Assert.Contains(new CheckOutcome("typeof(Potion)", "record", "Potion must not be generic"), result.Checks);
    }

    [Fact]
    public async Task Level23_AbstractPotion_IsReportedWithoutFailingTheValidation()
    {
        var level = Find("23-records");

        var result = Assert.IsType<ChecksFailed>(await Run(level, Recipes(potion: "abstract record Potion(string Name, int Power);")));

        Assert.Contains(new CheckOutcome("typeof(Potion)", "record", "abstract record"), result.Checks);
        Assert.Contains(new CheckOutcome(TwoFireCase, "true", "Potion must not be abstract"), result.Checks);
    }

    [Fact]
    public async Task Level23_PotionWithAFailingInitializer_IsReportedAsThrows()
    {
        var level = Find("23-records");
        var potion = "record Potion(string Name, int Power)\n{\n    public int Bonus { get; } = Fail();\n\n    private static int Fail() => throw new InvalidOperationException();\n}";

        var result = Assert.IsType<ChecksFailed>(await Run(level, Recipes(potion: potion)));

        Assert.Contains(new CheckOutcome(TwoFireCase, "true", "throws InvalidOperationException"), result.Checks);
    }

    [Fact]
    public async Task Level23_OracleThatIsMissing_IsToldSo()
    {
        var level = Find("23-records");

        var result = Assert.IsType<ChecksFailed>(await Run(level, RecordPotion));

        Assert.Contains(new CheckOutcome("typeof(Oracle)", "static class", "no Oracle"), result.Checks);
        Assert.Contains(new CheckOutcome(NullCase, "\"nothing\"", "no Oracle"), result.Checks);
    }

    [Fact]
    public async Task Level23_GenericOracle_IsToldItMustNotBeGeneric()
    {
        var level = Find("23-records");

        var result = Assert.IsType<ChecksFailed>(await Run(level, Recipes(oracle: Oracle(header: "static class Oracle<T>"))));

        Assert.Contains(new CheckOutcome("typeof(Oracle)", "static class", "Oracle must not be generic"), result.Checks);
    }

    [Theory]
    [InlineData("public static string Describe(Potion thing)", "Describe must take an object")]
    [InlineData("static string Describe(object? thing)", "Describe must be public")]
    [InlineData("public string Describe(object? thing)", "Describe must be static")]
    [InlineData("public static string Describe<T>(T thing)", "Describe must not be generic")]
    public async Task Level23_DescribeWithTheWrongShape_IsToldWhatToChange(string signature, string expected)
    {
        var level = Find("23-records");
        var oracle = FixedOracle.Replace("public static string Describe(object? thing)", signature).Replace("static class Oracle", signature.Contains("public string") ? "class Oracle" : "static class Oracle");

        var result = Assert.IsType<ChecksFailed>(await Run(level, Recipes(oracle: oracle)));

        Assert.Contains(new CheckOutcome("Oracle.Describe signature", "string (object)", expected), result.Checks);
        Assert.Contains(new CheckOutcome(NullCase, "\"nothing\"", expected), result.Checks);
    }

    [Fact]
    public async Task Level23_DescribeReturningAnotherType_IsToldTheSignature()
    {
        var level = Find("23-records");
        var oracle = "static class Oracle\n{\n    public static int Describe(object? thing) => 0;\n}";

        var result = Assert.IsType<ChecksFailed>(await Run(level, Recipes(oracle: oracle)));

        Assert.Contains(new CheckOutcome("Oracle.Describe signature", "string (object)", "int (object)"), result.Checks);
        Assert.Contains(new CheckOutcome(NullCase, "\"nothing\"", "Describe must return string"), result.Checks);
    }

    [Fact]
    public async Task Level23_DescribeReturningATypeNestedInAGenericClass_IsToldItsTypeWithoutFailing()
    {
        var level = Find("23-records");
        var oracle = "class Outer<T>\n{\n    public class Item { }\n}\n\nstatic class Oracle\n{\n    public static Outer<int>.Item Describe(object? thing) => new Outer<int>.Item();\n}";

        var result = Assert.IsType<ChecksFailed>(await Run(level, Recipes(oracle: oracle)));

        Assert.Contains(new CheckOutcome("Oracle.Describe signature", "string (object)", "Item (object)"), result.Checks);
    }

    [Fact]
    public async Task Level23_DescribeWithAnOverloadForPotion_Passes()
    {
        var level = Find("23-records");
        var oracle = Oracle().Replace("\n}", "\n\n    public static string Describe(Potion potion) => \"overload\";\n}");

        Assert.IsType<Passed>(await Run(level, Recipes(oracle: oracle)));
    }

    [Fact]
    public async Task Level23_PotionWithAnExplicitInitProperty_StillPasses()
    {
        var level = Find("23-records");
        var potion = "record Potion\n{\n    public Potion(string name, int power)\n    {\n        Name = name;\n        Power = power;\n    }\n\n    public string Name { get; init; }\n\n    public int Power { get; init; }\n}";

        Assert.IsType<Passed>(await Run(level, Recipes(potion: potion)));
    }

    [Fact]
    public async Task Level23_DescribeThatThrows_IsReportedAsThrows()
    {
        var level = Find("23-records");
        var code = Recipes(oracle: Oracle(AllArms.Replace("\"strong \" + potion.Name", "throw new InvalidOperationException()")));

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome(StrongFireCase, "\"strong Fire\"", "throws InvalidOperationException"), result.Checks);
    }

    [Fact]
    public async Task Level23_DescribeThatCallsItself_EndsInInfiniteRecursionAndTheServerSurvives()
    {
        var level = Find("23-records");
        var code = Recipes(oracle: Oracle(AllArms.Replace("\"unknown\"", "Describe(thing)")));

        var result = Assert.IsType<RuntimeError>(await Run(level, code));

        Assert.Contains("itself", result.Explanation.En);
        Assert.IsType<Passed>(await Run(level, level.Solution));
    }

    [Fact]
    public async Task Level23_RecordWhoseEqualsCallsItself_EndsInInfiniteRecursion()
    {
        var level = Find("23-records");
        var potion = "record Potion(string Name, int Power)\n{\n    public virtual bool Equals(Potion? other) => Equals(other);\n\n    public override int GetHashCode() => 1;\n}";

        Assert.IsType<RuntimeError>(await Run(level, Recipes(potion: potion)));
        Assert.IsType<Passed>(await Run(level, level.Solution));
    }

    [Fact]
    public async Task Level23_RecordWhoseToStringAndPropertiesPointAtItself_DoesNotCrashTheValidation()
    {
        var level = Find("23-records");
        var potion = "record Potion(string Name, int Power)\n{\n    public Potion Twin => this;\n\n    public override string ToString() => ToString();\n}";

        var result = await Run(level, Recipes(potion: potion));

        Assert.True(result is Passed or RuntimeError, result.GetType().Name);
        Assert.IsType<Passed>(await Run(level, level.Solution));
    }

    [Fact]
    public async Task Level23_DescribeLoopingForever_TimesOut()
    {
        var level = Find("23-records");
        var code = Recipes(oracle: "static class Oracle\n{\n    public static string Describe(object? thing)\n    {\n        while (true) { }\n    }\n}");

        Assert.IsType<TimedOut>(await Run(level, code));
        Assert.IsType<Passed>(await Run(level, level.Solution));
    }

    [Fact]
    public async Task Level23_PlayerDeclaringTheSameRecordTwice_IsACompilationError()
    {
        var level = Find("23-records");

        Assert.IsType<CompilationFailed>(await Run(level, level.Solution + "\n\n" + RecordPotion));
    }

    [Fact]
    public async Task Level23_UsingWithOnAClassPotion_IsToldToWriteARecord()
    {
        var level = Find("23-records");
        var oracle = Oracle().Replace("\n}", "\n\n    public static Potion Boost(Potion potion) => potion with { Power = 12 };\n}");

        var result = Assert.IsType<CompilationFailed>(await Run(level, Recipes(potion: ClassPotion, oracle: oracle)));

        var error = Assert.Single(result.Errors, error => error.Message.Contains("not a valid record type"));
        Assert.NotNull(error.Line);
        Assert.Equal("with only works on a record (or a struct): write record Potion(...).", error.Explanation!.En);
        Assert.Equal("O with só funciona num record (ou numa struct): escreve record Potion(...).", error.Explanation.Pt);
    }

    [Fact]
    public async Task Level23_VariableInsideAnOrPattern_IsExplained()
    {
        var level = Find("23-records");
        var code = Recipes(oracle: Oracle(AllArms.Replace(NumberArm, "        int number or long => \"number\",\n")));

        var result = Assert.IsType<CompilationFailed>(await Run(level, code));

        var error = Assert.Single(result.Errors);
        Assert.NotNull(error.Line);
        Assert.Contains("inside a pattern with or/not", error.Explanation!.En);
    }

    [Fact]
    public async Task Level23_DescribeWrittenAsATernaryChain_PassesJustLikeTheSwitch()
    {
        var level = Find("23-records");
        var oracle = "static class Oracle\n{\n    public static string Describe(object? thing) =>\n        thing is Potion potion ? (potion.Power >= 10 ? \"strong \" + potion.Name : \"weak \" + potion.Name)\n        : thing is int number ? \"number \" + number\n        : thing is null ? \"nothing\"\n        : \"unknown\";\n}";

        var result = Assert.IsType<Passed>(await Run(level, Recipes(oracle: oracle)));

        Assert.Equal(1, result.StatementCount);
    }

    [Fact]
    public async Task Level23_PowerWithoutInit_IsToldWithCannotChangeIt()
    {
        var level = Find("23-records");
        var potion = "record Potion\n{\n    public Potion(string name, int power)\n    {\n        Name = name;\n        Power = power;\n    }\n\n    public string Name { get; init; }\n\n    public int Power { get; }\n}";

        var result = Assert.IsType<ChecksFailed>(await Run(level, Recipes(potion: potion)));

        Assert.Contains(new CheckOutcome(WithCase + "q.Power", "12", "Power must be init (with can't change it)"), result.Checks);
        Assert.Contains(new CheckOutcome(TwoFireCase, "true", "true"), result.Checks);
    }

    [Fact]
    public async Task Level23_GetHashCodeThatThrows_IsReportedAsThrows()
    {
        var level = Find("23-records");
        var potion = "record Potion(string Name, int Power)\n{\n    public override int GetHashCode() => throw new InvalidOperationException();\n}";

        var result = Assert.IsType<ChecksFailed>(await Run(level, Recipes(potion: potion)));

        Assert.Contains(
            new CheckOutcome("new Potion(\"Fire\", 3).GetHashCode() == new Potion(\"Fire\", 3).GetHashCode()", "true", "throws InvalidOperationException"),
            result.Checks);
    }

    [Theory]
    [InlineData("interface Potion { }", "interface")]
    [InlineData("static class Potion { }", "static class")]
    [InlineData("delegate void Potion();", "delegate")]
    [InlineData("enum Potion { Fire }", "enum")]
    public async Task Level23_PotionThatCannotBeCreated_IsToldItMustBeARecord(string potion, string kind)
    {
        var level = Find("23-records");

        var result = Assert.IsType<ChecksFailed>(await Run(level, Recipes(potion: potion, oracle: FixedOracle)));

        Assert.Contains(new CheckOutcome("typeof(Potion)", "record", kind), result.Checks);
        Assert.Contains(new CheckOutcome(TwoFireCase, "true", "Potion must be a record"), result.Checks);
    }

    private const string StrengthMethod = "    public static int Strength(int? power) => power ?? 0;\n";

    private const string NameLengthMethod = "    public static int NameLength(string? name) => name?.Length ?? 0;\n";

    private const string OwnerMethod = "    public static string Owner(string? owner) => string.IsNullOrEmpty(owner) ? \"nobody\" : owner;\n";

    private static string Vials(string strength = StrengthMethod, string nameLength = NameLengthMethod, string owner = OwnerMethod, string header = "static class Vials") =>
        header + "\n{\n" + strength + "\n" + nameLength + "\n" + owner + "}";

    private const string StrengthNullCase = "Vials.Strength(null)";

    private const string NameLengthNullCase = "Vials.NameLength(null)";

    private const string OwnerNullCase = "Vials.Owner(null)";

    private const string OwnerEmptyCase = "Vials.Owner(\"\")";

    [Fact]
    public async Task Level24_Solution_RunsTheTwentyTwoChecksAtTheStarLimit()
    {
        var level = Find("24-nullable");

        var result = Assert.IsType<Passed>(await Run(level, level.Solution));

        Assert.Equal(22, result.Checks.Count);
        Assert.Equal(
            ["static class", "int (int?)", "int (string?)", "string (string?)"],
            result.Checks.Take(4).Select(check => check.Expected));
        Assert.Equal(3, level.MaxStatementsForThreeStars);
        Assert.Equal(3, result.StatementCount);
    }

    [Fact]
    public async Task Level24_IfElseSolution_PassesButNeedsMoreStatementsThanTheStarLimit()
    {
        var level = Find("24-nullable");
        var code = Vials(
            strength: "    public static int Strength(int? power)\n    {\n        if (power == null)\n        {\n            return 0;\n        }\n\n        return power.Value;\n    }\n",
            nameLength: "    public static int NameLength(string? name)\n    {\n        if (name == null)\n        {\n            return 0;\n        }\n\n        return name.Length;\n    }\n",
            owner: "    public static string Owner(string? owner)\n    {\n        if (owner == null || owner == \"\")\n        {\n            return \"nobody\";\n        }\n\n        return owner;\n    }\n");

        var result = Assert.IsType<Passed>(await Run(level, code));

        Assert.True(result.StatementCount > level.MaxStatementsForThreeStars, $"{result.StatementCount} statements");
    }

    [Fact]
    public async Task Level24_HasValueSolution_Passes()
    {
        var level = Find("24-nullable");
        var code = Vials(strength: "    public static int Strength(int? power) => power.HasValue ? power.Value : 0;\n");

        Assert.IsType<Passed>(await Run(level, code));
    }

    [Fact]
    public async Task Level24_Starter_FailsBecauseNothingExpectsANull()
    {
        var level = Find("24-nullable");

        var result = Assert.IsType<ChecksFailed>(await Run(level, level.StarterCode));

        Assert.Contains(new CheckOutcome("Vials.Strength signature", "int (int?)", "int (int)"), result.Checks);
        Assert.Contains(new CheckOutcome(StrengthNullCase, "0", "Strength must take an int?"), result.Checks);
        Assert.Contains(new CheckOutcome("Vials.NameLength signature", "int (string?)", "int (string)"), result.Checks);
        Assert.Contains(new CheckOutcome(NameLengthNullCase, "0", "NameLength must take a string?"), result.Checks);
        Assert.Contains(new CheckOutcome("Vials.Owner signature", "string (string?)", "string (string)"), result.Checks);
        Assert.Contains(new CheckOutcome(OwnerNullCase, "\"nobody\"", "Owner must take a string?"), result.Checks);
    }

    [Fact]
    public async Task Level24_StrengthWithAPlainInt_IsToldItMustTakeAnIntWithAQuestionMark()
    {
        var level = Find("24-nullable");
        var code = Vials(strength: "    public static int Strength(int power) => power;\n");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome("Vials.Strength signature", "int (int?)", "int (int)"), result.Checks);
        Assert.Contains(new CheckOutcome("Vials.Strength(5)", "5", "Strength must take an int?"), result.Checks);
        Assert.Contains(new CheckOutcome("Vials.NameLength(\"Fire\")", "4", "4"), result.Checks);
    }

    [Fact]
    public async Task Level24_StrengthReturningANullableInt_IsToldItMustReturnInt()
    {
        var level = Find("24-nullable");
        var code = Vials(strength: "    public static int? Strength(int? power) => power;\n");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome("Vials.Strength signature", "int (int?)", "int? (int?)"), result.Checks);
        Assert.Contains(new CheckOutcome(StrengthNullCase, "0", "Strength must return int"), result.Checks);
    }

    [Fact]
    public async Task Level24_StrengthTakingValueOfNull_ThrowsInvalidOperationException()
    {
        var level = Find("24-nullable");
        var code = Vials(strength: "    public static int Strength(int? power) => power.Value;\n");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome(StrengthNullCase, "0", "throws InvalidOperationException"), result.Checks);
        Assert.Contains(new CheckOutcome("Vials.Strength(5)", "5", "5"), result.Checks);
    }

    [Fact]
    public async Task Level24_StrengthThatIgnoresNegativeNumbers_IsRejected()
    {
        var level = Find("24-nullable");
        var code = Vials(strength: "    public static int Strength(int? power) => power > 0 ? power.Value : 0;\n");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome("Vials.Strength(-3)", "-3", "0"), result.Checks);
        Assert.Contains(new CheckOutcome(StrengthNullCase, "0", "0"), result.Checks);
    }

    [Fact]
    public async Task Level24_StrengthWithAFixedAnswer_IsRejected()
    {
        var level = Find("24-nullable");
        var code = Vials(strength: "    public static int Strength(int? power) => 0;\n");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome("Vials.Strength(5)", "5", "0"), result.Checks);
        Assert.Contains(new CheckOutcome("Vials.Strength(120)", "120", "0"), result.Checks);
    }

    [Fact]
    public async Task Level24_NameLengthThatDoesNotExpectNull_ThrowsNullReferenceException()
    {
        var level = Find("24-nullable");
        var code = Vials(nameLength: "    public static int NameLength(string? name) => name.Length;\n");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome(NameLengthNullCase, "0", "throws NullReferenceException"), result.Checks);
        Assert.Contains(new CheckOutcome("Vials.NameLength(\"Fire\")", "4", "4"), result.Checks);
    }

    [Fact]
    public async Task Level24_NameLengthWithAFixedAnswer_IsRejected()
    {
        var level = Find("24-nullable");
        var code = Vials(nameLength: "    public static int NameLength(string? name) => name == null ? 0 : 4;\n");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome("Vials.NameLength(\"Ice\")", "3", "4"), result.Checks);
        Assert.Contains(new CheckOutcome(NameLengthNullCase, "0", "0"), result.Checks);
    }

    [Fact]
    public async Task Level24_OwnerThatReturnsItsArgument_IsToldNullAndEmptyAreNotNobody()
    {
        var level = Find("24-nullable");
        var code = Vials(owner: "    public static string Owner(string? owner) => owner!;\n");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome(OwnerNullCase, "\"nobody\"", "null"), result.Checks);
        Assert.Contains(new CheckOutcome(OwnerEmptyCase, "\"nobody\"", "\"\""), result.Checks);
        Assert.Contains(new CheckOutcome("Vials.Owner(\"Mira\")", "\"Mira\"", "\"Mira\""), result.Checks);
    }

    [Fact]
    public async Task Level24_OwnerThatOnlyKnowsNull_IsToldTheEmptyTextIsNobodyToo()
    {
        var level = Find("24-nullable");
        var code = Vials(owner: "    public static string Owner(string? owner) => owner ?? \"nobody\";\n");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome(OwnerEmptyCase, "\"nobody\"", "\"\""), result.Checks);
        Assert.Contains(new CheckOutcome(OwnerNullCase, "\"nobody\"", "\"nobody\""), result.Checks);
    }

    [Fact]
    public async Task Level24_OwnerThatAnswersTheEmptyTextDifferently_IsRejected()
    {
        var level = Find("24-nullable");
        var code = Vials(owner: "    public static string Owner(string? owner) => owner == null ? \"nobody\" : owner == \"\" ? \"empty\" : owner;\n");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome(OwnerEmptyCase, "\"nobody\"", "\"empty\""), result.Checks);
    }

    [Fact]
    public async Task Level24_OwnerThatTreatsSpacesAsNobody_IsRejected()
    {
        var level = Find("24-nullable");
        var code = Vials(owner: "    public static string Owner(string? owner) => string.IsNullOrWhiteSpace(owner) ? \"nobody\" : owner;\n");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome("Vials.Owner(\" \")", "\" \"", "\"nobody\""), result.Checks);
    }

    [Fact]
    public async Task Level24_OwnerThatAlwaysSaysNobody_IsRejected()
    {
        var level = Find("24-nullable");
        var code = Vials(owner: "    public static string Owner(string? owner) => \"nobody\";\n");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome("Vials.Owner(\"Mira\")", "\"Mira\"", "\"nobody\""), result.Checks);
    }

    [Theory]
    [InlineData("static int Strength(int? power) => power ?? 0;", "Strength must be public")]
    [InlineData("private static int Strength(int? power) => power ?? 0;", "Strength must be public")]
    [InlineData("public static int Strength<T>(int? power) => power ?? 0;", "Strength must not be generic")]
    [InlineData("public static int Strength(int? power, int bonus) => power ?? 0;", "Strength must take an int?")]
    [InlineData("public static int Strength(ref int? power) => 0;", "Strength must take an int?")]
    [InlineData("public static int Strength => 3;", "Strength must be a method")]
    public async Task Level24_StrengthWithAnotherShape_IsExplainedAndNeverBreaksTheValidation(string strength, string problem)
    {
        var level = Find("24-nullable");
        var code = Vials(strength: "    " + strength + "\n");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome(StrengthNullCase, "0", problem), result.Checks);
    }

    [Fact]
    public async Task Level24_AnExtraOverloadOfStrength_IsIgnoredWhenTheRightOneExists()
    {
        var level = Find("24-nullable");
        var code = Vials(strength: StrengthMethod + "\n    public static int Strength(int power) => power;\n");

        Assert.IsType<Passed>(await Run(level, code));
    }

    [Fact]
    public async Task Level24_NoVialsClassAtAll_IsToldWhatIsMissing()
    {
        var level = Find("24-nullable");

        var result = Assert.IsType<ChecksFailed>(await Run(level, "static class Shelf { }"));

        Assert.Contains(new CheckOutcome("typeof(Vials)", "static class", "no Vials"), result.Checks);
        Assert.Contains(new CheckOutcome(StrengthNullCase, "0", "no Vials"), result.Checks);
    }

    [Fact]
    public async Task Level24_GenericVials_IsToldItMustNotBeGeneric()
    {
        var level = Find("24-nullable");

        var result = Assert.IsType<ChecksFailed>(await Run(level, Vials(header: "static class Vials<T>")));

        Assert.Contains(new CheckOutcome("typeof(Vials)", "static class", "Vials must not be generic"), result.Checks);
    }

    [Theory]
    [InlineData("class Vials", "class")]
    [InlineData("struct Vials", "struct")]
    public async Task Level24_VialsThatIsNotStatic_IsToldItsKindAndTheMethodsAreInstanceOnes(string header, string kind)
    {
        var level = Find("24-nullable");
        var code = Vials(header: header).Replace("public static", "public");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome("typeof(Vials)", "static class", kind), result.Checks);
        Assert.Contains(new CheckOutcome(StrengthNullCase, "0", "Strength must be static"), result.Checks);
    }

    [Theory]
    [InlineData("static int Strength(int? power) { return power; }")]
    [InlineData("static int Strength(int? power) { int strength = power; return strength; }")]
    [InlineData("static int Strength(int? power) { return power == null ? 0 : power; }")]
    public async Task Level24_NullableIntUsedAsAnInt_IsToldToUseTheDoubleQuestionMarkOrValue(string method)
    {
        var level = Find("24-nullable");
        var code = Vials(strength: "    public " + method + "\n");

        var result = Assert.IsType<CompilationFailed>(await Run(level, code));

        var error = Assert.Single(result.Errors);
        Assert.NotNull(error.Line);
        Assert.Equal("\"power\" can be null (int?): use power ?? 0 or power.Value.", error.Explanation!.En);
        Assert.Equal("\"power\" pode ser null (int?): usa power ?? 0 ou power.Value.", error.Explanation.Pt);
    }

    [Fact]
    public async Task Level24_NullableIntPassedWhereAnIntIsNeeded_IsToldToUseTheDoubleQuestionMarkOrValue()
    {
        var level = Find("24-nullable");
        var code = Vials(strength: "    public static int Strength(int? power) => Doubled(power);\n\n    private static int Doubled(int amount) => amount * 2;\n");

        var result = Assert.IsType<CompilationFailed>(await Run(level, code));

        var error = Assert.Single(result.Errors);
        Assert.NotNull(error.Line);
        Assert.Equal("\"power\" can be null (int?): use power ?? 0 or power.Value.", error.Explanation!.En);
    }

    [Fact]
    public async Task Level24_NameLengthWithoutTheQuestionMark_IsToldItMustTakeAStringWithOne()
    {
        var level = Find("24-nullable");
        var code = Vials(nameLength: "    public static int NameLength(string name) => name?.Length ?? 0;\n");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome("Vials.NameLength signature", "int (string?)", "int (string)"), result.Checks);
        Assert.Contains(new CheckOutcome(NameLengthNullCase, "0", "NameLength must take a string?"), result.Checks);
        Assert.Contains(new CheckOutcome("Vials.Owner(\"Mira\")", "\"Mira\"", "\"Mira\""), result.Checks);
    }

    [Fact]
    public async Task Level24_OwnerWithoutTheQuestionMark_IsToldItMustTakeAStringWithOne()
    {
        var level = Find("24-nullable");
        var code = Vials(owner: "    public static string Owner(string owner) => string.IsNullOrEmpty(owner) ? \"nobody\" : owner;\n");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome("Vials.Owner signature", "string (string?)", "string (string)"), result.Checks);
        Assert.Contains(new CheckOutcome(OwnerNullCase, "\"nobody\"", "Owner must take a string?"), result.Checks);
        Assert.DoesNotContain(result.Checks, check => check.Case.StartsWith("Vials.NameLength") && !check.Passed);
    }

    [Fact]
    public async Task Level24_NameLengthThatAnswersByCallOrder_IsRejectedByTheRepeatedInput()
    {
        var level = Find("24-nullable");
        var code = Vials(nameLength: "    static int count;\n\n    public static int NameLength(string? name) => new[] { 0, 0, 4, 3, 9 }[count++];\n");

        var result = Assert.IsType<ChecksFailed>(await Run(level, code));

        Assert.Contains(new CheckOutcome("Vials.NameLength(\"Fire\")", "4", "throws IndexOutOfRangeException"), result.Checks);
        Assert.Contains(new CheckOutcome(NameLengthNullCase, "0", "0"), result.Checks);
    }
}
