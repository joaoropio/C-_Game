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

    // The 3 s for running are the runner's CPU time too: recursion and deep chains that end the runner at once, and a
    // correct spell, must keep their own results while busy runs and the runners starting for them fight for the cores.
    [Fact]
    public async Task Run_RecursionAndDeepChainsWhileBusyRunsKeepEveryCoreBusy_KeepTheirOwnResults()
    {
        const string Endless = "var r = Enumerable.Repeat(1, int.MaxValue); return r.Concat(r).Concat(r).Max().ToString();";
        const string Recursion = "int Down(int n) { return Down(n + 1) + 1; } return Down(0).ToString();";
        const string DeepChain = "IEnumerable<int> chain = new[] { 1 }; for (int i = 0; i < 20000; i++) { chain = chain.Select(n => n + 1); } return chain.Sum().ToString();";
        using var executor = new OutOfProcessExecutor();
        var runner = new RoslynCodeRunner(executor);
        using var stop = new CancellationTokenSource();
        var busy = Enumerable.Range(0, Environment.ProcessorCount * 4).Select(_ => KeepBusy(runner, Endless, stop.Token)).ToList();
        await Task.Delay(500);

        var explained = await Task.WhenAll(Enumerable.Range(0, 8).SelectMany(_ => new[] { Recursion, DeepChain }).Select(code => Run(runner, code)));
        var correct = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Run(runner, "return \"ok\";")));
        await stop.CancelAsync();
        await Task.WhenAll(busy);

        // On an overloaded machine a runner may miss its 30 s start-up and "server busy" is then the honest answer, however many
        // there are; every other run must have its own result, never TimedOut, "too complicated" or a wrong result.
        Assert.All(explained, result => Assert.True(result is RuntimeError or ServerBusy, result.ToString()));
        Assert.All(correct, result => Assert.True(result is Passed or ServerBusy, result.ToString()));
        Assert.Contains(explained, result => result is RuntimeError);
        Assert.Contains(correct, result => result is Passed);
    }

    private static async Task KeepBusy(RoslynCodeRunner runner, string playerCode, CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            await Run(runner, playerCode);
        }
    }

    // A spell that hoards memory is stopped by the worker's heap limit, long before the CPU limit, and its worker is not reused.
    [Fact]
    public async Task Run_SpellThatHoardsMemory_IsStoppedQuicklyAndExplained()
    {
        using var executor = new OutOfProcessExecutor();
        var runner = new RoslynCodeRunner(executor);
        await Run(runner, "return \"ok\";");
        await executor.WaitUntilPoolIsWarmAsync();

        var watch = Stopwatch.StartNew();
        var result = await Run(runner, "var hoard = new List<int[]>(); while (true) { hoard.Add(new int[10_000_000]); }");
        watch.Stop();

        var error = Assert.IsType<RuntimeError>(result);
        Assert.Equal(PlayerMessages.UsedTooMuchMemory, error.Explanation);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(3), watch.Elapsed.ToString());
        Assert.DoesNotContain(executor.LastWorkerId!.Value, executor.WorkerIds);
    }

    // An OutOfMemoryException leaves a worker small (under the 300 MB reuse rule), so only the reply flag keeps it out of the pool.
    [Fact]
    public async Task Run_OutOfMemoryThrownByTheSpell_ExplainedAndTheWorkerIsNotReused()
    {
        using var executor = new OutOfProcessExecutor();
        var runner = new RoslynCodeRunner(executor);
        await Run(runner, "return \"ok\";");
        await executor.WaitUntilPoolIsWarmAsync();

        var error = Assert.IsType<RuntimeError>(await Run(runner, "throw new OutOfMemoryException();"));

        Assert.Equal(PlayerMessages.UsedTooMuchMemory, error.Explanation);
        Assert.DoesNotContain(executor.LastWorkerId!.Value, executor.WorkerIds);
    }

    // The worker itself stops serving after a run that hit the memory limit, even if the server keeps its pipe open.
    [Fact]
    public void Host_AfterARunThatHitTheMemoryLimit_ExitsWithoutReadingTheNextRequest()
    {
        var input = new MemoryStream();
        WorkerProtocol.WriteRequest(input, new WorkerRequest(new RunRequest(Template, "throw new OutOfMemoryException();", Validation), null));
        var firstRequestEnd = input.Position;
        WorkerProtocol.WriteRequest(input, new WorkerRequest(new RunRequest(Template, "return \"ok\";", Validation), null));
        input.Position = 0;
        var output = new MemoryStream();
        var console = Console.Out;
        try
        {
            Assert.Equal(0, WorkerHost.Run(input, output));
        }
        finally
        {
            Console.SetOut(console);
        }

        Assert.Equal(firstRequestEnd, input.Position);
    }

    // A runner that is not ready in time is the server being too busy: not a broken runner, not the player's fault.
    [Fact]
    public async Task Run_RunnerNotReadyInTime_AnswersThatTheServerIsBusyAndKillsIt()
    {
        using var executor = new OutOfProcessExecutor(startUpLimit: TimeSpan.FromMilliseconds(200));
        var runner = new RoslynCodeRunner(executor);

        Assert.IsType<ServerBusy>(await Run(runner, "return \"ok\";"));
        var slow = executor.LastWorkerId!.Value;

        Assert.DoesNotContain(slow, executor.WorkerIds);
        Assert.Throws<ArgumentException>(() => Process.GetProcessById(slow));
    }

    // A runner that writes a wrong first byte and then stays alive must not hang the request: it is killed and reported loudly.
    [Fact]
    public async Task Run_RunnerThatBreaksTheProtocolAndStaysAlive_IsKilledAndReportedLoudly()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        Directory.CreateDirectory(_brokenRunnerFolder);
        var fake = Path.Combine(_brokenRunnerFolder, "CodeQuest.Runner.cmd");
        await File.WriteAllTextAsync(fake, "@echo off\r\n<nul set /p =x\r\nping -n 60 127.0.0.1 >nul\r\n");
        _brokenExecutor = new OutOfProcessExecutor(fake);
        var clock = Stopwatch.StartNew();

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => Run(new RoslynCodeRunner(_brokenExecutor), "return \"ok\";"));

        Assert.Contains("did not exit", exception.Message);
        Assert.InRange(clock.Elapsed, TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(20));
    }

    [Fact]
    public async Task Run_NormalRunAfterABrokenOne_StillWorks() =>
        Assert.IsType<Passed>(await Run(new RoslynCodeRunner(), "return \"ok\";"));
}
