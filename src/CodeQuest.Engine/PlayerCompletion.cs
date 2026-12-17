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
        "as", "base", "bool", "break", "byte", "case", "catch", "char", "checked", "const", "continue",
        "decimal", "default", "do", "double", "else", "false", "finally", "float", "for", "foreach", "if", "in",
        "int", "internal", "is", "long", "new", "null", "object", "out", "params", "private",
        "protected", "public", "readonly", "ref", "return", "sbyte", "short", "static", "string",
        "switch", "this", "throw", "true", "try", "uint", "ulong", "ushort", "using", "var", "void", "while",
        "yield",
    ];

    // Declaring types is taught from World 3 on (World 2 writes methods inside a given class).
    private static readonly string[] TypeKeywords = ["abstract", "class", "enum", "interface", "override", "sealed", "struct", "virtual"];

    // From World 4 on only.
    private static readonly string[] IntermediateKeywords = ["delegate", "event", "record"];

    private const int FirstTypeWorld = 3;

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
            .Select(ToCandidate)
            .Where(candidate => candidate is not null)
            .Select(candidate => candidate!);
        if (!afterDot)
        {
            candidates = candidates.Concat(KeywordsOf(request.World).Select(word => new Candidate(new CompletionItem(word, CompletionKind.Keyword, ""), Library: false)));
        }

        // What the player typed of the name so far narrows the list before the cap, so the cap never hides a name that
        // matches it. Over the cap, the library's types and namespaces are the bulk, and go first: the player's and the
        // level's names, locals, parameters, members and keywords are never the ones cut.
        var prefix = PrefixAt(root, position);
        return candidates
            .Where(candidate => candidate.Item.Label.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            .GroupBy(candidate => candidate.Item.Label, StringComparer.Ordinal)
            .Select(Collapse)
            .OrderBy(candidate => candidate.Library)
            .ThenBy(candidate => candidate.Item.Label, StringComparer.OrdinalIgnoreCase)
            .ThenBy(candidate => candidate.Item.Label, StringComparer.Ordinal)
            .Take(MaxItems)
            .Select(candidate => candidate.Item)
            .OrderBy(item => item.Label, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.Label, StringComparer.Ordinal)
            .ToList();
    }

    private sealed record Candidate(CompletionItem Item, bool Library);

    // The part of the name the cursor is in or right after, up to the cursor; empty when the cursor is not on a name.
    private static string PrefixAt(SyntaxNode root, int position)
    {
        if (position == 0)
        {
            return "";
        }

        var token = root.FindToken(position - 1);
        return token.Text.Length > 0 && (char.IsLetter(token.Text[0]) || token.Text[0] == '_') && token.SpanStart < position && position <= token.Span.End
            ? token.Text[..(position - token.SpanStart)]
            : "";
    }

    private static IEnumerable<string> KeywordsOf(int world) =>
        (world >= FirstTypeWorld ? Keywords.Concat(TypeKeywords) : Keywords)
            .Concat(PlayerWorld.IsIntermediate(world) ? IntermediateKeywords : []);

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
            case ITypeSymbol type when type.Name == RoslynCodeRunner.ValidationTypeName:
                return [];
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
            || InsideValidation(symbol)
            || symbol.Name.Contains('<')
            || symbol.Name.Contains('.')
            || !model.IsAccessible(position, symbol)
            || ForbiddenApiChecker.IsForbidden(symbol))
        {
            return false;
        }

        // object.GetType() and the like: the call itself is allowed by the run check, but what it hands over is a forbidden type.
        return TypeOf(symbol) is not { } type || !ForbiddenApiChecker.IsForbidden(type);
    }

    // The members of the hidden validation, at any nesting level, are as hidden as the type.
    private static bool InsideValidation(ISymbol symbol)
    {
        for (var type = symbol.ContainingType; type is not null; type = type.ContainingType)
        {
            if (type.Name == RoslynCodeRunner.ValidationTypeName)
            {
                return true;
            }
        }

        return false;
    }

    private static ITypeSymbol? TypeOf(ISymbol symbol) => symbol switch
    {
        IMethodSymbol method => method.ReturnType,
        IPropertySymbol property => property.Type,
        IFieldSymbol field => field.Type,
        IEventSymbol @event => @event.Type,
        _ => null,
    };

    private static Candidate? ToCandidate(ISymbol symbol)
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
        if (kind is not { } known)
        {
            return null;
        }

        var library = known is CompletionKind.Type or CompletionKind.Namespace && !symbol.Locations.Any(location => location.IsInSource);
        return new Candidate(new CompletionItem(symbol.Name, known, symbol.ToDisplayString(DetailFormat)), library);
    }

    // Overloads are one item: the first one's detail and how many more there are.
    private static Candidate Collapse(IGrouping<string, Candidate> overloads)
    {
        var first = overloads.First();
        var more = overloads.Count() - 1;
        return more > 0 ? first with { Item = first.Item with { Detail = $"{first.Item.Detail} (+{more})" } } : first;
    }
}
