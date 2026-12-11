using CodeQuest.Core.Running;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace CodeQuest.Engine;

// A level's Validation may declare types for the player to use (the Ingredient of the LINQ level). A player type with
// the same name would clash inside the hidden file with an error that has no line, so it is rejected on the player's line.
// It runs after the member checks, so the wrapper class a class-scope template declares (`Spell`, which the Validation
// reopens) is never mistaken for a type the level gives: the player cannot declare types there at all.
internal static class GivenTypeChecker
{
    private const string ValidationTypeName = "Validation";

    public static CodeRejected? Check(SyntaxNode validationRoot, SyntaxNode playerRoot, int playerLineOffset, int playerLineCount)
    {
        var given = DeclaredNames(validationRoot).Where(name => name != ValidationTypeName).ToHashSet();
        if (given.Count == 0)
        {
            return null;
        }

        foreach (var node in playerRoot.DescendantNodes())
        {
            CompileBudget.ThrowIfOver();
            var line = node.GetLocation().GetLineSpan().StartLinePosition.Line;
            if (line >= playerLineOffset && line < playerLineOffset + playerLineCount
                && NameOf(node) is { } name && given.Contains(name))
            {
                return new CodeRejected(PlayerMessages.TypeAlreadyGiven(name), line + 1 - playerLineOffset);
            }
        }

        return null;
    }

    private static IEnumerable<string> DeclaredNames(SyntaxNode validationRoot) =>
        validationRoot.ChildNodes().Select(NameOf).OfType<string>();

    private static string? NameOf(SyntaxNode node) => node switch
    {
        BaseTypeDeclarationSyntax type => type.Identifier.ValueText,
        DelegateDeclarationSyntax declaration => declaration.Identifier.ValueText,
        _ => null,
    };
}
