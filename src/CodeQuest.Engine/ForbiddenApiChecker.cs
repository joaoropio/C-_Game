using CodeQuest.Core.Running;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace CodeQuest.Engine;

internal static class ForbiddenApiChecker
{
    private static readonly string[] AllowedNamespaces =
    [
        "System",
        "System.Collections.Generic",
        "System.Linq",
        "System.Text",
    ];

    private static readonly string[] ForbiddenTypes =
    [
        "System.Environment",
        "System.AppContext",
        "System.AppDomain",
        "System.GC",
        "System.Activator",
        "System.Type",
        "System.Delegate",
        "System.TimeProvider",
        "System.Progress<T>",
        "System.Lazy<T>",
        "System.Linq.ParallelEnumerable",
        "System.UriParser",
        "System.GenericUriParser",
        "System.FileStyleUriParser",
        "System.FtpStyleUriParser",
        "System.GopherStyleUriParser",
        "System.HttpStyleUriParser",
        "System.LdapStyleUriParser",
        "System.NetPipeStyleUriParser",
        "System.NetTcpStyleUriParser",
        "System.NewsStyleUriParser",
    ];

    // Forbidden whatever the number of type arguments: Lazy<T> and Lazy<T, TMetadata> are the same hole.
    private static readonly HashSet<string> ForbiddenTypeNames = ForbiddenTypes.Select(name => name.Split('<')[0]).ToHashSet();

    // The runner process is reused for the next player, so nothing that registers or keeps process-wide state is allowed:
    // the console streams, handlers and encodings, encoding providers, URI parsers (UriParser.Register is permanent) and
    // the string intern pool.
    private static readonly Dictionary<string, string[]> ForbiddenMembers = new()
    {
        ["System.Console"] =
        [
            "ReadLine",
            "ReadKey",
            "Read",
            "In",
            "OpenStandardInput",
            "SetIn",
            "SetOut",
            "SetError",
            "OpenStandardOutput",
            "OpenStandardError",
            "CancelKeyPress",
            "OutputEncoding",
            "InputEncoding",
        ],
        ["System.Text.Encoding"] = ["RegisterProvider"],
        ["string"] = ["Intern", "IsInterned"],
    };

    public static CodeRejected? Check(SemanticModel model, SyntaxNode root, int playerLineOffset, int playerLineCount)
    {
        var firstPlayerLine = playerLineOffset;
        var lastPlayerLine = playerLineOffset + playerLineCount - 1;

        // stackalloc can exhaust the stack in a single frame, which no recursion guard can catch.
        foreach (var allocation in root.DescendantNodes().Where(node =>
            node is StackAllocArrayCreationExpressionSyntax or ImplicitStackAllocArrayCreationExpressionSyntax))
        {
            var line = allocation.GetLocation().GetLineSpan().StartLinePosition.Line;
            if (line >= firstPlayerLine && line <= lastPlayerLine)
            {
                var playerLine = line + 1 - playerLineOffset;
                return new CodeRejected(PlayerMessages.StackallocNotAllowed(playerLine), playerLine);
            }
        }

        foreach (var name in root.DescendantNodes().OfType<SimpleNameSyntax>())
        {
            var line = name.GetLocation().GetLineSpan().StartLinePosition.Line;
            if (line < firstPlayerLine || line > lastPlayerLine)
            {
                continue;
            }

            var symbol = model.GetSymbolInfo(name).Symbol;
            if (symbol is not null && IsForbidden(symbol))
            {
                var playerLine = line + 1 - playerLineOffset;
                return new CodeRejected(PlayerMessages.ForbiddenSpell(symbol.ToDisplayString(), playerLine), playerLine);
            }
        }

        return null;
    }

    // The one rule behind both the run check and the editor's suggestions: a symbol the player may not use.
    internal static bool IsForbidden(ISymbol symbol) => !IsAllowed(symbol);

    private static bool IsAllowed(ISymbol symbol)
    {
        if (symbol is ITypeSymbol { TypeKind: TypeKind.Dynamic })
        {
            return false;
        }

        if (symbol.Locations.Any(location => location.IsInSource))
        {
            return true;
        }

        if (symbol is INamespaceSymbol ns)
        {
            return IsAllowedNamespace(ns, allowPrefixes: true);
        }

        return IsAllowedNamespace(symbol.ContainingNamespace, allowPrefixes: false) && !IsForbiddenMember(symbol);
    }

    private static bool IsAllowedNamespace(INamespaceSymbol? ns, bool allowPrefixes)
    {
        if (ns is null || ns.IsGlobalNamespace)
        {
            return true;
        }

        var name = ns.ToDisplayString();
        return AllowedNamespaces.Any(allowed => allowed == name
            || (allowPrefixes && allowed.StartsWith(name + ".", StringComparison.Ordinal)));
    }

    private static string NameWithoutArity(ITypeSymbol type) =>
        type.ContainingNamespace is { IsGlobalNamespace: false } ns ? $"{ns.ToDisplayString()}.{type.Name}" : type.Name;

    private static bool IsForbiddenMember(ISymbol symbol)
    {
        var type = symbol as ITypeSymbol ?? symbol.ContainingType;
        while (type is not null)
        {
            var typeName = type.OriginalDefinition.ToDisplayString();
            if (type.ContainingType is null && ForbiddenTypeNames.Contains(NameWithoutArity(type)))
            {
                return true;
            }

            if (symbol is not ITypeSymbol && ForbiddenMembers.TryGetValue(typeName, out var members) && members.Contains(symbol.Name))
            {
                return true;
            }

            type = type.ContainingType;
        }

        return false;
    }
}
