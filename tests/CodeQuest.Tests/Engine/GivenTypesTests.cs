using CodeQuest.Core;
using CodeQuest.Core.Running;
using CodeQuest.Engine;

namespace CodeQuest.Tests.Engine;

// A level's Validation may declare types the player uses (Ingredient in the LINQ level). A player type with the same
// name would clash inside the hidden file (CS0101, no line), so it is rejected on the player's own line.
public class GivenTypesTests
{
    private const string Template = "// {{PLAYER_CODE}}";

    private const string GivingValidation = """
        public class Gift { }

        public enum Colour { Red }

        public static class Validation
        {
            public static global::System.Collections.Generic.IEnumerable<(string Case, string Expected, string Actual)> Run()
            {
                yield return ("probe", "1", "1");
            }
        }
        """;

    private const string PlainValidation = """
        public static class Validation
        {
            public static global::System.Collections.Generic.IEnumerable<(string Case, string Expected, string Actual)> Run()
            {
                yield return ("probe", "1", "1");
            }
        }
        """;

    private readonly RoslynCodeRunner _runner = new();

    private Task<RunResult> Run(string playerCode, string validation = GivingValidation, int world = 4) =>
        _runner.RunAsync(new RunRequest(Template, playerCode, validation, world), Language.En, CancellationToken.None);

    [Theory]
    [InlineData("class Gift { }", "Gift", 1)]
    [InlineData("static class Other { }\n\nstruct Gift { }", "Gift", 3)]
    [InlineData("enum Colour { Blue }", "Colour", 1)]
    [InlineData("static class Other\n{\n    class Gift { }\n}", "Gift", 3)]
    public async Task PlayerTypeWithAGivenName_IsRejectedOnItsLine(string playerCode, string name, int line)
    {
        var rejected = Assert.IsType<CodeRejected>(await Run(playerCode));

        Assert.Equal(line, rejected.Line);
        Assert.Equal($"\"{name}\" is already given by the level: use it, don't declare it.", rejected.Reason.En);
        Assert.Equal($"\"{name}\" já é dado pelo nível: usa-o, não o declares.", rejected.Reason.Pt);
    }

    [Fact]
    public async Task PlayerTypeNamedLikeAGivenTypeInWorldThree_IsRejectedToo() =>
        Assert.Equal(1, Assert.IsType<CodeRejected>(await Run("class Gift { }", world: 3)).Line);

    [Fact]
    public async Task OtherTypeNames_AreNotAffected() =>
        Assert.IsType<Passed>(await Run("class Present { }"));

    [Fact]
    public async Task LevelThatGivesNoTypes_AcceptsAnyName() =>
        Assert.IsType<Passed>(await Run("class Gift { }", PlainValidation));

    // The class a class-scope template declares (the Validation reopens it) is not a type the level gives.
    [Fact]
    public async Task ClassScopeTemplateWrapper_IsNotReportedAsGivenByTheLevel()
    {
        const string wrapped = "public partial class Spell { public static class Validation { public static global::System.Collections.Generic.IEnumerable<(string Case, string Expected, string Actual)> Run() { yield return (\"p\", \"1\", \"1\"); } } }";

        var rejected = Assert.IsType<CodeRejected>(await _runner.RunAsync(
            new RunRequest("public partial class Spell\n{\n    // {{PLAYER_CODE}}\n}", "class Spell { }", wrapped, 2),
            Language.En,
            CancellationToken.None));

        Assert.DoesNotContain("already given", rejected.Reason.En);
    }
}
