using System.Diagnostics;
using System.Text;
using CodeQuest.Core;
using CodeQuest.Core.Levels;
using CodeQuest.Core.Running;
using CodeQuest.Engine;

namespace CodeQuest.Tests.Engine;

// What the editor suggests: Roslyn's view of the same source a run compiles, without what a run would reject,
// the engine's own names or the level's hidden validation.
public class CompletionTests
{
    private const string MethodTemplate = "public static class Spell\n{\n    public static int Run(int hp)\n    {\n        //{{PLAYER_CODE}}\n    }\n}";
    private const string FileTemplate = "// {{PLAYER_CODE}}";

    private const string Validation = """
        public static class Validation
        {
            public static global::System.Collections.Generic.IEnumerable<(string Case, string Expected, string Actual)> Run()
            {
                yield return ("probe", "1", "1");
            }
        }
        """;

    // The cursor is where the bar sits in the text; the bar itself is not part of the code.
    private static CompletionRequest At(string template, string textWithCursor, int world = 1, string validation = Validation)
    {
        var offset = textWithCursor.IndexOf('|', StringComparison.Ordinal);
        var before = textWithCursor[..offset];
        var line = before.Count(c => c == '\n') + 1;
        var column = offset - (before.LastIndexOf('\n') + 1) + 1;
        return new CompletionRequest(template, textWithCursor.Remove(offset, 1), validation, world, line, column);
    }

    private static IReadOnlyList<CompletionItem> Complete(string textWithCursor, int world = 1, string template = MethodTemplate) =>
        PlayerCompletion.Complete(At(template, textWithCursor, world));

    private static CompletionItem Single(IReadOnlyList<CompletionItem> items, string label) => Assert.Single(items, item => item.Label == label);

    [Fact]
    public void AfterListDot_OffersListMembers()
    {
        var items = Complete("var l = new List<int>();\nl.|");

        Assert.Equal(CompletionKind.Method, Single(items, "Add").Kind);
        Assert.Contains("List<int>.Add(int item)", Single(items, "Add").Detail);
        Assert.Equal(CompletionKind.Property, Single(items, "Count").Kind);
        Assert.Equal(CompletionKind.Method, Single(items, "Where").Kind);
        Assert.DoesNotContain(items, item => item.Label == "GetType");
    }

    [Fact]
    public void AfterPartOfAName_OffersTheSameMembers() =>
        Assert.Contains(Complete("var l = new List<int>();\nl.Ad|"), item => item.Label == "Add");

    [Fact]
    public void AfterStringDot_OffersStringMembers()
    {
        var items = Complete("var n = \"a\".|");

        Assert.Contains(items, item => item.Label == "Length");
        Assert.Contains(items, item => item.Label == "ToUpper");
    }

    [Fact]
    public void AfterATypeDot_OffersOnlyStaticMembers()
    {
        var items = Complete("Math.|");

        Assert.Contains(items, item => item.Label == "Max");
        Assert.DoesNotContain(items, item => item.Label is "GetHashCode" or "ToString");
    }

    [Fact]
    public void AfterANamespaceDot_OffersItsTypesAndNotForbiddenNamespaces()
    {
        var items = Complete("System.|");

        Assert.Contains(items, item => item.Label == "Console" && item.Kind == CompletionKind.Type);
        Assert.DoesNotContain(items, item => item.Label is "IO" or "Environment" or "Reflection" or "Threading");
    }

    [Fact]
    public void AtStatementStart_OffersLocalsAndKeywords()
    {
        var items = Complete("|");

        Assert.Equal(CompletionKind.Parameter, Single(items, "hp").Kind);
        Assert.Equal(CompletionKind.Keyword, Single(items, "if").Kind);
        Assert.Contains(items, item => item.Label == "for");
        Assert.Contains(items, item => item.Label == "return");
        Assert.Contains(items, item => item.Label == "while");
        Assert.DoesNotContain(items, item => item.Label is "namespace" or "async" or "await" or "goto" or "unsafe" or "dynamic" or "volatile");
    }

    [Fact]
    public void AtStatementStart_OffersTheLocalsDeclaredBefore()
    {
        var items = Complete("int potions = 3;\n|");

        Assert.Equal(CompletionKind.Local, Single(items, "potions").Kind);
    }

    [Fact]
    public void NeverOffersEngineOrForbiddenNames()
    {
        var names = Complete("var l = new List<int>();\n|").Select(item => item.Label).ToHashSet();

        Assert.DoesNotContain(names, name => name.StartsWith("__", StringComparison.Ordinal));
        foreach (var forbidden in new[] { "Validation", "Environment", "GC", "AppContext", "Type", "Lazy", "Activator", "AppDomain", "Delegate" })
        {
            Assert.DoesNotContain(forbidden, names);
        }
    }

    // The hidden validation is never shown, nor are its members after a typed "Validation.".
    [Fact]
    public void AfterTheValidationName_OffersNothingFromIt() =>
        Assert.Empty(Complete("Validation.|"));

    [Fact]
    public void NeverOffersTheMembersTheRunWouldReject()
    {
        Assert.DoesNotContain(Complete("Console.|"), item => item.Label is "ReadLine" or "SetOut" or "In" or "OpenStandardInput");
        Assert.DoesNotContain(Complete("string.|"), item => item.Label is "Intern" or "IsInterned");
        Assert.DoesNotContain(Complete("var s = \"a\";\ns.|"), item => item.Label == "GetType");
    }

    // Asserted on lists narrowed by a prefix (and on a member list), so the names are absent because they are filtered out, not cut.
    [Theory]
    [InlineData("Va|", "Validation")]
    [InlineData("Env|", "Environment")]
    [InlineData("G|", "GC")]
    [InlineData("App|", "AppContext")]
    [InlineData("App|", "AppDomain")]
    [InlineData("Ty|", "Type")]
    [InlineData("La|", "Lazy")]
    [InlineData("Ac|", "Activator")]
    [InlineData("Del|", "Delegate")]
    [InlineData("__|", "__LoopGuard")]
    [InlineData("__|", "__guard0")]
    public void NeverOffersForbiddenNames_WhenTheListIsNarrowed(string code, string forbidden) =>
        Assert.DoesNotContain(Complete(code, world: 4), item => item.Label == forbidden);

    [Fact]
    public void NeverOffersForbiddenNamespacesAndTypesAfterSystemDot()
    {
        var names = Complete("System.|", world: 4).Select(item => item.Label).ToList();

        Assert.True(names.Count < PlayerCompletion.MaxItems, "the list must be whole for this test to mean anything");
        Assert.All(new[] { "Environment", "GC", "Type", "Lazy", "Activator", "AppContext", "IO", "Threading", "Reflection" }, forbidden => Assert.DoesNotContain(forbidden, names));
    }

    [Fact]
    public void ThePlayersOwnTypeIsOfferedAtStatementStart_EvenWithMoreThanTheCapInTheLibrary()
    {
        var items = Complete("class Zzz { }\n|", world: 3, template: FileTemplate);

        Assert.Equal(CompletionKind.Type, Single(items, "Zzz").Kind);
    }

    [Fact]
    public void APrefixNarrowsTheListBeforeTheCap()
    {
        var items = Complete("class Zzz { }\nclass Zebra { }\nZz|", world: 3, template: FileTemplate);

        Assert.Equal("Zzz", Assert.Single(items).Label);
    }

    [Fact]
    public void AnEmptyPrefixDoesNotFilter() =>
        Assert.True(Complete("|").Count > 100);

    [Fact]
    public void AfterQuestionDot_OffersTheMembersOfTheUnderlyingType()
    {
        var items = Complete("string? s = null;\nvar n = s?.|", world: 4);

        Assert.Contains(items, item => item.Label == "Length");
        var nullable = Complete("int? n = 3;\nvar t = n?.|", world: 4);
        Assert.Contains(nullable, item => item.Label == "ToString");
        Assert.DoesNotContain(nullable, item => item.Label == "HasValue");
    }

    [Fact]
    public void AfterAnEnumDot_OffersItsMembers()
    {
        var items = Complete("enum Element { Fire, Water }\nclass T { void Go() { var e = Element.| } }", world: 3, template: FileTemplate);

        Assert.Equal(CompletionKind.EnumMember, Single(items, "Fire").Kind);
        Assert.Equal(CompletionKind.EnumMember, Single(items, "Water").Kind);
    }

    [Fact]
    public void TypeDeclarationKeywords_AreOfferedFromWorldThree()
    {
        string[] typeKeywords = ["class", "struct", "interface", "enum", "abstract", "virtual", "override", "sealed"];

        Assert.DoesNotContain(Complete("|", world: 1), item => typeKeywords.Contains(item.Label));
        Assert.DoesNotContain(Complete("|", world: 2, template: "public static partial class Spell\n{\n    // {{PLAYER_CODE}}\n}"), item => typeKeywords.Contains(item.Label));
        Assert.All(typeKeywords, word => Assert.Contains(Complete("|", world: 3, template: FileTemplate), item => item.Label == word));
    }

    [Fact]
    public void WorldThreeFile_OffersPlayersOwnMembers()
    {
        var items = Complete("class Golem { public int Hp; }\nclass Test { void Go() { new Golem().| } }", world: 3, template: FileTemplate);

        Assert.Equal(CompletionKind.Field, Single(items, "Hp").Kind);
    }

    [Fact]
    public void WorldFour_OffersRecordAndGenericKeywords()
    {
        Assert.Contains(Complete("|", world: 4), item => item.Label == "record");
        Assert.Contains(Complete("|", world: 4), item => item.Label == "delegate");
        Assert.DoesNotContain(Complete("|", world: 3), item => item.Label is "record" or "delegate" or "event");
    }

    [Fact]
    public void LevelGivenType_IsOffered()
    {
        var level = LevelRepository.Load(Path.Combine(AppContext.BaseDirectory, "content", "levels")).Single(level => level.Id == "22-linq");
        var request = At(level.Template, "|", level.World, level.ValidationSource);

        var items = PlayerCompletion.Complete(request);

        Assert.Equal(CompletionKind.Type, Single(items, "Ingredient").Kind);
        Assert.DoesNotContain(items, item => item.Label == "Validation");
    }

    [Fact]
    public void OverloadsCollapse()
    {
        var items = Complete("Console.|");

        var writeLine = Single(items, "WriteLine");
        Assert.Contains(" (+", writeLine.Detail);
    }

    [Fact]
    public void Items_AreSortedWithoutCaseAndCapped()
    {
        var items = Complete("|");

        Assert.True(items.Count <= PlayerCompletion.MaxItems);
        Assert.Equal(items.OrderBy(item => item.Label, StringComparer.OrdinalIgnoreCase).Select(item => item.Label), items.Select(item => item.Label));
    }

    [Fact]
    public void NothingToSayAfterAnUnknownExpression_IsEmpty() =>
        Assert.Empty(Complete("nothingLikeThis.|"));

    // A runner pool that is full: one run starts the refill, and the test waits for it. Completions only borrow warm runners.
    private static async Task<RoslynCodeRunner> WarmRunnerAsync(OutOfProcessExecutor executor)
    {
        var runner = new RoslynCodeRunner(executor);
        Assert.IsType<Passed>(await runner.RunAsync(new RunRequest(FileTemplate, "class A { int x = 1; }", Validation, 4), Language.En, CancellationToken.None));
        await executor.WaitUntilPoolIsWarmAsync();
        return runner;
    }

    private static Task<RunResult> RunAgain(RoslynCodeRunner runner) =>
        runner.RunAsync(new RunRequest(FileTemplate, "class A { int x = 1; }", Validation, 4), Language.En, CancellationToken.None);

    [Fact]
    public async Task ThroughRunner_ReturnsItems()
    {
        using var executor = new OutOfProcessExecutor();
        var runner = await WarmRunnerAsync(executor);

        var items = await runner.CompleteAsync(At(MethodTemplate, "var l = new List<int>();\nl.|"), CancellationToken.None);

        Assert.Contains(items, item => item.Label == "Add" && item.Kind == CompletionKind.Method);
    }

    // A keystroke never starts a process: with no warm runner to spare the answer is empty at once.
    [Fact]
    public async Task ThroughRunner_NoWarmRunnerToSpare_AnswersEmptyAtOnceAndStartsNothing()
    {
        using var executor = new OutOfProcessExecutor();
        var runner = new RoslynCodeRunner(executor);
        var watch = Stopwatch.StartNew();

        var items = await runner.CompleteAsync(At(MethodTemplate, "var l = new List<int>();\nl.|"), CancellationToken.None);

        Assert.Empty(items);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(1), $"took {watch.Elapsed}");
        Assert.Empty(executor.WorkerIds);
    }

    // The server warms the pool at start-up, so the first keystroke of the first player already gets suggestions.
    [Fact]
    public async Task ThroughRunner_AfterWarmUp_SuggestsBeforeAnyRun()
    {
        using var executor = new OutOfProcessExecutor();
        var runner = new RoslynCodeRunner(executor);

        runner.WarmUp();
        await executor.WaitUntilPoolIsWarmAsync();
        var items = await runner.CompleteAsync(At(MethodTemplate, "var l = new List<int>();\nl.|"), CancellationToken.None);

        Assert.Contains(items, item => item.Label == "Add" && item.Kind == CompletionKind.Method);
    }

    [Fact]
    public async Task ThroughRunner_OnlyOneWarmRunner_IsLeftForTheRuns()
    {
        using var executor = new OutOfProcessExecutor();
        var runner = await WarmRunnerAsync(executor);
        var ids = executor.WorkerIds.ToList();

        // Two at once: the second finds one runner left (kept for runs), so it answers empty at once and starts nothing.
        var first = runner.CompleteAsync(At(MethodTemplate, "var l = new List<int>();\nl.|"), CancellationToken.None);
        var second = await runner.CompleteAsync(At(MethodTemplate, "var l = new List<int>();\nl.|"), CancellationToken.None);
        await first;

        Assert.Empty(second);
        Assert.All(executor.WorkerIds, id => Assert.Contains(id, ids));
    }

    // Completions run no player code, so they never count toward the 50-run recycle.
    [Fact]
    public async Task ThroughRunner_MoreCompletionsThanMaxRuns_DoNotRecycleTheRunner()
    {
        using var executor = new OutOfProcessExecutor();
        var runner = await WarmRunnerAsync(executor);
        var ids = executor.WorkerIds.Order().ToList();

        for (var i = 0; i < 120; i++)
        {
            await runner.CompleteAsync(At(MethodTemplate, "var l = new List<int>();\nl.|"), CancellationToken.None);
        }

        Assert.Equal(ids, executor.WorkerIds.Order().ToList());
    }

    [Fact]
    public async Task ThroughRunner_CompletionsInALoop_ARunStillPasses()
    {
        using var executor = new OutOfProcessExecutor();
        var runner = await WarmRunnerAsync(executor);
        using var stop = new CancellationTokenSource();
        var typing = Task.Run(async () =>
        {
            while (!stop.IsCancellationRequested)
            {
                await runner.CompleteAsync(At(MethodTemplate, "var l = new List<int>();\nl.|"), CancellationToken.None);
                await Task.Delay(10);
            }
        });

        for (var i = 0; i < 5; i++)
        {
            Assert.IsType<Passed>(await RunAgain(runner));
        }

        await stop.CancelAsync();
        await typing;
    }

    // A runner that answered a completion goes back to the pool and serves the next runs correctly.
    [Fact]
    public async Task ThroughRunner_RunnerReusedAfterACompletion_ServesRunsCorrectly()
    {
        using var executor = new OutOfProcessExecutor();
        var runner = await WarmRunnerAsync(executor);

        for (var i = 0; i < 3; i++)
        {
            var items = await runner.CompleteAsync(At(MethodTemplate, "var l = new List<int>();\nl.|"), CancellationToken.None);
            Assert.NotEmpty(items);
            Assert.Contains(executor.LastCompletionWorkerId!.Value, executor.WorkerIds);
            Assert.IsType<Passed>(await RunAgain(runner));
            await executor.WaitUntilPoolIsWarmAsync();
        }
    }

    // The 20,000-character nested-interpolation spell of the compile-runaway tests, with the cursor in the middle of it.
    // The runner is warm first, so the 12 s are the completion's, not a cold start's.
    [Fact]
    public async Task ThroughRunner_MaliciousSpell_ReturnsEmptyRetiresTheRunnerAndServerStaysHealthy()
    {
        using var executor = new OutOfProcessExecutor();
        var runner = await WarmRunnerAsync(executor);
        const int depth = 3990;
        var spell = "class A { string x = " + Repeat("$\"{", depth / 2) + "|" + Repeat("$\"{", depth - depth / 2) + "1" + Repeat("}\"", depth) + "; }";
        var watch = Stopwatch.StartNew();

        var items = await runner.CompleteAsync(At(FileTemplate, spell, world: 4), CancellationToken.None);

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(12), $"took {watch.Elapsed}");
        Assert.Empty(items);
        Assert.DoesNotContain(executor.LastCompletionWorkerId!.Value, executor.WorkerIds);
        Assert.IsType<Passed>(await RunAgain(runner));
    }

    [Fact]
    public async Task ThroughRunner_SpellOverTheLengthLimit_IsEmptyWithoutAWorker()
    {
        using var executor = new OutOfProcessExecutor();
        var runner = new RoslynCodeRunner(executor);
        var request = At(MethodTemplate, "|") with { PlayerCode = new string('a', PlayerCodePrecheck.MaxLength + 1) };

        Assert.Empty(await runner.CompleteAsync(request, CancellationToken.None));
        Assert.Empty(executor.WorkerIds);
    }

    [Fact]
    public async Task ThroughRunner_Cancelled_Throws()
    {
        using var executor = new OutOfProcessExecutor();
        var runner = new RoslynCodeRunner(executor);
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => runner.CompleteAsync(At(MethodTemplate, "|"), cancelled.Token));
    }

    // Typing fast supersedes completions all the time: each superseded caller is answered at once, the borrowed runner
    // finishes in the background and goes back to the pool, and no process is started or killed for it.
    [Fact]
    public async Task ThroughRunner_SupersededCompletions_RestartNoRunner()
    {
        using var executor = new OutOfProcessExecutor();
        var runner = await WarmRunnerAsync(executor);
        var before = executor.WorkerIds.Order().ToList();

        for (var i = 0; i < 6; i++)
        {
            using var superseded = new CancellationTokenSource();
            var pending = runner.CompleteAsync(At(MethodTemplate, "var l = new List<int>();\nl.|"), superseded.Token);
            await Task.Delay(20);
            await superseded.CancelAsync();
            try
            {
                await pending;
            }
            catch (OperationCanceledException)
            {
            }
        }

        await executor.WaitUntilPoolIsWarmAsync();

        Assert.Equal(before, executor.WorkerIds.Order().ToList());
        Assert.IsType<Passed>(await RunAgain(runner));
    }

    private static string Repeat(string text, int times) => new StringBuilder().Insert(0, text, times).ToString();
}
