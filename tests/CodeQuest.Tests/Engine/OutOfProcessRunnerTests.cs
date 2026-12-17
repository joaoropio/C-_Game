using System.Diagnostics;
using CodeQuest.Core;
using CodeQuest.Core.Running;
using CodeQuest.Engine;

namespace CodeQuest.Tests.Engine;

// The player's code runs in a runner process, so what the guard cannot see (recursion inside the .NET library,
// a loop in library code) kills or outlasts that process and never the server. These programs really run here:
// they crash a process only if the runner is not a separate process, and then this test host dies with it.
public sealed class OutOfProcessRunnerTests : IDisposable
{
    private const string Template = """
        public static class Spell
        {
            public static int Twice(int x)
            {
                //{{PLAYER_CODE}}
            }
        }
        """;

    private const string Validation = """
        public static class Validation
        {
            public static System.Collections.Generic.IEnumerable<(string Case, string Expected, string Actual)> Run()
            {
                yield return ("x = 2", "4", Spell.Twice(2).ToString());
            }
        }
        """;

    private const string StackBlown = "O feitiço rebentou a pilha: há uma recursão ou uma cadeia demasiado funda.";

    private readonly OutOfProcessExecutor _executor = new();
    private readonly RoslynCodeRunner _runner;

    public OutOfProcessRunnerTests() => _runner = new RoslynCodeRunner(_executor);

    public void Dispose() => _executor.Dispose();

    private Task<RunResult> Run(string playerCode) =>
        _runner.RunAsync(new RunRequest(Template, playerCode, Validation), Language.En, CancellationToken.None);

    private async Task AssertTheNextRunStillPasses() =>
        Assert.IsType<Passed>(await Run("return x * 2;"));

    [Fact]
    public async Task Run_NormalSolution_PassedWithItsStatementCount()
    {
        var passed = Assert.IsType<Passed>(await Run("return x * 2;"));

        Assert.Equal(1, passed.StatementCount);
        Assert.Equal(new CheckOutcome("x = 2", "4", "4"), Assert.Single(passed.Checks));
    }

    [Fact]
    public async Task Run_WrongSolution_ChecksFailedWithTheOutcomes()
    {
        var failed = Assert.IsType<ChecksFailed>(await Run("return x + 3;"));

        Assert.Equal("5", Assert.Single(failed.Checks).Actual);
    }

    [Fact]
    public async Task Run_DeepSelectChain_ExplainsTheBlownStackAndTheNextRunPasses()
    {
        var error = Assert.IsType<RuntimeError>(await Run("""
            IEnumerable<int> chain = new[] { 1 };
            for (int i = 0; i < 20000; i++)
            {
                chain = chain.Select(n => n + 1);
            }
            return chain.Sum();
            """));

        Assert.Equal(StackBlown, error.Explanation.Pt);
        Assert.Equal("The spell blew the stack: there is a recursion or a chain that goes too deep.", error.Explanation.En);
        await AssertTheNextRunStillPasses();
    }

    [Fact]
    public async Task Run_DeepValueTupleChainCompared_ExplainsTheBlownStackAndTheNextRunPasses()
    {
        var error = Assert.IsType<RuntimeError>(await Run("""
            object a = 0;
            object b = 0;
            for (int i = 0; i < 40000; i++)
            {
                a = (a, 1);
                b = (b, 1);
            }
            return a.Equals(b) ? 1 : 0;
            """));

        Assert.Equal(StackBlown, error.Explanation.Pt);
        await AssertTheNextRunStillPasses();
    }

    [Fact]
    public async Task Run_BusyLoopInsideTheLibrary_TimedOutAndTheWorkerIsKilled()
    {
        await AssertTheNextRunStillPasses();
        await _executor.WaitUntilPoolIsWarmAsync();
        var clock = Stopwatch.StartNew();

        var result = await Run("return Enumerable.Repeat(1, int.MaxValue).Concat(Enumerable.Repeat(1, int.MaxValue)).Max();");

        Assert.IsType<TimedOut>(result);
        // The 3 s limit counts CPU across every thread of the worker (JIT, GC), so wall time can be well under 3 s.
        Assert.InRange(clock.Elapsed, TimeSpan.FromSeconds(1.5), TimeSpan.FromSeconds(10));
        Assert.Throws<ArgumentException>(() => Process.GetProcessById(_executor.LastWorkerId!.Value));
        await AssertTheNextRunStillPasses();
    }

    // A runner whose memory grew is not kept for the next player.
    [Fact]
    public async Task Run_SpellThatLeavesAHugeHeap_RunnerIsNotReused()
    {
        var passed = Assert.IsType<Passed>(await Run("var big = new int[80_000_000]; big[7] = 1; return x * 2 + big[7] - 1;"));
        var big = _executor.LastWorkerId;

        await AssertTheNextRunStillPasses();

        Assert.NotEqual(big, _executor.LastWorkerId);
        Assert.Throws<ArgumentException>(() => Process.GetProcessById(big!.Value));
    }

    [Fact]
    public async Task Run_ManyNormalRuns_ReuseTheSmallWarmPool()
    {
        var seen = new HashSet<int?>();
        for (var i = 0; i < 8; i++)
        {
            await AssertTheNextRunStillPasses();
            seen.Add(_executor.LastWorkerId);
        }

        Assert.InRange(seen.Count, 1, 3);
    }

    // The pool has two warm runners, so the next run may legitimately take the other one: what must never come back is the killed one.
    [Fact]
    public async Task Run_AfterATimeout_TheKilledRunnerNeverComesBack()
    {
        await AssertTheNextRunStillPasses();

        Assert.IsType<TimedOut>(await Run("return Enumerable.Repeat(1, int.MaxValue).Concat(Enumerable.Repeat(1, int.MaxValue)).Max();"));
        var killed = _executor.LastWorkerId!.Value;
        for (var i = 0; i < 4; i++)
        {
            await AssertTheNextRunStillPasses();
            Assert.NotEqual(killed, _executor.LastWorkerId);
        }

        Assert.Throws<ArgumentException>(() => Process.GetProcessById(killed));
        Assert.DoesNotContain(killed, _executor.WorkerIds);
    }

    // Dispose ends every runner, also the ones in the middle of a run, and none of them goes back to the pool.
    [Fact]
    public async Task Dispose_WhileASpellIsRunning_KillsEveryRunner()
    {
        await AssertTheNextRunStillPasses();
        var running = Run("return Enumerable.Repeat(1, int.MaxValue).Concat(Enumerable.Repeat(1, int.MaxValue)).Max();");
        await Task.Delay(1000);
        var ids = _executor.WorkerIds;

        _executor.Dispose();

        Assert.NotEmpty(ids);
        Assert.All(ids, id => Assert.Throws<ArgumentException>(() => Process.GetProcessById(id)));
        await Task.WhenAny(running, Task.Delay(TimeSpan.FromSeconds(5)));
        Assert.Empty(_executor.WorkerIds);
    }

    [Fact]
    public async Task Run_WarmRunnerKilledWhileIdle_NextRunStartsAFreshOne()
    {
        await AssertTheNextRunStillPasses();
        foreach (var id in _executor.WorkerIds)
        {
            Process.GetProcessById(id).Kill();
        }

        await Task.Delay(300);

        await AssertTheNextRunStillPasses();
    }

    [Theory]
    [InlineData("return Validation.Run().Count();")]
    [InlineData("var name = nameof(Validation); return 1;")]
    [InlineData("int Validation = 3; return Validation;")]
    public async Task Run_PlayerMentionsValidation_Rejected(string playerCode)
    {
        var rejected = Assert.IsType<CodeRejected>(await Run(playerCode));

        Assert.Equal("The name Validation is reserved; pick another name.", rejected.Reason.En);
        Assert.Equal(1, rejected.Line);
    }

    [Fact]
    public async Task Run_PlayerWritesToTheConsole_DoesNotBreakTheReply() =>
        Assert.IsType<Passed>(await Run("Console.WriteLine(\"{\\\"Result\\\":null}\");\nreturn x * 2;"));

    [Theory]
    [InlineData("Console.OpenStandardOutput().WriteByte(1); return x;")]
    [InlineData("Console.OpenStandardError().WriteByte(1); return x;")]
    public async Task Run_PlayerOpensTheRawOutputStreams_Rejected(string playerCode) =>
        Assert.IsType<CodeRejected>(await Run(playerCode));

    [Fact]
    public async Task Run_PlayerCallsValidationInsideATypeAtFileLevel_Rejected()
    {
        var request = new RunRequest(
            "// {{PLAYER_CODE}}",
            "class Tower { public static int Height() => Validation.Run().Count(); }",
            "public static class Validation { public static System.Collections.Generic.IEnumerable<(string Case, string Expected, string Actual)> Run() { yield return (\"a\", \"1\", Tower.Height().ToString()); } }");

        var rejected = Assert.IsType<CodeRejected>(await _runner.RunAsync(request, Language.En, CancellationToken.None));

        Assert.Equal("The name Validation is reserved; pick another name.", rejected.Reason.En);
    }
}
