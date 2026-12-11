using CodeQuest.Core.Running;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

namespace CodeQuest.Engine;

internal static class PlayerCodePrecheck
{
    // Roslyn's parser and binder recurse once per nesting level: past this length, code that is nothing but
    // nesting can overflow even the large compile stack. No lesson needs a spell this long.
    internal const int MaxLength = 20_000;

    public static CodeRejected? Check(string playerCode)
    {
        if (playerCode.Length > MaxLength)
        {
            return new CodeRejected(PlayerMessages.SpellTooLong, null);
        }

        var tokens = SyntaxFactory.ParseTokens(playerCode)
            .Where(t => !t.IsKind(SyntaxKind.EndOfFileToken))
            .ToList();
        if (tokens.Count == 0)
        {
            return new CodeRejected(PlayerMessages.NoSpellWritten, null);
        }

        var lines = SourceText.From(playerCode).Lines;
        var openBraceLines = new Stack<int>();
        foreach (var token in tokens)
        {
            var line = lines.GetLineFromPosition(token.SpanStart).LineNumber + 1;
            if (token.IsKind(SyntaxKind.OpenBraceToken))
            {
                openBraceLines.Push(line);
            }
            else if (token.IsKind(SyntaxKind.CloseBraceToken) && !openBraceLines.TryPop(out _))
            {
                return new CodeRejected(PlayerMessages.ExtraClosingBrace(line), line);
            }
        }

        return openBraceLines.Count > 0
            ? new CodeRejected(PlayerMessages.UnclosedBrace(openBraceLines.Peek()), openBraceLines.Peek())
            : null;
    }
}
