using CodeQuest.Core.Running;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace CodeQuest.Engine;

// Polymorphic recursion (`F<T>` calling `F<P<T>>`, `H<T>.G` calling `H<P<T>>.G`, `F(x, n - 1)` with x of type P<T>)
// makes the type grow on every call: every call is a new method with a bigger frame, so no static size is ever
// big and the stack overflows (uncatchable) before the guard can say anything. So, from World 4 on, generic code
// may not use a generic type or method whose type argument is a constructed type that contains a type parameter
// (`F<P<T>>`, `F<(T, T)>`, `F<List<T>>`, `F<T[]>`); `F<T>`, `F<int>` and `List<T>` used directly stay allowed.
// It looks at the semantic symbols, so inferred type arguments are seen too. Every way a type can grow passes through
// such a use: a type argument that is only a type parameter or has none never grows.
internal static class GenericExpansionChecker
{
    public static CodeRejected? Check(SemanticModel model, SyntaxNode root, int playerLineOffset, int playerLineCount)
    {
        foreach (var node in root.DescendantNodes())
        {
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

        var symbol = model.GetSymbolInfo(node).Symbol;
        var info = model.GetTypeInfo(node);
        return ExpandingName(symbol) ?? ExpandingName(info.Type) ?? ExpandingName(info.ConvertedType);
    }

    // The name of the generic type or method whose type arguments (or whose containing types' type arguments) grow.
    private static string? ExpandingName(ISymbol? symbol)
    {
        switch (symbol)
        {
            case IMethodSymbol method:
                return method.TypeArguments.Any(IsConstructedFromTypeParameter)
                    ? method.Name
                    : ExpandingName(method.ContainingType);
            case INamedTypeSymbol type:
                return type.TypeArguments.Any(IsConstructedFromTypeParameter)
                    ? type.Name
                    : type.TypeArguments.Select(ExpandingName).FirstOrDefault(name => name is not null)
                        ?? ExpandingName(type.ContainingType);
            case IArrayTypeSymbol array:
                return ExpandingName(array.ElementType);
            case IFieldSymbol or IPropertySymbol or IEventSymbol:
                return ExpandingName(symbol.ContainingType);
            default:
                return null;
        }
    }

    // A type parameter itself is fine; a constructed type (generic, tuple, array, pointer) that holds one is not.
    private static bool IsConstructedFromTypeParameter(ITypeSymbol argument) =>
        argument is not ITypeParameterSymbol && ContainsTypeParameter(argument);

    private static bool ContainsTypeParameter(ITypeSymbol type) => type switch
    {
        ITypeParameterSymbol => true,
        IArrayTypeSymbol array => ContainsTypeParameter(array.ElementType),
        IPointerTypeSymbol pointer => ContainsTypeParameter(pointer.PointedAtType),
        // `new { a = x }` is an anonymous type that is generic over the types of its properties, with no type arguments
        // to see: `F(new { a = x }, n - 1)` grows the type on every call like `F(new P<T>(x), n - 1)`.
        INamedTypeSymbol { IsAnonymousType: true } anonymous => anonymous.GetMembers().OfType<IPropertySymbol>()
            .Any(property => ContainsTypeParameter(property.Type)),
        INamedTypeSymbol named => named.TypeArguments.Any(ContainsTypeParameter)
            || named.ContainingType is { } outer && ContainsTypeParameter(outer),
        _ => false,
    };
}
