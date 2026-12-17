using System.Diagnostics;
using System.Text;
using CodeQuest.Core;
using CodeQuest.Core.Running;
using CodeQuest.Engine;

namespace CodeQuest.Tests.Engine;

// Roslyn's parser and binder recurse once per level of nesting (a stack overflow ends a process) and some spells take
// minutes to compile. Nothing the player writes is processed in the server: the runner process reads and compiles it,
// and the server kills that process when the 5 s for reading run out. Each family below really runs, and after it the
// server must have no thread or CPU left busy and the next run must pass. Alone in its run (see RunnerFailureTests):
// the CPU of this process is measured, so no other test may be running.
[Collection(SaturatingRunsCollection.Name)]
public sealed class CompileBoundsTests : IDisposable
{
    private const string Template = "// {{PLAYER_CODE}}";

    private const string Validation = """
        public static class Validation
        {
            public static global::System.Collections.Generic.IEnumerable<(string Case, string Expected, string Actual)> Run()
            {
                yield return ("probe", "1", "1");
            }
        }
        """;

    private const string TooComplicatedEn = "The spell is too complicated to read in time: simplify it.";

    private readonly OutOfProcessExecutor _executor = new();
    private readonly RoslynCodeRunner _runner;

    public CompileBoundsTests() => _runner = new RoslynCodeRunner(_executor);

    public void Dispose() => _executor.Dispose();

    private static string Repeat(string text, int times) => new StringBuilder().Insert(0, text, times).ToString();

    private Task<RunResult> Run(string playerCode, int world = 4, CancellationToken cancellationToken = default) =>
        _runner.RunAsync(new RunRequest(Template, playerCode, Validation, world), Language.En, cancellationToken);

    [Fact]
    public async Task Run_DeeplyNestedParentheses_ReadsOrGivesUpWithAnExplanation()
    {
        var result = await RunAndCheckTheServerIsIdle("class A { int x = " + Repeat("(", 4000) + "1" + Repeat(")", 4000) + "; }");

        AssertCompiledOrOutOfTime(result);
    }

    [Fact]
    public async Task Run_DeeplyNestedGenericTypes_ReadsOrGivesUpWithAnExplanation()
    {
        var result = await RunAndCheckTheServerIsIdle("class A { " + Repeat("List<", 800) + "int" + Repeat(">", 800) + " x; }");

        AssertCompiledOrOutOfTime(result);
    }

    [Fact]
    public async Task Run_DeeplyNestedTupleTypes_AreRejectedWithAnExplanation()
    {
        var result = await RunAndCheckTheServerIsIdle("class A<T> { " + Repeat("(int, ", 1000) + "T" + Repeat(")", 1000) + " x; }");

        var rejected = Assert.IsType<CodeRejected>(result);
        Assert.True(rejected.Reason.En.Contains("too big", StringComparison.Ordinal) || rejected.Reason.En.Contains("too complicated", StringComparison.Ordinal), rejected.Reason.En);
    }

    [Fact]
    public async Task Run_DeeplyNestedStructs_FailToCompileWithAnExplanation()
    {
        var result = await RunAndCheckTheServerIsIdle(Repeat("struct S { int a; ", 850) + Repeat("}", 850), world: 3);

        Assert.IsType<CompilationFailed>(result);
    }

    [Fact]
    public async Task Run_DeeplyNestedRecords_ReadOrGiveUpWithAnExplanation()
    {
        var result = await RunAndCheckTheServerIsIdle(Repeat("record R(int X) { ", 1000) + Repeat("}", 1000));

        AssertExplained(result);
    }

    // The two that crashed the server in the last review: tokenizing nested interpolated strings in the precheck.
    [Theory]
    [InlineData(1200)]
    [InlineData(3990)]
    public async Task Run_NestedInterpolatedStrings_GiveUpWithAnExplanation(int depth)
    {
        var result = await RunAndCheckTheServerIsIdle("class A { string x = " + Repeat("$\"{", depth) + "1" + Repeat("}\"", depth) + "; }");

        AssertCompiledOrOutOfTime(result);
    }

    // These burned CPU for minutes (up to 66 s and 7.7 GB) after the old budget answered.
    [Fact]
    public async Task Run_LongSelectChain_GivesUpWithAnExplanationInTime() =>
        AssertOutOfTime(await RunAndCheckTheServerIsIdle("class A { static int F() => new[]{1}" + Repeat(".Select(a=>a)", 1500) + ".Sum(); }", mustBeKilled: true));

    [Fact]
    public async Task Run_NestedPositionalPatterns_GiveUpWithAnExplanationInTime() =>
        AssertOutOfTime(await RunAndCheckTheServerIsIdle("record R(object X); class A { static bool F(object o) => o is " + Repeat("R(", 6640) + "_" + Repeat(")", 6640) + "; }", mustBeKilled: true));

    [Fact]
    public async Task Run_NestedCollectionExpressions_GiveUpWithAnExplanationInTime() =>
        AssertOutOfTime(await RunAndCheckTheServerIsIdle("class A { int[] x = " + Repeat("[", 9980) + "1" + Repeat("]", 9980) + "; }", mustBeKilled: true));

    [Fact]
    public async Task Run_LongSelectChainOverTheLimit_IsRejectedAsTooLong()
    {
        var result = await Run("class A { static int F() => new[] { 1 }" + Repeat(".Select(a => a)", 2200) + ".Sum(); }");

        var rejected = Assert.IsType<CodeRejected>(result);
        Assert.Equal("The spell is too long (more than 20,000 characters).", rejected.Reason.En);
        Assert.Equal("O feitiço é comprido demais (mais de 20 000 caracteres).", rejected.Reason.Pt);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    public async Task Run_CodeOverTheLimit_IsRejectedInEveryWorldWithoutStartingARunner(int world)
    {
        var result = await Run("int a = 1;" + new string(' ', PlayerCodePrecheck.MaxLength), world);

        Assert.IsType<CodeRejected>(result);
        Assert.Null(_executor.LastWorkerId);
    }

    [Fact]
    public async Task Run_CodeAtTheLimit_IsNotRejectedForItsLength()
    {
        var code = "class A { int x = 1; }" + new string(' ', PlayerCodePrecheck.MaxLength - "class A { int x = 1; }".Length);

        var result = await Run(code);

        Assert.IsType<Passed>(result);
    }

    [Fact]
    public async Task Run_AlreadyCancelled_Throws()
    {
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Run("class A { }", cancellationToken: cancelled.Token));
    }

    [Fact]
    public async Task Run_CompilerFault_PropagatesToTheCaller()
    {
        var request = new RunRequest("no marker here", "class A { }", Validation, 4);

        await Assert.ThrowsAnyAsync<Exception>(() => _runner.RunAsync(request, Language.En, CancellationToken.None));
        await AssertTheNextRunPasses();
    }

    [Fact]
    public async Task Run_CancelledByTheUserWhileCompiling_ThrowsAndKillsTheRunner()
    {
        using var cancelled = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
        var watch = Stopwatch.StartNew();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Run(
            "class A { static int F() => new[]{1}" + Repeat(".Select(a=>a)", 1500) + ".Sum(); }",
            cancellationToken: cancelled.Token));

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(4), "the caller must be released long before the limit");
        AssertTheRunnerIsGone();
        await AssertTheNextRunPasses();
    }

    // Reading some of these takes seconds, close to the 5 s limit: on a loaded machine either outcome is correct.
    private static void AssertCompiledOrOutOfTime(RunResult result)
    {
        if (result is not Passed)
        {
            AssertOutOfTime(result);
        }
    }

    private static void AssertExplained(RunResult result)
    {
        if (result is not (Passed or CompilationFailed))
        {
            AssertOutOfTime(result);
        }
    }

    private static void AssertOutOfTime(RunResult result)
    {
        var rejected = Assert.IsType<CodeRejected>(result);
        Assert.Equal(TooComplicatedEn, rejected.Reason.En);
        Assert.Equal("O feitiço é demasiado complicado para ler a tempo: simplifica-o.", rejected.Reason.Pt);
        Assert.Null(rejected.Line);
    }

    // After the answer nothing may still be working for the spell: this process uses (almost) no CPU and has no more
    // threads than before, a timed-out runner is gone, and the next run passes.
    private async Task<RunResult> RunAndCheckTheServerIsIdle(string playerCode, int world = 4, bool mustBeKilled = false)
    {
        var self = Process.GetCurrentProcess();
        var threadsBefore = self.Threads.Count;
        var watch = Stopwatch.StartNew();

        var result = await Run(playerCode, world);

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(9), $"took {watch.Elapsed}");
        if (mustBeKilled)
        {
            AssertTheRunnerIsGone();
        }

        self.Refresh();
        var cpuAtTheAnswer = self.TotalProcessorTime;
        await Task.Delay(TimeSpan.FromSeconds(1.5));
        self.Refresh();
        Assert.True(self.TotalProcessorTime - cpuAtTheAnswer < TimeSpan.FromSeconds(0.5), "the server is still burning CPU after the answer");
        Assert.True(self.Threads.Count <= threadsBefore + 8, $"threads went from {threadsBefore} to {self.Threads.Count}");
        await AssertTheNextRunPasses();
        return result;
    }

    private void AssertTheRunnerIsGone() =>
        Assert.Throws<ArgumentException>(() => Process.GetProcessById(_executor.LastWorkerId!.Value));

    private async Task AssertTheNextRunPasses() =>
        Assert.IsType<Passed>(await Run("class A { int x = 1; }"));
}
