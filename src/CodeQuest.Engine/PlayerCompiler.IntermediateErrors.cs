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
    private const string UnreachableArmErrorId = "CS8510";
    private const string UnreachableCaseErrorId = "CS8120";
    private const string WithOnNonRecordErrorId = "CS8858";
    private const string VariableInOrOrNotPatternErrorId = "CS8780";
    private const string NullToTypeParameterErrorId = "CS0403";

    private const string TypeKeyPrefix = "type:";
    private const string ValueCopyKeyPrefix = "with:";
    private const string DelegateKeyPrefix = "delegate:";

    private static readonly HashSet<string> NumericTypes =
        ["byte", "sbyte", "short", "ushort", "int", "uint", "long", "ulong", "float", "double", "decimal"];

    private static LocalizedText? ExplainIntermediateError(
        Diagnostic diagnostic,
        IReadOnlySet<string> playerMembers,
        bool insidePlayerCode) =>
        diagnostic.Id switch
        {
            CannotInferTypeArgumentsErrorId => ExplainCannotInferTypeArguments(diagnostic, playerMembers, insidePlayerCode),
            ConstraintNotMetErrorId or ConstraintNeedsTypeParameterConversionErrorId or ConstraintNeedsBoxingErrorId =>
                ExplainConstraintNotMet(diagnostic, playerMembers),
            WrongDelegateParameterCountErrorId => ExplainLambdaParameterCount(diagnostic, playerMembers),
            EventOutsideItsTypeErrorId => ExplainEventOutsideItsType(diagnostic),
            InitOnlyAssignedErrorId => ExplainInitOnlyAssigned(diagnostic, playerMembers),
            NullToTypeParameterErrorId => ExplainNullToTypeParameter(diagnostic),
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
    // The hidden Validation calling the player's method: the call is not the player's to change, so the only thing to
    // tell is that a type parameter with no parameter of its type can never be guessed.
    private static LocalizedText? ExplainCannotInferTypeArguments(
        Diagnostic diagnostic,
        IReadOnlySet<string> playerMembers,
        bool insidePlayerCode)
    {
        if (QuotedNames(diagnostic) is not [var signature, ..]
            || !IsPlayersMember(playerMembers, SymbolPath(signature))
            || TypeParameters().Match(signature.Split('(')[0]) is not { Success: true } match)
        {
            return null;
        }

        var method = MethodNameOf(signature);
        var typeParameters = match.Groups[1].Value.Split(',', StringSplitOptions.TrimEntries);
        if (insidePlayerCode)
        {
            return PlayerMessages.CannotInferTypeArguments(method, typeParameters);
        }

        var parameterList = signature[signature.IndexOf('(', StringComparison.Ordinal)..];
        return typeParameters.FirstOrDefault(name => !Regex.IsMatch(parameterList, $@"\b{Regex.Escape(name)}\b")) is { } unused
            ? PlayerMessages.TypeParameterNotInParameters(method, unused)
            : null;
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
            || LambdaOfError(diagnostic) is not { } lambda
            || DelegateParameterCount(delegateName, playerMembers) is not { } expected)
        {
            return null;
        }

        var actual = lambda is ParenthesizedLambdaExpressionSyntax parenthesized ? parenthesized.ParameterList.Parameters.Count : 1;
        return PlayerMessages.LambdaParameterCount(delegateName, expected, actual);
    }

    // A delegate or event called with the wrong number of arguments: `Rang(times)` (CS1593) or `Rang.Invoke(times)` and
    // `Rang?.Invoke(times)` (CS1501) on an `Action`. Only for calls in the player's code that the semantic model sees,
    // and only in the intermediate world, where delegates and events exist.
    private static LocalizedText? ExplainDelegateCallArguments(Diagnostic diagnostic, SemanticModel? model, bool intermediate)
    {
        if (!intermediate
            || model is null
            || diagnostic.Location.SourceTree is not { } tree
            || tree != model.SyntaxTree
            || tree.GetRoot().FindNode(diagnostic.Location.SourceSpan).AncestorsAndSelf().OfType<InvocationExpressionSyntax>().FirstOrDefault() is not { } invocation
            || DelegateCalled(invocation, model) is not (var called, INamedTypeSymbol { DelegateInvokeMethod: { } invoke } type))
        {
            return null;
        }

        var arguments = invocation.ArgumentList.Arguments;
        if (arguments.Count == invoke.Parameters.Length || called is not (IdentifierNameSyntax or MemberAccessExpressionSyntax))
        {
            return null;
        }

        var name = called is MemberAccessExpressionSyntax access ? access.Name.Identifier.Text : ((IdentifierNameSyntax)called).Identifier.Text;
        var delegateName = type.WithNullableAnnotation(NullableAnnotation.NotAnnotated).ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat);
        var sent = IsLibraryAction(type)
            ? arguments.Select(argument => model.GetTypeInfo(argument.Expression, CompileBudget.Token).Type).ToList()
            : [];
        var sentNames = sent.All(argumentType => argumentType is { TypeKind: not TypeKind.Error }) && sent.Count > 0
            ? sent.Select(argumentType => argumentType!.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)).ToList()
            : null;
        return PlayerMessages.DelegateCallArguments(name, delegateName, invoke.Parameters.Length, sentNames);
    }

    // The expression that holds the delegate: `Rang` in `Rang(1)`, `Rang.Invoke(1)` and `Rang?.Invoke(1)`.
    private static (ExpressionSyntax? Called, ITypeSymbol? Type) DelegateCalled(InvocationExpressionSyntax invocation, SemanticModel model)
    {
        ExpressionSyntax? holder = invocation.Expression switch
        {
            MemberAccessExpressionSyntax { Name.Identifier.Text: "Invoke" } access => access.Expression,
            MemberBindingExpressionSyntax { Name.Identifier.Text: "Invoke" } when invocation.Parent is ConditionalAccessExpressionSyntax conditional => conditional.Expression,
            var other => other,
        };
        var type = model.GetTypeInfo(holder, CompileBudget.Token).Type;
        if (type is { TypeKind: TypeKind.Delegate })
        {
            return (holder, type);
        }

        return invocation.Expression is MemberAccessExpressionSyntax or MemberBindingExpressionSyntax && model.GetTypeInfo(invocation.Expression, CompileBudget.Token).Type is { TypeKind: TypeKind.Delegate } direct
            ? (invocation.Expression, direct)
            : (null, null);
    }

    private static bool IsLibraryAction(INamedTypeSymbol type) =>
        type.OriginalDefinition.Name == "Action" && type.ContainingNamespace.ToDisplayString() == "System";

    // The error sits on the `=>` of the lambda, or on the whole `event += lambda` / `event -= lambda` when the lambda is
    // being subscribed.
    private static LambdaExpressionSyntax? LambdaOfError(Diagnostic diagnostic)
    {
        var root = diagnostic.Location.SourceTree!.GetRoot();
        var span = diagnostic.Location.SourceSpan;
        return root.FindToken(span.Start) is { RawKind: (int)SyntaxKind.EqualsGreaterThanToken, Parent: LambdaExpressionSyntax arrowOwner }
            ? arrowOwner
            : root.FindNode(span) is AssignmentExpressionSyntax { RawKind: (int)SyntaxKind.AddAssignmentExpression or (int)SyntaxKind.SubtractAssignmentExpression, Right: LambdaExpressionSyntax subscribed }
                && subscribed.FullSpan.End == span.End
                ? subscribed
                : null;
    }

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

    // "The receiver type 'P' is not a valid record type and is not a struct type." The advice to write `record P(...)` only
    // fits a non-generic class the player declared; a string, a library type, an interface or a type parameter cannot
    // become a record, so those only learn what `with` works on.
    private static LocalizedText ExplainWithOnNonRecord(Diagnostic diagnostic, SemanticModel? model, IReadOnlySet<string> playerMembers)
    {
        var receiver = model is not null
            && diagnostic.Location.SourceTree == model.SyntaxTree
            && diagnostic.Location.SourceTree!.GetRoot().FindNode(diagnostic.Location.SourceSpan)
                .AncestorsAndSelf().OfType<WithExpressionSyntax>().FirstOrDefault() is { } with
                ? model.GetTypeInfo(with.Expression, CompileBudget.Token).Type
                : null;
        return receiver is INamedTypeSymbol { TypeKind: TypeKind.Class, IsGenericType: false, IsRecord: false } type
            && playerMembers.Contains(TypeKey(type.Name))
            ? PlayerMessages.WithOnAClass(type.Name)
            : PlayerMessages.WithOnANonRecord;
    }

    // "Argument 1: cannot convert from 'int' to 'System.Func<int, int>'" for `ApplyTwice(Double(3), 3)`: the player called
    // the method where the method itself is wanted.
    private static LocalizedText? ExplainCallPassedAsDelegate(Diagnostic diagnostic, SemanticModel? model, bool intermediate)
    {
        if (!intermediate
            || model is null
            || diagnostic.Location.SourceTree != model.SyntaxTree
            || diagnostic.Location.SourceTree!.GetRoot().FindNode(diagnostic.Location.SourceSpan).AncestorsAndSelf().OfType<ArgumentSyntax>().FirstOrDefault()
                is not { Expression: InvocationExpressionSyntax { Expression: IdentifierNameSyntax or MemberAccessExpressionSyntax } call, Parent: ArgumentListSyntax { Parent: { } receiver } list } argument
            || model.GetSymbolInfo(call, CompileBudget.Token).Symbol is not IMethodSymbol)
        {
            return null;
        }

        var index = list.Arguments.IndexOf(argument);
        var info = model.GetSymbolInfo(receiver, CompileBudget.Token);
        var wantsADelegate = (info.Symbol is { } resolved ? [resolved] : info.CandidateSymbols).OfType<IMethodSymbol>()
            .Any(method => index < method.Parameters.Length && method.Parameters[index].Type.TypeKind == TypeKind.Delegate);
        return wantsADelegate
            ? PlayerMessages.CallPassedAsMethod(call.Expression is MemberAccessExpressionSyntax access ? access.Name.Identifier.Text : ((IdentifierNameSyntax)call.Expression).Identifier.Text)
            : null;
    }

    // Calling an event from outside its class (`b.Rang(1)`) is one mistake, reported by CS0070; the compiler then also
    // checks the call against the delegate (wrong argument count), which only says the same thing a second time.
    private static List<Diagnostic> DropFollowUpsOfEventCalledOutside(List<Diagnostic> diagnostics)
    {
        var calls = diagnostics
            .Where(d => d.Id == EventOutsideItsTypeErrorId && d.Location.SourceTree is not null)
            .Select(d => d.Location.SourceTree!.GetRoot().FindNode(d.Location.SourceSpan).AncestorsAndSelf().OfType<InvocationExpressionSyntax>().FirstOrDefault())
            .OfType<InvocationExpressionSyntax>()
            .ToHashSet();
        return calls.Count == 0
            ? diagnostics
            : diagnostics
                .Where(d => d.Id == EventOutsideItsTypeErrorId
                    || d.Location.SourceTree is null
                    || !d.Location.SourceTree.GetRoot().FindNode(d.Location.SourceSpan).AncestorsAndSelf().Any(calls.Contains))
                .ToList();
    }

    // "Cannot implicitly convert type 'int?' to 'int'": only the value type's own Nullable<T>, written as a plain
    // name or member path, so that `?? 0` and `.Value` can be appended to it.
    // Only in the player's own code: the Validation's expression is not something the player can add `??` to. A
    // conditional (`power == null ? 0 : power`) is explained through its single plain branch.
    private static LocalizedText? ExplainNullableToValue(Diagnostic diagnostic, bool insidePlayerCode)
    {
        if (!insidePlayerCode
            || QuotedNames(diagnostic) is not [var source, var target]
            || !IsNullableOf(source, target)
            || NullableExpression(diagnostic) is not { } expression)
        {
            return null;
        }

        return PlayerMessages.NullableToValue(expression, source, ValueWhenNull(target));
    }

    // `int?` is the nullable of `int`, and of any other numeric type it can be asked for (`Math.Abs(power)` tries `short`,
    // `byte`, `decimal`... first): `?? 0` is right for all of them.
    private static bool IsNullableOf(string source, string target) =>
        source == target + "?" || source.EndsWith('?') && NumericTypes.Contains(source[..^1]) && NumericTypes.Contains(target);

    private static string? NullableExpression(Diagnostic diagnostic)
    {
        var text = SpanText(diagnostic);
        if (IsPlainValue(text))
        {
            return text;
        }

        var branches = diagnostic.Location.SourceTree!.GetRoot().FindNode(diagnostic.Location.SourceSpan) is ConditionalExpressionSyntax conditional
            && conditional.Span == diagnostic.Location.SourceSpan
            ? new[] { conditional.WhenTrue.ToString(), conditional.WhenFalse.ToString() }.Where(IsPlainValue).ToList()
            : [];
        return branches is [var only] ? only : null;
    }

    private static bool IsPlainValue(string text) => PlainValueExpression().IsMatch(text)
        && text.Split('.').Select((part, index) => index == 0 && part == "this" ? "" : part.Replace("()", ""))
            .All(part => part.Length == 0 || SyntaxFacts.GetKeywordKind(part) == SyntaxKind.None);

    private static string ValueWhenNull(string type) => type switch
    {
        _ when NumericTypes.Contains(type) => "0",
        "bool" => "false",
        _ => "default",
    };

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

    // "There is no argument given that corresponds to the required parameter 'comparisonType' of
    // 'MemoryExtensions.CompareTo(...)'": `a.CompareTo(b)` on a T with no constraints binds to a library extension method.
    // An extension method the player did not write is not something the player forgot an argument for.
    private static LocalizedText? ExplainMissingArgumentsOfCall(Diagnostic diagnostic, SemanticModel? model)
    {
        if (model is null || model.SyntaxTree != diagnostic.Location.SourceTree)
        {
            return ExplainMissingArguments(diagnostic);
        }

        var invocation = diagnostic.Location.SourceTree!.GetRoot().FindNode(diagnostic.Location.SourceSpan)
            .AncestorsAndSelf().OfType<InvocationExpressionSyntax>().FirstOrDefault();
        if (invocation?.Expression is not MemberAccessExpressionSyntax access)
        {
            return ExplainMissingArguments(diagnostic);
        }

        if (access.Name.Identifier.Text == "CompareTo"
            && model.GetTypeInfo(access.Expression, CompileBudget.Token).Type is ITypeParameterSymbol { HasReferenceTypeConstraint: false, HasValueTypeConstraint: false, HasConstructorConstraint: false, HasNotNullConstraint: false, HasUnmanagedTypeConstraint: false, ConstraintTypes.IsEmpty: true } typeParameter)
        {
            return PlayerMessages.TypeParameterCannotCompare(typeParameter.Name);
        }

        return IsLibraryExtensionMethod(diagnostic, model, access) ? null : ExplainMissingArguments(diagnostic);
    }

    // A call that failed to bind has no candidate symbols, so the owner named by the message ("...parameter 'x' of
    // 'MemoryExtensions.CompareTo(...)'") is looked up among the types in scope: a library static class called on a value
    // (not on a type name) is an extension method.
    private static bool IsLibraryExtensionMethod(Diagnostic diagnostic, SemanticModel model, MemberAccessExpressionSyntax access) =>
        QuotedNames(diagnostic) is [_, var signature, ..]
        && SymbolPath(signature) is [.., var owner, _]
        && model.GetSymbolInfo(access.Expression, CompileBudget.Token).Symbol is not INamedTypeSymbol
        && model.LookupNamespacesAndTypes(access.Name.SpanStart, null, owner)
            .OfType<INamedTypeSymbol>()
            .Any(type => type.IsStatic && type.DeclaringSyntaxReferences.IsEmpty);

    // "Operator '>' cannot be applied to operands of type 'T' and 'T'": T is a type parameter of the enclosing generic.
    private static LocalizedText? ExplainTypeParameterOperator(Diagnostic diagnostic)
    {
        if (QuotedNames(diagnostic) is not [var op, var left, var right]
            || left != right
            || op is not ("<" or ">" or "<=" or ">="))
        {
            return null;
        }

        var node = diagnostic.Location.SourceTree!.GetRoot().FindNode(diagnostic.Location.SourceSpan);
        var typeParameters = node.Ancestors().SelectMany(ancestor => ancestor switch
        {
            MethodDeclarationSyntax method => method.TypeParameterList?.Parameters.Select(parameter => parameter.Identifier.Text),
            LocalFunctionStatementSyntax function => function.TypeParameterList?.Parameters.Select(parameter => parameter.Identifier.Text),
            TypeDeclarationSyntax type => type.TypeParameterList?.Parameters.Select(parameter => parameter.Identifier.Text),
            _ => null,
        } ?? []);
        return typeParameters.Contains(left) ? PlayerMessages.TypeParameterOperator(left) : null;
    }

    // "Cannot convert null to type parameter 'T' because it could be a non-nullable value type."
    private static LocalizedText? ExplainNullToTypeParameter(Diagnostic diagnostic) =>
        QuotedNames(diagnostic) is [var typeParameter, ..] ? PlayerMessages.NullToTypeParameter(typeParameter) : null;

    [GeneratedRegex(@"<([^<>]*)>$")]
    private static partial Regex TypeParameters();

    [GeneratedRegex(@"\b(?:[A-Za-z_]\w*\.)+(?=[A-Za-z_])")]
    private static partial Regex QualifierPrefix();

    [GeneratedRegex(@"^[A-Za-z_]\w*(\.[A-Za-z_]\w*)*(\(\))?$")]
    private static partial Regex PlainValueExpression();
}
