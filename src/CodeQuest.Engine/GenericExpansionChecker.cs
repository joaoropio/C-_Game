using CodeQuest.Core.Running;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace CodeQuest.Engine;

// Polymorphic recursion (`F<T>` calling `F<P<T>>`, `H<T>.G` calling `H<P<T>>.G`, `F(x, n - 1)` with x of type P<T>)
// makes the type grow on every call: every call is a new method with a bigger frame, so no static size is ever
// big and the stack overflows (uncatchable) before the guard can say anything. So, from World 4 on, a generic type or
// method DECLARED BY THE PLAYER may not be used with a type argument that is a constructed type containing a type
// parameter (`F<P<T>>`, `F<(T, T)>`, `F<List<T>>`, `F<T[]>`); `F<T>`, `F<int>` and `List<T>` used directly stay
// allowed, and so do library generics around a type parameter (`Dictionary<string, List<T>>`, `IEquatable<Flask<T>>`):
// the library never calls a player generic with a new type argument, so only a cycle of the player's own generics can
// grow a type. It looks at the semantic symbols, so inferred type arguments are seen too, and it looks inside the type
// arguments of library generics (`List<P<List<T>>>`). The types that hide their parts are opened up: anonymous
// objects (their property types), anonymous delegates (`(ref T a) => a`, parameters and return type), tuples, arrays,
// and the containing types of nested types.
internal static class GenericExpansionChecker
{
    public static CodeRejected? Check(SemanticModel model, SyntaxNode root, int playerLineOffset, int playerLineCount)
    {
        foreach (var node in root.DescendantNodes())
        {
            CompileBudget.ThrowIfOver();
            var line = node.GetLocation().GetLineSpan().StartLinePosition.Line;
            if (line < playerLineOffset || line >= playerLineOffset + playerLineCount)
            {
                continue;
            }

            if (ExpandingUseAt(model, node) is { } name)
            {
                return new CodeRejected(PlayerMessages.GenericExpansion(name), line + 1 - playerLineOffset);
            }
        }

        return null;
    }

    private static string? ExpandingUseAt(SemanticModel model, SyntaxNode node)
    {
        if (node is not (TypeSyntax or ExpressionSyntax or QueryClauseSyntax or SelectOrGroupClauseSyntax or QueryContinuationSyntax
            or ConstructorInitializerSyntax or SimpleBaseTypeSyntax))
        {
            return null;
        }

        var symbol = model.GetSymbolInfo(node, CompileBudget.Token).Symbol;
        var info = model.GetTypeInfo(node, CompileBudget.Token);
        var tree = model.SyntaxTree;
        return ExpandingName(symbol, tree) ?? ExpandingName(info.Type, tree) ?? ExpandingName(info.ConvertedType, tree);
    }

    // The name of the player's generic type or method whose type arguments (or whose containing types' type arguments) grow.
    private static string? ExpandingName(ISymbol? symbol, SyntaxTree player)
    {
        switch (symbol)
        {
            case IMethodSymbol method:
                return IsPlayers(method, player) && method.TypeArguments.Any(IsConstructedFromTypeParameter)
                    ? method.Name
                    : First(method.TypeArguments.Append<ISymbol?>(method.ContainingType), player);
            case INamedTypeSymbol type:
                return IsPlayers(type, player) && type.TypeArguments.Any(IsConstructedFromTypeParameter)
                    ? type.Name
                    : First(type.TypeArguments.Append<ISymbol?>(type.ContainingType), player);
            case IArrayTypeSymbol array:
                return ExpandingName(array.ElementType, player);
            case IFieldSymbol or IPropertySymbol or IEventSymbol:
                return ExpandingName(symbol.ContainingType, player);
            default:
                return null;
        }
    }

    private static string? First(IEnumerable<ISymbol?> symbols, SyntaxTree player) =>
        symbols.Select(symbol => ExpandingName(symbol, player)).FirstOrDefault(name => name is not null);

    private static bool IsPlayers(ISymbol symbol, SyntaxTree player) =>
        symbol.OriginalDefinition.Locations.Any(location => location.SourceTree == player);

    // A type parameter itself is fine; a constructed type (generic, tuple, array, pointer) that holds one is not.
    private static bool IsConstructedFromTypeParameter(ITypeSymbol argument) =>
        argument is not ITypeParameterSymbol && ContainsTypeParameter(argument);

    private static bool ContainsTypeParameter(ITypeSymbol type) => type switch
    {
        ITypeParameterSymbol => true,
        IArrayTypeSymbol array => ContainsTypeParameter(array.ElementType),
        IPointerTypeSymbol pointer => ContainsTypeParameter(pointer.PointedAtType),
        // `new { a = x }` and `(ref T a) => a` have anonymous types with no type arguments to see (they are generic over
        // the types of their properties, or of the parameters and return type): `F(new { a = x }, n - 1)` grows the type
        // on every call like `F(new P<T>(x), n - 1)`.
        INamedTypeSymbol { IsAnonymousType: true } anonymous => anonymous.GetMembers().OfType<IPropertySymbol>()
                .Any(property => ContainsTypeParameter(property.Type))
            || anonymous.DelegateInvokeMethod is { } invoke
                && (ContainsTypeParameter(invoke.ReturnType) || invoke.Parameters.Any(parameter => ContainsTypeParameter(parameter.Type))),
        INamedTypeSymbol named => named.TypeArguments.Any(ContainsTypeParameter)
            || named.ContainingType is { } outer && ContainsTypeParameter(outer),
        _ => false,
    };
}
