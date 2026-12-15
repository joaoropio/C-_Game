using System.Diagnostics;
using CodeQuest.Core;
using CodeQuest.Core.Levels;
using CodeQuest.Core.Running;
using CodeQuest.Engine;

namespace CodeQuest.Tests.Engine;

// A runner that cannot work (not a blown stack) must be loud, and a reply must never be able to eat the server's memory.
// Alone in its run: one test here saturates every core with busy runner processes, which would make other tests time out.
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class SaturatingRunsCollection
{
    public const string Name = "Saturating runs";
}

[Collection(SaturatingRunsCollection.Name)]
public sealed class RunnerFailureTests : IDisposable
{
    private const string Template = """
        public static class Spell
        {
            public static string Echo(int x)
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
                yield return ("x = 2", "ok", Spell.Echo(2));
            }
        }
        """;

    private readonly string _brokenRunnerFolder = Path.Combine(Path.GetTempPath(), "cq-broken-runner-" + Guid.NewGuid().ToString("N"));

    private OutOfProcessExecutor? _brokenExecutor;

    public void Dispose()
    {
        _brokenExecutor?.Dispose();
        // A process that was just killed can keep its file locked for a moment.
        for (var attempt = 0; Directory.Exists(_brokenRunnerFolder); attempt++)
        {
            try
            {
                Directory.Delete(_brokenRunnerFolder, recursive: true);
            }
            catch (UnauthorizedAccessException) when (attempt < 20)
            {
                Thread.Sleep(250);
            }
        }
    }

    private static Task<RunResult> Run(RoslynCodeRunner runner, string playerCode) =>
        runner.RunAsync(new RunRequest(Template, playerCode, Validation), Language.En, CancellationToken.None);

    // The apphost alone, without its runtimeconfig.json and dll: the .NET host cannot start it and exits at once.
    private RoslynCodeRunner RunnerWithABrokenWorker()
    {
        Directory.CreateDirectory(_brokenRunnerFolder);
        var name = OperatingSystem.IsWindows() ? "CodeQuest.Runner.exe" : "CodeQuest.Runner";
        var broken = Path.Combine(_brokenRunnerFolder, name);
        File.Copy(Path.Combine(AppContext.BaseDirectory, name), broken);
        _brokenExecutor = new OutOfProcessExecutor(broken);
        return new RoslynCodeRunner(_brokenExecutor);
    }

    [Fact]
    public async Task Run_RunnerThatCannotStart_IsAnEngineFaultNotABlownStack()
    {
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => Run(RunnerWithABrokenWorker(), "return \"ok\";"));

        Assert.Contains("exit code", exception.Message);
    }

    [Fact]
    public async Task Run_ReplyBiggerThanTheCap_ExplainedInsteadOfEatingMemory()
    {
        var error = Assert.IsType<RuntimeError>(await Run(new RoslynCodeRunner(), "throw new Exception(new string('a', 20_000_000));"));

        Assert.Equal("O resultado é grande demais.", error.Explanation.Pt);
        Assert.Equal("The result is too big.", error.Explanation.En);
    }

    [Fact]
    public async Task Run_HugeActualValue_IsTruncatedInTheCheck()
    {
        var failed = Assert.IsType<ChecksFailed>(await Run(new RoslynCodeRunner(), "return new string('a', 20_000_000);"));

        Assert.InRange(Assert.Single(failed.Checks).Actual.Length, 1, 10_100);
    }

    [Fact]
    public async Task Run_NullActualValue_IsAFailedCheckNotAnEngineFault()
    {
        var request = new RunRequest(
            "// {{PLAYER_CODE}}",
            "class Thing { public override string ToString() => null!; }",
            "public static class Validation { public static System.Collections.Generic.IEnumerable<(string Case, string Expected, string Actual)> Run() { yield return (\"t\", \"ok\", new Thing().ToString()); } }",
            3);

        Assert.IsType<ChecksFailed>(await new RoslynCodeRunner().RunAsync(request, Language.En, CancellationToken.None));
    }

    // Every run reads two redirected pipes; on Windows those reads hold a thread each for the whole run, so busy runs
    // (3 s each) must not starve the thread pool and make a correct run look timed out.
    [Fact]
    public async Task Run_ManyBusyRunsAtOnce_DoNotMakeACorrectRunTimeOut()
    {
        const string Endless = "var r = Enumerable.Repeat(1, int.MaxValue); return r.Concat(r).Concat(r).Concat(r).Concat(r).Concat(r).Max().ToString();";
        var busy = Enumerable.Range(0, Math.Min(Environment.ProcessorCount * 2, 32))
            .Select(_ => Run(new RoslynCodeRunner(), Endless))
            .ToList();
        await Task.Delay(500);

        var correct = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Run(new RoslynCodeRunner(), "return \"ok\";")));

        Assert.All(correct, result => Assert.IsType<Passed>(result));
        Assert.All(await Task.WhenAll(busy), result => Assert.IsType<TimedOut>(result));
    }

    // Many players pressing Run at once on a server that has just started: the start of a runner must not count against the 5 s for reading a spell.
    [Fact]
    public async Task Run_ManyRunsAtOnceOnAFreshServer_AllPass()
    {
        using var executor = new OutOfProcessExecutor();
        var runner = new RoslynCodeRunner(executor);

        var results = await Task.WhenAll(Enumerable.Range(0, 24).Select(_ => Run(runner, "return \"ok\";")));

        Assert.All(results, result => Assert.IsType<Passed>(result));
    }

    // The 5 s for reading a spell are the runner's CPU time, not wall-clock: a machine kept busy by other runs (and by
    // the runners that start in the background for them) must not turn correct World 4 spells into "too complicated".
    [Fact]
    public async Task Run_CorrectWorldFourSpellsWhileBusyRunsKeepEveryCoreBusy_AllPass()
    {
        const string Endless = "var r = Enumerable.Repeat(1, int.MaxValue); return r.Concat(r).Concat(r).Max().ToString();";
        var levels = LevelRepository.Load(Path.Combine(AppContext.BaseDirectory, "content", "levels"));
        var spells = new[] { "21-lambdas", "23-records" }.Select(id => levels.Single(level => level.Id == id)).ToList();
        using var executor = new OutOfProcessExecutor();
        var runner = new RoslynCodeRunner(executor);
        using var stop = new CancellationTokenSource();
        var busy = Enumerable.Range(0, Environment.ProcessorCount * 4).Select(_ => KeepBusy(runner, Endless, stop.Token)).ToList();
        await Task.Delay(500);

        var correct = await Task.WhenAll(Enumerable.Range(0, 4).SelectMany(_ => spells).Select(level =>
            runner.RunAsync(new RunRequest(level.Template, level.Solution, level.ValidationSource, level.World), Language.En, CancellationToken.None)));
        await stop.CancelAsync();
        await Task.WhenAll(busy);

        Assert.All(correct, result => Assert.IsType<Passed>(result));
    }

    private static async Task KeepBusy(RoslynCodeRunner runner, string playerCode, CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            await Run(runner, playerCode);
        }
    }

    // A runner that is not ready in time is the server being too busy: not a broken runner, not the player's fault.
    [Fact]
    public async Task Run_RunnerNotReadyInTime_AnswersThatTheServerIsBusyAndKillsIt()
    {
        using var executor = new OutOfProcessExecutor(startUpLimit: TimeSpan.FromMilliseconds(200));
        var runner = new RoslynCodeRunner(executor);

        var error = Assert.IsType<RuntimeError>(await Run(runner, "return \"ok\";"));
        var slow = executor.LastWorkerId!.Value;

        Assert.Equal("O servidor está ocupado: tenta outra vez daqui a pouco.", error.Explanation.Pt);
        Assert.Equal("The server is busy: try again in a moment.", error.Explanation.En);
        Assert.DoesNotContain(slow, executor.WorkerIds);
        Assert.Throws<ArgumentException>(() => Process.GetProcessById(slow));
    }

    [Fact]
    public async Task Run_NormalRunAfterABrokenOne_StillWorks() =>
        Assert.IsType<Passed>(await Run(new RoslynCodeRunner(), "return \"ok\";"));
}
