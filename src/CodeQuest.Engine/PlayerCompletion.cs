using CodeQuest.Core.Running;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace CodeQuest.Engine;

// What the editor may suggest at the cursor: Roslyn's view of the very source the compiler builds for a run, minus what the
// run would reject (ForbiddenApiChecker), the engine's own names and the level's hidden validation. It runs in the runner
// process like every other thing done with the player's text.
internal static class PlayerCompletion
{
    internal const int MaxItems = 300;

    private const string EnginePrefix = "__";

    // Keywords a lesson may use. Missing on purpose: namespace, async, await, unsafe, stackalloc, extern, fixed, volatile,
    // dynamic, goto (never taught), typeof, sizeof, lock, operators and conversions (no lesson needs them).
    private static readonly string[] Keywords =
    [
        "abstract", "as", "base", "bool", "break", "byte", "case", "catch", "char", "checked", "class", "const", "continue",
        "decimal", "default", "do", "double", "else", "enum", "false", "finally", "float", "for", "foreach", "if", "in",
        "int", "interface", "internal", "is", "long", "new", "null", "object", "out", "override", "params", "private",
        "protected", "public", "readonly", "ref", "return", "sbyte", "sealed", "short", "static", "string", "struct",
        "switch", "this", "throw", "true", "try", "uint", "ulong", "ushort", "using", "var", "virtual", "void", "while",
        "yield",
    ];

    // From World 4 on only.
    private static readonly string[] IntermediateKeywords = ["delegate", "event", "record"];

    private static readonly SymbolDisplayFormat DetailFormat = new(
        genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters,
        memberOptions: SymbolDisplayMemberOptions.IncludeContainingType | SymbolDisplayMemberOptions.IncludeParameters | SymbolDisplayMemberOptions.IncludeType,
        parameterOptions: SymbolDisplayParameterOptions.IncludeType | SymbolDisplayParameterOptions.IncludeName,
        localOptions: SymbolDisplayLocalOptions.IncludeType,
        kindOptions: SymbolDisplayKindOptions.IncludeTypeKeyword,
        miscellaneousOptions: SymbolDisplayMiscellaneousOptions.UseSpecialTypes | SymbolDisplayMiscellaneousOptions.UseAsterisksInMultiDimensionalArrays);

    public static IReadOnlyList<CompletionItem> Complete(CompletionRequest request)
    {
        var source = PlayerCompiler.BuildWritten(request.Template, request.PlayerCode, request.ValidationSource, request.World);
        var text = source.Written.GetText();
        var lineIndex = source.MarkerIndex + Math.Clamp(request.Line, 1, source.PlayerLineCount) - 1;
        var line = text.Lines[lineIndex];
        var position = Math.Min(line.Start + Math.Max(request.Column - 1, 0), line.End);
        var model = source.Compilation.GetSemanticModel(source.Written);
        var root = source.Written.GetRoot();

        var symbols = MembersOfTheExpressionBeforeTheDot(model, root, position, out var afterDot)
            ?? model.LookupSymbols(position).AsEnumerable();
        var candidates = symbols
            .Where(symbol => IsOffered(model, position, symbol))
            .Select(ToItem)
            .Where(item => item is not null)
            .Select(item => item!);
        if (!afterDot)
        {
            candidates = candidates.Concat(KeywordsOf(request.World).Select(word => new CompletionItem(word, CompletionKind.Keyword, "")));
        }

        // Over the cap, the types and namespaces of the library go first: they are the bulk, and a keyword or a member the
        // player is looking for must never be the one cut. (The editor narrows by what is typed.)
        return candidates
            .GroupBy(item => item.Label, StringComparer.Ordinal)
            .Select(Collapse)
            .OrderBy(item => item.Kind is CompletionKind.Type or CompletionKind.Namespace)
            .ThenBy(item => item.Label, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.Label, StringComparer.Ordinal)
            .Take(MaxItems)
            .OrderBy(item => item.Label, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.Label, StringComparer.Ordinal)
            .ToList();
    }

    private static IEnumerable<string> KeywordsOf(int world) =>
        PlayerWorld.IsIntermediate(world) ? Keywords.Concat(IntermediateKeywords) : Keywords;

    // Null when the cursor is not right after a dot (or after the start of a name that follows one).
    private static IEnumerable<ISymbol>? MembersOfTheExpressionBeforeTheDot(SemanticModel model, SyntaxNode root, int position, out bool afterDot)
    {
        afterDot = false;
        if (position == 0)
        {
            return null;
        }

        var token = root.FindToken(position - 1);
        if (token.IsKind(SyntaxKind.IdentifierToken) && token.Span.End == position)
        {
            token = token.GetPreviousToken();
        }

        if (!token.IsKind(SyntaxKind.DotToken))
        {
            return null;
        }

        var (expression, conditional) = token.Parent switch
        {
            MemberAccessExpressionSyntax access => (access.Expression, false),
            QualifiedNameSyntax qualified => (qualified.Left, false),
            MemberBindingExpressionSyntax binding when binding.Ancestors().OfType<ConditionalAccessExpressionSyntax>().FirstOrDefault() is { } outer => (outer.Expression, true),
            _ => ((ExpressionSyntax?)null, false),
        };
        if (expression is null)
        {
            return null;
        }

        afterDot = true;
        var symbol = model.GetSymbolInfo(expression).Symbol;
        switch (symbol)
        {
            case INamespaceSymbol ns:
                return model.LookupSymbols(position, ns);
            case ITypeSymbol type:
                return model.LookupStaticMembers(position, type);
        }

        var instanceType = model.GetTypeInfo(expression).Type;
        if (conditional && instanceType is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable)
        {
            instanceType = nullable.TypeArguments[0];
        }

        return instanceType is null or IErrorTypeSymbol
            ? []
            : model.LookupSymbols(position, instanceType, includeReducedExtensionMethods: true);
    }

    private static bool IsOffered(SemanticModel model, int position, ISymbol symbol)
    {
        if (symbol.IsImplicitlyDeclared
            || symbol.Name.Length == 0
            || symbol.Name.StartsWith(EnginePrefix, StringComparison.Ordinal)
            || symbol.Name == RoslynCodeRunner.ValidationTypeName
            || symbol.Name.Contains('<')
            || symbol.Name.Contains('.')
            || !model.IsAccessible(position, symbol)
            || ForbiddenApiChecker.IsForbidden(symbol)
            || symbol is INamedTypeSymbol named && ForbiddenApiChecker.SharesNameWithForbiddenType(named))
        {
            return false;
        }

        // object.GetType() and the like: the call itself is allowed by the run check, but what it hands over is a forbidden type.
        return TypeOf(symbol) is not { } type || !ForbiddenApiChecker.IsForbidden(type);
    }

    private static ITypeSymbol? TypeOf(ISymbol symbol) => symbol switch
    {
        IMethodSymbol method => method.ReturnType,
        IPropertySymbol property => property.Type,
        IFieldSymbol field => field.Type,
        IEventSymbol @event => @event.Type,
        _ => null,
    };

    private static CompletionItem? ToItem(ISymbol symbol)
    {
        var kind = symbol switch
        {
            ILocalSymbol or IRangeVariableSymbol => CompletionKind.Local,
            IParameterSymbol => CompletionKind.Parameter,
            IFieldSymbol { ContainingType.TypeKind: TypeKind.Enum } => CompletionKind.EnumMember,
            IFieldSymbol => CompletionKind.Field,
            IPropertySymbol => CompletionKind.Property,
            IMethodSymbol { MethodKind: MethodKind.Ordinary or MethodKind.ReducedExtension or MethodKind.LocalFunction } => CompletionKind.Method,
            IEventSymbol => CompletionKind.Event,
            INamedTypeSymbol or ITypeParameterSymbol => CompletionKind.Type,
            INamespaceSymbol => CompletionKind.Namespace,
            _ => (CompletionKind?)null,
        };
        return kind is { } known ? new CompletionItem(symbol.Name, known, symbol.ToDisplayString(DetailFormat)) : null;
    }

    // Overloads are one item: the first one's detail and how many more there are.
    private static CompletionItem Collapse(IGrouping<string, CompletionItem> overloads)
    {
        var first = overloads.First();
        var more = overloads.Count() - 1;
        return more > 0 ? first with { Detail = $"{first.Detail} (+{more})" } : first;
    }
}
