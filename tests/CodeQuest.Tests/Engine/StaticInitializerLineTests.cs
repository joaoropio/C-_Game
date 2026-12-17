using CodeQuest.Core;
using CodeQuest.Core.Running;
using CodeQuest.Engine;

namespace CodeQuest.Tests.Engine;

// World 3 (file scope): an error raised inside a static initialiser must still point at a player line.
// The guard-entry frame is filtered out, and the TypeInitializationException carries the access site.
//
// The third test builds the guard trip with plain types (World 3 allows no generics, and the World 4 expansion
// checker rejects the C<C<T>> static recursion that needs no member).
public class StaticInitializerLineTests
{
    private const string Template = "// {{PLAYER_CODE}}";

    private readonly RoslynCodeRunner _runner = new();

    private static string ValidationFor(string probe) => $$"""
        public static class Validation
        {
            public static global::System.Collections.Generic.IEnumerable<(string Case, string Expected, string Actual)> Run()
            {
                yield return ("probe", "1", global::System.Convert.ToString(Probe(), global::System.Globalization.CultureInfo.InvariantCulture)!);
            }

            private static object Probe()
            {
                {{probe}}
            }
        }
        """;

    private Task<RunResult> Run(string playerCode, string probe) =>
        _runner.RunAsync(new RunRequest(Template, playerCode, ValidationFor(probe)), Language.En, CancellationToken.None);

    [Fact]
    public async Task StaticFieldInitializerThatRecurses_PointsAtALine()
    {
        const string code = "class Golem\n{\n    static int X = Down(0);\n    static int Down(int n)\n    {\n        return Down(n + 1);\n    }\n    public static int Get() { return X; }\n}";

        var result = Assert.IsType<RuntimeError>(await Run(code, "return Golem.Get();"));

        Assert.Equal(PlayerMessages.InfiniteRecursion, result.Explanation);
        Assert.NotNull(result.Line);
        Assert.InRange(result.Line!.Value, 1, 9);
    }

    [Fact]
    public async Task StaticConstructorThatThrows_PointsAtTheThrow()
    {
        const string code = "class Golem\n{\n    static Golem()\n    {\n        throw new System.InvalidOperationException(\"x\");\n    }\n    public static int Get() { return 1; }\n}";

        var result = Assert.IsType<RuntimeError>(await Run(code, "return Golem.Get();"));

        Assert.Equal(PlayerMessages.StaticConstructorFailed("Golem"), result.Explanation);
        Assert.Equal(5, result.Line);
    }

    // A chain of types whose static constructors each hold a big frame (thirty-one 1 KB structs, the most a
    // body may have) and touch the next type: the stack runs out at the guard of some static constructor.
    // That frame is filtered out and the exception raised there holds no other player frame, so the only
    // player line left is where the first type was touched (the TypeInitializationException's trace).
    [Fact]
    public async Task StaticGuardTripInsideStaticConstructor_PointsAtTheAccess()
    {
        const int Types = 60;
        const int Locals = 31;
        var names = Enumerable.Range(0, Locals).Select(i => ((char)(i < 26 ? (char)(97 + i) : (char)(65 + i - 26))).ToString()).ToList();
        var chain = string.Concat(Enumerable.Range(0, Types).Select(i =>
            $"class G{i} {{ static G{i}() {{ Big {string.Join(",", names)}; {string.Join("=", names.Select(n => n + ".F0"))}=1; {(i + 1 < Types ? $"G{i + 1}.Touch();" : "")} }} public static void Touch() {{ }} }}\n"));
        var code = $"struct Big {{ {"public long " + string.Join(",", Enumerable.Range(0, 128).Select(i => $"F{i}")) + ";"}}}\n{chain}class Hero\n{{\n    public static void Go()\n    {{\n        G0.Touch();\n    }}\n}}";
        Assert.True(code.Length <= PlayerCodePrecheck.MaxLength, $"player code is {code.Length} characters");
        var touchLine = code.Split('\n').ToList().FindIndex(line => line == "        G0.Touch();") + 1;

        var result = Assert.IsType<RuntimeError>(await Run(code, "Hero.Go(); return 1;"));

        Assert.Equal(PlayerMessages.InfiniteRecursion, result.Explanation);
        Assert.Equal(touchLine, result.Line);
    }
}
