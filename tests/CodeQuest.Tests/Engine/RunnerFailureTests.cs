using CodeQuest.Core;
using CodeQuest.Core.Running;
using CodeQuest.Engine;

namespace CodeQuest.Tests.Engine;

// A runner that cannot work (not a blown stack) must be loud, and a reply must never be able to eat the server's memory.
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

    public void Dispose()
    {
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
    public async Task Run_NormalRunAfterABrokenOne_StillWorks() =>
        Assert.IsType<Passed>(await Run(new RoslynCodeRunner(), "return \"ok\";"));
}
