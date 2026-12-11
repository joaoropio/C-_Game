using System.Text;
using CodeQuest.Core;
using CodeQuest.Core.Running;
using CodeQuest.Engine;

namespace CodeQuest.Tests.Engine;

// Roslyn's parser and binder recurse once per level of nesting, and a stack overflow ends the whole server. The engine
// answers with a length cap and a compile on a thread with a large stack. Each family below overflowed the old
// in-process compile (confirmed in a throwaway copy), so if the large stack is lost these tests crash the test host:
// that is the signal. Never raise the sizes without trying them in a scratchpad copy first.
public class CompileBoundsTests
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

    private readonly RoslynCodeRunner _runner = new();

    private static string Repeat(string text, int times) => new StringBuilder().Insert(0, text, times).ToString();

    private Task<RunResult> Run(string playerCode, int world = 4, CancellationToken cancellationToken = default) =>
        _runner.RunAsync(new RunRequest(Template, playerCode, Validation, world), Language.En, cancellationToken);

    [Fact]
    public async Task Run_DeeplyNestedParentheses_FinishesWithoutCrashing()
    {
        var result = await Run("class A { int x = " + Repeat("(", 4000) + "1" + Repeat(")", 4000) + "; }");

        Assert.IsType<Passed>(result);
    }

    [Fact]
    public async Task Run_DeeplyNestedGenericTypes_FinishesWithoutCrashing()
    {
        var result = await Run("class A { " + Repeat("List<", 800) + "int" + Repeat(">", 800) + " x; }");

        Assert.IsType<Passed>(result);
    }

    [Fact]
    public async Task Run_DeeplyNestedTupleTypes_AreRejectedWithAnExplanation()
    {
        var result = await Run("class A<T> { " + Repeat("(int, ", 1000) + "T" + Repeat(")", 1000) + " x; }");

        var rejected = Assert.IsType<CodeRejected>(result);
        Assert.Contains("too big", rejected.Reason.En);
    }

    [Fact]
    public async Task Run_DeeplyNestedStructs_FinishWithoutCrashing()
    {
        var result = await Run(Repeat("struct S { int a; ", 850) + Repeat("}", 850), world: 3);

        Assert.IsType<CompilationFailed>(result);
    }

    [Fact]
    public async Task Run_LongSelectChain_IsRejectedAsTooLong()
    {
        var result = await Run("class A { static int F() => new[] { 1 }" + Repeat(".Select(a => a)", 2200) + ".Sum(); }");

        var rejected = Assert.IsType<CodeRejected>(result);
        Assert.Equal("The spell is too long (more than 20,000 characters).", rejected.Reason.En);
        Assert.Equal("O feitiço é comprido demais (mais de 20 000 caracteres).", rejected.Reason.Pt);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    public async Task Run_CodeOverTheLimit_IsRejectedInEveryWorldBeforeCompiling(int world)
    {
        var result = await Run("int a = 1;" + new string(' ', PlayerCodePrecheck.MaxLength), world);

        Assert.IsType<CodeRejected>(result);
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
    }
}
