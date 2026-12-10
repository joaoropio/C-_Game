using System.Globalization;
using System.Text.RegularExpressions;
using CodeQuest.Core;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace CodeQuest.Engine;

// Explanations for the mistakes of the intermediate world (generics, delegates, events, records, nullable values).
// Names come from the quoted parts of the English message; what the player declared comes from `playerMembers`, so a
// library method that fails the same way keeps the original message.
internal sealed partial class PlayerCompiler
{
    private const string CannotInferTypeArgumentsErrorId = "CS0411";
    private const string ConstraintNotMetErrorId = "CS0311";
    private const string ConstraintNeedsTypeParameterConversionErrorId = "CS0314";
    private const string ConstraintNeedsBoxingErrorId = "CS0315";
    private const string WrongDelegateParameterCountErrorId = "CS1593";
    private const string EventOutsideItsTypeErrorId = "CS0070";
    private const string InitOnlyAssignedErrorId = "CS8852";

    private const string TypeKeyPrefix = "type:";
    private const string ValueCopyKeyPrefix = "with:";
    private const string DelegateKeyPrefix = "delegate:";

    private static readonly HashSet<string> NumericTypes =
        ["byte", "sbyte", "short", "ushort", "int", "uint", "long", "ulong", "float", "double", "decimal"];

    private static LocalizedText? ExplainIntermediateError(Diagnostic diagnostic, IReadOnlySet<string> playerMembers) =>
        diagnostic.Id switch
        {
            CannotInferTypeArgumentsErrorId => ExplainCannotInferTypeArguments(diagnostic, playerMembers),
            ConstraintNotMetErrorId or ConstraintNeedsTypeParameterConversionErrorId or ConstraintNeedsBoxingErrorId =>
                ExplainConstraintNotMet(diagnostic, playerMembers),
            WrongDelegateParameterCountErrorId => ExplainLambdaParameterCount(diagnostic, playerMembers),
            EventOutsideItsTypeErrorId => ExplainEventOutsideItsType(diagnostic),
            InitOnlyAssignedErrorId => ExplainInitOnlyAssigned(diagnostic, playerMembers),
            _ => null,
        };

    // What the player declared besides methods, fields and properties: types, and the delegates with their parameter
    // count; `with` only exists for records and structs.
    private static IEnumerable<string> DeclaredTypeKeys(IReadOnlyCollection<SyntaxNode> nodes, Func<SyntaxToken, bool> isPlayers)
    {
        var types = nodes.OfType<TypeDeclarationSyntax>().Where(type => isPlayers(type.Identifier)).ToList();
        var delegates = nodes.OfType<DelegateDeclarationSyntax>().Where(declaration => isPlayers(declaration.Identifier));
        return types.Select(type => TypeKey(type.Identifier.Text))
            .Concat(types.Where(type => type is RecordDeclarationSyntax or StructDeclarationSyntax)
                .Select(type => ValueCopyKeyPrefix + type.Identifier.Text))
            .Concat(delegates.Select(declaration => $"{DelegateKeyPrefix}{declaration.Identifier.Text}:{declaration.ParameterList.Parameters.Count}"));
    }

    private static string TypeKey(string name) => TypeKeyPrefix + name;

    // The generic method or type named by the compiler ("S.Larger<T>(T, T)", "Shelf<T>") belongs to the player.
    private static bool IsPlayersGeneric(IReadOnlySet<string> playerMembers, string[] path) =>
        IsPlayersMember(playerMembers, path) || playerMembers.Contains(TypeKey(path[^1]));

    // "The type arguments for method 'S.Larger<T>(T, T)' cannot be inferred from the usage."
    private static LocalizedText? ExplainCannotInferTypeArguments(Diagnostic diagnostic, IReadOnlySet<string> playerMembers)
    {
        if (QuotedNames(diagnostic) is not [var signature, ..]
            || !IsPlayersMember(playerMembers, SymbolPath(signature))
            || TypeParameters().Match(signature.Split('(')[0]) is not { Success: true } parameters)
        {
            return null;
        }

        return PlayerMessages.CannotInferTypeArguments(
            MethodNameOf(signature),
            parameters.Groups[1].Value.Split(',', StringSplitOptions.TrimEntries));
    }

    // "The type 'Rock' cannot be used as type parameter 'T' in the generic type or method 'S.Larger<T>(T, T)'. There is
    // no implicit reference conversion from 'Rock' to 'System.IComparable<Rock>'." The constraint is shown the way the
    // player wrote it: in terms of T.
    private static LocalizedText? ExplainConstraintNotMet(Diagnostic diagnostic, IReadOnlySet<string> playerMembers)
    {
        if (QuotedNames(diagnostic) is not [var argument, var parameter, var owner, _, var constraint]
            || !IsPlayersGeneric(playerMembers, SymbolPath(owner)))
        {
            return null;
        }

        var shortArgument = WithoutNamespaces(argument);
        var constraintInTermsOfT = Regex.Replace(
            WithoutNamespaces(constraint),
            $@"(?<![\w.]){Regex.Escape(shortArgument)}(?!\w)",
            parameter);
        return PlayerMessages.ConstraintNotMet(MethodNameOf(owner), parameter, constraintInTermsOfT, shortArgument);
    }

    private static string WithoutNamespaces(string text) => QualifierPrefix().Replace(text, "");

    // "Delegate 'Brew' does not take 2 arguments": only when the offending node is a lambda (calling a delegate with the
    // wrong number of arguments, or an anonymous method, report the same error but are other mistakes). The lambda says
    // how many parameters it has; the delegate's own count comes from its name.
    private static LocalizedText? ExplainLambdaParameterCount(Diagnostic diagnostic, IReadOnlySet<string> playerMembers)
    {
        if (QuotedNames(diagnostic) is not [var delegateName, ..]
            || ArrowOfLambda(diagnostic) is not { } lambda
            || DelegateParameterCount(delegateName, playerMembers) is not { } expected)
        {
            return null;
        }

        var actual = lambda is ParenthesizedLambdaExpressionSyntax parenthesized ? parenthesized.ParameterList.Parameters.Count : 1;
        return PlayerMessages.LambdaParameterCount(delegateName, expected, actual);
    }

    // The error sits on the `=>` of the lambda.
    private static LambdaExpressionSyntax? ArrowOfLambda(Diagnostic diagnostic) =>
        diagnostic.Location.SourceTree!.GetRoot().FindToken(diagnostic.Location.SourceSpan.Start)
            is { RawKind: (int)SyntaxKind.EqualsGreaterThanToken, Parent: LambdaExpressionSyntax lambda }
            ? lambda
            : null;

    // The common library delegates by their shape ("Func<int, bool>" takes 1 parameter), the player's by declaration.
    private static int? DelegateParameterCount(string delegateName, IReadOnlySet<string> playerMembers)
    {
        var name = WithoutTypeArguments(delegateName);
        var typeArguments = TopLevelTypeArgumentCount(delegateName);
        return name switch
        {
            "Func" when typeArguments > 0 => typeArguments - 1,
            "Action" => typeArguments,
            "Predicate" => 1,
            "Comparison" => 2,
            _ => PlayerDelegateParameterCount(playerMembers, name),
        };
    }

    private static int? PlayerDelegateParameterCount(IReadOnlySet<string> playerMembers, string name)
    {
        var prefix = $"{DelegateKeyPrefix}{name}:";
        return playerMembers.FirstOrDefault(member => member.StartsWith(prefix, StringComparison.Ordinal)) is { } key
            ? int.Parse(key[prefix.Length..], CultureInfo.InvariantCulture)
            : null;
    }

    // "Func<int, List<int>, bool>" -> 3; a name without type arguments -> 0.
    private static int TopLevelTypeArgumentCount(string typeName)
    {
        var start = typeName.IndexOf('<', StringComparison.Ordinal);
        if (start < 0)
        {
            return 0;
        }

        var depth = 0;
        var count = 1;
        foreach (var character in typeName[(start + 1)..])
        {
            depth += character switch { '<' => 1, '>' => -1, _ => 0 };
            count += character == ',' && depth == 0 ? 1 : 0;
        }

        return count;
    }

    // "The event 'Bell.Rang' can only appear on the left hand side of += or -= (except when used from within the type 'Bell')".
    private static LocalizedText? ExplainEventOutsideItsType(Diagnostic diagnostic) =>
        diagnostic.GetMessage(MessageCulture).StartsWith("The event '", StringComparison.Ordinal)
            && QuotedNames(diagnostic) is [var eventSymbol, var type, ..]
            ? PlayerMessages.EventOutsideItsClass(SymbolPath(type)[^1], SymbolPath(eventSymbol)[^1])
            : null;

    // "Cannot implicitly convert type 'int?' to 'int'": only the value type's own Nullable<T>, written as a plain
    // name or member path, so that `?? 0` and `.Value` can be appended to it.
    private static LocalizedText? ExplainNullableToValue(Diagnostic diagnostic)
    {
        var expression = SpanText(diagnostic);
        if (QuotedNames(diagnostic) is not [var source, var target]
            || source != target + "?"
            || !PlainValueExpression().IsMatch(expression))
        {
            return null;
        }

        return PlayerMessages.NullableToValue(expression, source, NumericTypes.Contains(target) ? "0" : "default");
    }

    // "Init-only property or indexer 'P.Name' can only be assigned in an object initializer, ...".
    private static LocalizedText? ExplainInitOnlyAssigned(Diagnostic diagnostic, IReadOnlySet<string> playerMembers)
    {
        if (QuotedNames(diagnostic) is not [var symbol, ..] || SymbolPath(symbol) is not [.., var type, var property])
        {
            return null;
        }

        if (playerMembers.Contains(ValueCopyKeyPrefix + type))
        {
            return PlayerMessages.InitOnlyChangedLater(property);
        }

        return playerMembers.Contains(TypeKey(type)) ? PlayerMessages.InitOnlyChangedLaterInClass(property, type) : null;
    }

    [GeneratedRegex(@"<([^<>]*)>$")]
    private static partial Regex TypeParameters();

    [GeneratedRegex(@"\b(?:[A-Za-z_]\w*\.)+(?=[A-Za-z_])")]
    private static partial Regex QualifierPrefix();

    [GeneratedRegex(@"^[A-Za-z_]\w*(\.[A-Za-z_]\w*)*(\(\))?$")]
    private static partial Regex PlainValueExpression();
}
