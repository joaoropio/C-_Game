using CodeQuest.Core;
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

    private readonly List<OutOfProcessExecutor> _executors = [];

    public void Dispose()
    {
        _executors.ForEach(executor => executor.Dispose());
        if (Directory.Exists(_brokenRunnerFolder))
        {
            Directory.Delete(_brokenRunnerFolder, recursive: true);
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
        return new RoslynCodeRunner(new OutOfProcessExecutor(broken));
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
        // The correct runs have warm runners of their own, so they do not wait for a fresh runner to start among the busy ones.
        var correctRunners = Enumerable.Range(0, 8).Select(_ => WarmRunner()).ToList();
        foreach (var warm in correctRunners)
        {
            Assert.IsType<Passed>(await Run(warm, "return \"ok\";"));
        }

        var busy = Enumerable.Range(0, Math.Min(Environment.ProcessorCount * 2, 32))
            .Select(_ => Run(new RoslynCodeRunner(), Endless))
            .ToList();
        await Task.Delay(500);

        var correct = await Task.WhenAll(correctRunners.Select(runner => Run(runner, "return \"ok\";")));

        Assert.All(correct, result => Assert.IsType<Passed>(result));
        // Starting dozens of fresh runners at once can use up the 5 s for reading the spell: that answer is as good as a time-out here.
        Assert.All(await Task.WhenAll(busy), result => Assert.True(result is TimedOut or CodeRejected, result.ToString()));
    }

    private RoslynCodeRunner WarmRunner()
    {
        var executor = new OutOfProcessExecutor();
        _executors.Add(executor);
        return new RoslynCodeRunner(executor);
    }

    [Fact]
    public async Task Run_NormalRunAfterABrokenOne_StillWorks() =>
        Assert.IsType<Passed>(await Run(new RoslynCodeRunner(), "return \"ok\";"));
}
