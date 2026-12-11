using CodeQuest.Core;
using CodeQuest.Core.Running;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace CodeQuest.Engine;

// At class scope the player may only write methods: no nested types and no other kind of member. At file scope
// (World 3) the player writes types: whatever has no guarded body or could kill the process is rejected.
// An async void method throws on the thread pool and would kill the process, and extern methods have no
// guarded body, so neither modifier is allowed anywhere in the player code.
// Before World 4 generics are not taught, and a recursive generic method can grow a struct on every call (a frame
// size no static check sees), so no type parameter list is allowed on any player type, method or local function.
// From World 4 they are allowed, guarded by GenericExpansionChecker and the weight of a type parameter in StructSizeChecker.
internal static class PlayerMemberChecker
{
    private const string InvalidTokenInMemberErrorId = "CS1519";

    public static CodeRejected? Check(SemanticModel model, SyntaxNode root, int playerLineOffset, int playerLineCount, PlayerScopeKind scope, int world)
    {
        if (scope != PlayerScopeKind.File
            && FirstStatementOutsideAMethod(root, playerLineOffset, playerLineCount) is { } statementLine)
        {
            return new CodeRejected(PlayerMessages.StatementsBelongInMethods, statementLine);
        }

        var byNode = FirstRejectedNode(model, root, playerLineOffset, playerLineCount, scope, world);
        var byName = FirstReservedIdentifier(root, playerLineOffset, playerLineCount, scope);
        return byName is not null && (byNode is null || byName.Line < byNode.Line) ? byName : byNode;
    }

    private static CodeRejected? FirstRejectedNode(SemanticModel model, SyntaxNode root, int playerLineOffset, int playerLineCount, PlayerScopeKind scope, int world)
    {
        foreach (var node in root.DescendantNodes())
        {
            CompileBudget.ThrowIfOver();
            var line = node.GetLocation().GetLineSpan().StartLinePosition.Line;
            if (line < playerLineOffset || line >= playerLineOffset + playerLineCount)
            {
                continue;
            }

            var playerLine = line + 1 - playerLineOffset;
            if ((scope == PlayerScopeKind.File ? FileReasonToReject(model, node, playerLine, world) : ReasonToReject(node, playerLine)) is { } reason)
            {
                return new CodeRejected(reason, playerLine);
            }
        }

        return null;
    }

    // At file scope everything starting with a double underscore belongs to the engine (__LoopGuard, __LimitExceededException,
    // the guard fields): the player may neither declare nor mention it, or could call the guard or throw its exception.
    // In every scope the name Validation is the engine's too: calling Validation.Run() from inside a method that
    // Validation calls recurses through the engine's own frames.
    private static CodeRejected? FirstReservedIdentifier(SyntaxNode root, int playerLineOffset, int playerLineCount, PlayerScopeKind scope)
    {
        foreach (var token in root.DescendantTokens().Where(token => token.IsKind(SyntaxKind.IdentifierToken)))
        {
            var line = token.GetLocation().GetLineSpan().StartLinePosition.Line;
            if (line >= playerLineOffset && line < playerLineOffset + playerLineCount
                && IsReservedIdentifier(token.ValueText, scope))
            {
                return new CodeRejected(PlayerMessages.ReservedName(token.ValueText), line + 1 - playerLineOffset);
            }
        }

        return null;
    }

    // A statement at class scope (`x++;`, `return 1;`, `if (...)`) is a syntax error inside a type, not inside a block.
    private static int? FirstStatementOutsideAMethod(SyntaxNode root, int playerLineOffset, int playerLineCount) => root
        .SyntaxTree.GetDiagnostics()
        .Where(diagnostic => diagnostic.Id == InvalidTokenInMemberErrorId)
        .Where(diagnostic => IsAtClassScope(root, diagnostic))
        .Select(diagnostic => diagnostic.Location.GetLineSpan().StartLinePosition.Line + 1 - playerLineOffset)
        .Where(playerLine => playerLine >= 1 && playerLine <= playerLineCount)
        .Select(playerLine => (int?)playerLine)
        .Min();

    private static bool IsAtClassScope(SyntaxNode root, Diagnostic diagnostic) => root
        .FindNode(diagnostic.Location.SourceSpan)
        .AncestorsAndSelf()
        .FirstOrDefault(node => node is BlockSyntax or BaseTypeDeclarationSyntax) is BaseTypeDeclarationSyntax;

    private static LocalizedText? ReasonToReject(SyntaxNode node, int playerLine) => node switch
    {
        BaseNamespaceDeclarationSyntax => PlayerMessages.NamespaceNotAllowed,
        TypeParameterListSyntax => PlayerMessages.GenericsNotYet,
        ConstructorDeclarationSyntax { Body: null, ExpressionBody: null } => PlayerMessages.StatementsBelongInMethods,
        ConstructorDeclarationSyntax constructor when IsNotNamedAfterItsClass(constructor)
            => PlayerMessages.MissingReturnType(constructor.Identifier.Text),
        BaseTypeDeclarationSyntax or DelegateDeclarationSyntax => PlayerMessages.TypesNotAllowed,
        BaseFieldDeclarationSyntax or BasePropertyDeclarationSyntax or ConstructorDeclarationSyntax
            or DestructorDeclarationSyntax => PlayerMessages.OnlyMethodsAllowed,
        _ when IsAsync(node) => PlayerMessages.AsyncNotAllowed(playerLine),
        _ when IsExtern(node) => PlayerMessages.ExternNotAllowed(playerLine),
        _ => null,
    };

    // Destructors run on the finalizer thread (an exception there ends the process), operators and conversions
    // are not taught yet, a `this(...)` initializer cannot enter the guard through ref arguments, and the type names
    // Validation (any depth) and System (it would hide the library for the injected code) belong to the engine.
    // Generics, records, delegates and events are rejected before World 4; from World 4 on they are allowed, with
    // the extra rules for records.
    private static LocalizedText? FileReasonToReject(SemanticModel model, SyntaxNode node, int playerLine, int world)
    {
        var intermediate = PlayerWorld.IsIntermediate(world);
        return node switch
        {
            BaseNamespaceDeclarationSyntax => PlayerMessages.NamespaceNotAllowed,
            TypeParameterListSyntax when !intermediate => PlayerMessages.GenericsNotYet,
            GlobalStatementSyntax => PlayerMessages.OnlyTypesAtFileLevel,
            RecordDeclarationSyntax when !intermediate => PlayerMessages.NotYetInThisWorld("records", "records"),
            DelegateDeclarationSyntax when !intermediate => PlayerMessages.NotYetInThisWorld("delegates", "delegates"),
            DestructorDeclarationSyntax => PlayerMessages.NotYetInThisWorld("destrutores", "destructors"),
            OperatorDeclarationSyntax => PlayerMessages.NotYetInThisWorld("operadores", "operators"),
            ConversionOperatorDeclarationSyntax => PlayerMessages.NotYetInThisWorld("conversões", "conversions"),
            EventDeclarationSyntax or EventFieldDeclarationSyntax when !intermediate => PlayerMessages.NotYetInThisWorld("eventos", "events"),
            ConstructorDeclarationSyntax constructor when IsNotNamedAfterItsClass(constructor)
                => PlayerMessages.MissingReturnType(constructor.Identifier.Text),
            ConstructorInitializerSyntax { RawKind: (int)SyntaxKind.ThisConstructorInitializer } initializer
                when initializer.ArgumentList.Arguments.Any(argument => !argument.RefKindKeyword.IsKind(SyntaxKind.None))
                => PlayerMessages.NotYetInThisWorld("ref, out ou in", "ref, out or in"),
            BaseTypeDeclarationSyntax type when IsReserved(type.Identifier.Text) => PlayerMessages.ReservedName(type.Identifier.Text),
            MethodDeclarationSyntax method when HidesAnObjectMember(model, method) => PlayerMessages.HiddenObjectMember(method.Identifier.ValueText),
            _ when IsAsync(node) => PlayerMessages.AsyncNotAllowed(playerLine),
            _ when IsExtern(node) => PlayerMessages.ExternNotAllowed(playerLine),
            _ when intermediate => RecordReasonToReject(node),
            _ => null,
        };
    }

    // These are TEACHING rules (a record is immutable and does not hold itself), not the safety net: a record can still
    // reach itself without a `this` token (`O = Me()` with `object Me() => this`, a boxed struct mutated through an
    // interface). Safety comes from LoopGuardRewriter, which guards the members the compiler generates for records
    // (EqualityContract, ToString, and the equality members of record structs) so that any cycle trips the guard.
    private static LocalizedText? RecordReasonToReject(SyntaxNode node) => node switch
    {
        AccessorDeclarationSyntax { RawKind: (int)SyntaxKind.SetAccessorDeclaration, Parent.Parent.Parent: RecordDeclarationSyntax }
            => PlayerMessages.RecordMustBeImmutable("um acessor set", "a set accessor"),
        FieldDeclarationSyntax { Parent: RecordDeclarationSyntax } field
            when !field.Modifiers.Any(SyntaxKind.ReadOnlyKeyword) && !field.Modifiers.Any(SyntaxKind.ConstKeyword)
            => PlayerMessages.RecordMustBeImmutable("um campo que não é readonly", "a field that is not readonly"),
        EventFieldDeclarationSyntax { Parent: RecordDeclarationSyntax }
            => PlayerMessages.RecordMustBeImmutable("um evento do tipo campo", "an event field"),
        ThisExpressionSyntax @this when IsThisValueWhileARecordIsBuilt(@this)
            => PlayerMessages.RecordMustBeImmutable("this como valor", "this as a value"),
        _ => null,
    };

    private static bool IsThisValueWhileARecordIsBuilt(ThisExpressionSyntax node)
    {
        if (node.Parent is MemberAccessExpressionSyntax access && access.Expression == node
            || node.Parent is ElementAccessExpressionSyntax element && element.Expression == node)
        {
            return false;
        }

        var member = node.Ancestors().OfType<MemberDeclarationSyntax>().FirstOrDefault();
        return member?.Parent is RecordDeclarationSyntax && member switch
        {
            ConstructorDeclarationSyntax or BaseFieldDeclarationSyntax => true,
            PropertyDeclarationSyntax { Initializer: { } initializer } => initializer.Span.Contains(node.Span),
            _ => false,
        };
    }

    // `public new int GetHashCode()` (or without `new`) hides object.GetHashCode instead of overriding it, so the guarded
    // override the engine injects is skipped while a boxed value still dispatches to the unguarded ValueType implementation.
    private static bool HidesAnObjectMember(SemanticModel model, MethodDeclarationSyntax method) =>
        method is { ExplicitInterfaceSpecifier: null, Parent: ClassDeclarationSyntax or StructDeclarationSyntax or RecordDeclarationSyntax }
        && !method.Modifiers.Any(SyntaxKind.OverrideKeyword)
        && (method.Identifier.ValueText, method.ParameterList.Parameters.Count) is ("GetHashCode", 0) or ("ToString", 0)
            or ("Equals", 1) && (method.Identifier.ValueText != "Equals" || IsObjectType(model, method.ParameterList.Parameters[0].Type));

    // Resolved by meaning, not spelling: `object`, `System.Object`, `object?` and a `using O = System.Object;` alias are all the same type.
    private static bool IsObjectType(SemanticModel model, TypeSyntax? type) =>
        type is not null && model.GetTypeInfo(type, CompileBudget.Token).Type?.SpecialType == SpecialType.System_Object;

    private static bool IsReservedIdentifier(string name, PlayerScopeKind scope) =>
        name == RoslynCodeRunner.ValidationTypeName || scope == PlayerScopeKind.File && name.StartsWith("__", StringComparison.Ordinal);

    private static bool IsReserved(string typeName) =>
        typeName is RoslynCodeRunner.ValidationTypeName or "System";

    // `static Heal(int a) { ... }` has no return type, so Roslyn reads it as a constructor named Heal (CS1520).
    private static bool IsNotNamedAfterItsClass(ConstructorDeclarationSyntax constructor) =>
        constructor.Parent is BaseTypeDeclarationSyntax type && type.Identifier.Text != constructor.Identifier.Text;

    private static bool IsAsync(SyntaxNode node) => node switch
    {
        MethodDeclarationSyntax method => method.Modifiers.Any(SyntaxKind.AsyncKeyword),
        LocalFunctionStatementSyntax function => function.Modifiers.Any(SyntaxKind.AsyncKeyword),
        AnonymousFunctionExpressionSyntax function => function.AsyncKeyword.IsKind(SyntaxKind.AsyncKeyword),
        _ => false,
    };

    private static bool IsExtern(SyntaxNode node) => node switch
    {
        BaseMethodDeclarationSyntax member => member.Modifiers.Any(SyntaxKind.ExternKeyword),
        BasePropertyDeclarationSyntax member => member.Modifiers.Any(SyntaxKind.ExternKeyword),
        LocalFunctionStatementSyntax function => function.Modifiers.Any(SyntaxKind.ExternKeyword),
        _ => false,
    };
}
