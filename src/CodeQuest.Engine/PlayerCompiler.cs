using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using CodeQuest.Core;
using CodeQuest.Core.Levels;
using CodeQuest.Core.Running;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Emit;
using Microsoft.CodeAnalysis.Text;

namespace CodeQuest.Engine;

internal sealed record CompileOutcome(
    byte[]? Assembly,
    byte[]? Pdb,
    IReadOnlyList<CompilationError> Errors,
    int PlayerLineOffset,
    int PlayerLineCount,
    CodeRejected? Rejected,
    PlayerScopeKind Scope);

internal sealed partial class PlayerCompiler
{
    public const string ImplicitUsingsSource = """
        global using System;
        global using System.Collections.Generic;
        global using System.Linq;
        global using System.Text;
        """;

    private const string MissingNameErrorId = "CS0103";
    private const string MissingReturnErrorId = "CS0161";
    private const string UnassignedVariableErrorId = "CS0165";
    private const string CannotConvertErrorId = "CS0029";
    private const string CannotConvertArgumentErrorId = "CS1503";
    private const string CannotConvertImplicitlyErrorId = "CS0266";

    private const string MissingMemberErrorId = "CS0117";
    private const string MissingMemberOnTypeErrorId = "CS1061";
    private const string WrongArgumentCountErrorId = "CS1501";
    private const string MissingArgumentErrorId = "CS7036";
    private const string DuplicateMethodErrorId = "CS0111";
    private const string InstanceMemberInStaticClassErrorId = "CS0708";
    private const string ObjectReferenceRequiredErrorId = "CS0120";
    private const string OperatorTypesErrorId = "CS0019";
    private const string DuplicateDefinitionErrorId = "CS0102";
    private const string MethodGroupToNonDelegateErrorId = "CS0428";

    // Original compiler messages are always shown in the compiler's built-in English: the invariant culture has no
    // satellite resources, so neither an English player sees Portuguese nor a Portuguese one sees pt-BR.
    private static readonly CultureInfo MessageCulture = CultureInfo.InvariantCulture;

    private static readonly Lazy<IReadOnlyList<MetadataReference>> References = new(LoadReferences);

    // The player's text as the compiler first reads it: the template with the player's code at the marker, plus the level's
    // validation, the loop guard and the implicit usings. Completion binds the very same sources.
    internal sealed record WrittenSource(
        SyntaxTree Written,
        SyntaxTree ValidationTree,
        SyntaxTree[] OtherTrees,
        CSharpCompilation Compilation,
        int MarkerIndex,
        int PlayerLineCount,
        PlayerScopeKind Scope);

    internal static WrittenSource BuildWritten(string template, string playerCode, string validationSource, int world)
    {
        var templateLines = template.ReplaceLineEndings("\n").Split('\n');
        var markerIndex = Array.FindIndex(templateLines, PlayerCodeMarker.IsMarkerLine);
        var scope = PlayerScope.Of(template);
        var playerLineCount = playerCode.ReplaceLineEndings("\n").Split('\n').Length;
        var source = string.Join(
            "\n",
            templateLines[..markerIndex].Append(playerCode).Concat(templateLines[(markerIndex + 1)..]));

        var validationTree = CSharpSyntaxTree.ParseText(validationSource, path: "validation.cs", encoding: Encoding.UTF8);
        var guardTree = CSharpSyntaxTree.ParseText(LoopGuardRewriter.GuardSource, path: "loopguard.cs", encoding: Encoding.UTF8);
        var usingsTree = CSharpSyntaxTree.ParseText(ImplicitUsingsSource, path: "usings.cs", encoding: Encoding.UTF8);
        SyntaxTree[] otherTrees = [validationTree, guardTree, usingsTree];

        // The player's own code is checked and diagnosed exactly as written, so that error
        // lines and columns are never shifted by the guards that are injected afterwards.
        var written = CSharpSyntaxTree.ParseText(source, path: "player.cs", encoding: Encoding.UTF8);
        var compilation = CreateCompilation(otherTrees.Prepend(written), world);
        return new WrittenSource(written, validationTree, otherTrees, compilation, markerIndex, playerLineCount, scope);
    }

    public CompileOutcome Compile(RunRequest request)
    {
        var (written, validationTree, otherTrees, writtenCompilation, markerIndex, playerLineCount, scope) =
            BuildWritten(request.Template, request.PlayerCode, request.ValidationSource, request.World);
        var writtenModel = writtenCompilation.GetSemanticModel(written);

        var rejected = PlayerMemberChecker.Check(writtenModel, written.GetRoot(), markerIndex, playerLineCount, scope, request.World)
            ?? GivenTypeChecker.Check(validationTree.GetRoot(), written.GetRoot(), markerIndex, playerLineCount)
            ?? ForbiddenApiChecker.Check(writtenModel, written.GetRoot(), markerIndex, playerLineCount)
            ?? (PlayerWorld.IsIntermediate(request.World)
                ? GenericExpansionChecker.Check(writtenModel, written.GetRoot(), markerIndex, playerLineCount)
                : null)
            ?? StructSizeChecker.Check(writtenModel, written.GetRoot(), markerIndex, playerLineCount);
        if (rejected is not null)
        {
            return new CompileOutcome(null, null, [], markerIndex, playerLineCount, rejected, scope);
        }

        var playerMembers = PlayerMemberNames(written, markerIndex, playerLineCount);
        var writtenDiagnostics = writtenCompilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToList();
        var writtenErrors = DropFollowUpsOfEventCalledOutside(DropFollowUpsOfMissingPublic(writtenDiagnostics))
            .Select(d => ToCompilationError(d, written, markerIndex, playerLineCount, playerMembers, writtenModel, request.World))
            .ToList();
        writtenErrors = CollapseRepeatedErrorsWithoutLine(DropErrorsWithoutLineWhenThePlayerHasOne(writtenErrors));
        if (writtenErrors.Count > 0)
        {
            return new CompileOutcome(null, null, writtenErrors, markerIndex, playerLineCount, null, scope);
        }

        var playerTree = GuardPlayerCode(written, writtenModel, markerIndex, playerLineCount);
        var compilation = CreateCompilation(otherTrees.Prepend(playerTree), request.World);

        using var assembly = new MemoryStream();
        using var pdb = new MemoryStream();
        var emitResult = compilation.Emit(
            assembly,
            pdb,
            options: new EmitOptions(debugInformationFormat: DebugInformationFormat.PortablePdb));

        var errors = emitResult.Diagnostics
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .Select(d => ToCompilationError(d, playerTree, markerIndex, playerLineCount, playerMembers, null, request.World))
            .ToList();
        errors = CollapseRepeatedErrorsWithoutLine(errors);

        return emitResult.Success
            ? new CompileOutcome(assembly.ToArray(), pdb.ToArray(), errors, markerIndex, playerLineCount, null, scope)
            : new CompileOutcome(null, null, errors, markerIndex, playerLineCount, null, scope);
    }

    // One mistake can surface in the player's code (with a line) and again in the hidden validation (without a
    // line, naming internals). When the player has a line to look at, the line-less errors only add noise.
    private static List<CompilationError> DropErrorsWithoutLineWhenThePlayerHasOne(List<CompilationError> errors) =>
        errors.Any(error => error.Line is not null) ? errors.Where(error => error.Line is not null).ToList() : errors;

    // The same mistake in the hidden validation is reported at every use (11 checks, 11 identical errors); once is enough.
    private static List<CompilationError> CollapseRepeatedErrorsWithoutLine(List<CompilationError> errors)
    {
        var seen = new HashSet<CompilationError>();
        return errors.Where(error => error.Line is not null || seen.Add(error)).ToList();
    }

    // concurrentBuild is off so the whole compile stays on the calling thread, whose large stack the deep-nesting guard
    // relies on (the default compiles method bodies on pool threads with a small one).
    // From World 4 the nullable context is on, so `string?` means something and does not raise CS8632. Nullable warnings
    // are never shown to the player (only errors are), like every other warning.
    private static CSharpCompilation CreateCompilation(IEnumerable<SyntaxTree> trees, int world) => CSharpCompilation.Create(
        "PlayerAssembly_" + Guid.NewGuid().ToString("N"),
        trees,
        References.Value,
        new CSharpCompilationOptions(
            OutputKind.DynamicallyLinkedLibrary,
            nullableContextOptions: PlayerWorld.IsIntermediate(world) ? NullableContextOptions.Enable : NullableContextOptions.Disable,
            concurrentBuild: false));

    private static SyntaxTree GuardPlayerCode(
        SyntaxTree written,
        SemanticModel writtenModel,
        int firstPlayerLine,
        int playerLineCount)
    {
        var lines = written.GetText().Lines;
        var playerSpan = TextSpan.FromBounds(
            lines[firstPlayerLine].Start,
            lines[firstPlayerLine + playerLineCount - 1].End);
        var guarded = new LoopGuardRewriter(playerSpan, writtenModel).Visit(written.GetRoot());
        return CSharpSyntaxTree.ParseText(guarded.ToFullString(), path: "player.cs", encoding: Encoding.UTF8);
    }

    private static CompilationError ToCompilationError(
        Diagnostic diagnostic,
        SyntaxTree playerTree,
        int lineOffset,
        int playerLineCount,
        IReadOnlySet<string> playerMembers,
        SemanticModel? model,
        int world)
    {
        var message = diagnostic.GetMessage(MessageCulture);
        var position = diagnostic.Location.GetLineSpan().StartLinePosition;
        var playerLine = position.Line + 1 - lineOffset;
        var insidePlayerCode = diagnostic.Location.SourceTree == playerTree
            && playerLine >= 1
            && playerLine <= playerLineCount;
        var explanation = Explain(diagnostic, insidePlayerCode, playerMembers, DeclaredInPlayerType(diagnostic, lineOffset, playerLineCount), model, PlayerWorld.IsIntermediate(world));
        if (insidePlayerCode)
        {
            return new CompilationError(playerLine, position.Character + 1, message, explanation);
        }

        return new CompilationError(null, null, message, explanation ?? PlayerMessages.UnreadableSpell);
    }

    // What the player declared: "Type.Member" for methods, fields and properties (a bare name could also be a library
    // member, like string.Join or string.Length), the enum names and members, and keys for types and delegates.
    private static HashSet<string> PlayerMemberNames(SyntaxTree tree, int lineOffset, int playerLineCount)
    {
        bool IsPlayers(SyntaxToken identifier) => identifier.GetLocation().GetLineSpan().StartLinePosition.Line is var line
            && line >= lineOffset
            && line < lineOffset + playerLineCount;

        var nodes = tree.GetRoot().DescendantNodes().ToList();
        var methods = nodes.OfType<MethodDeclarationSyntax>()
            .Where(method => IsPlayers(method.Identifier))
            .Select(method => QualifiedName(method, method.Identifier.Text));
        var properties = nodes.OfType<PropertyDeclarationSyntax>()
            .Where(property => IsPlayers(property.Identifier))
            .Select(property => QualifiedName(property, property.Identifier.Text));
        var fields = nodes.OfType<VariableDeclaratorSyntax>()
            .Where(variable => variable.Parent?.Parent is FieldDeclarationSyntax && IsPlayers(variable.Identifier))
            .Select(variable => QualifiedName(variable, variable.Identifier.Text));
        var enums = nodes.OfType<EnumDeclarationSyntax>().Where(declaration => IsPlayers(declaration.Identifier)).ToList();
        var enumNames = enums.Select(declaration => EnumKey(declaration.Identifier.Text));
        var enumMembers = enums.SelectMany(declaration => declaration.Members.Select(member => $"{declaration.Identifier.Text}.{member.Identifier.Text}"));
        return methods.Concat(properties).Concat(fields).Concat(enumNames).Concat(enumMembers).Concat(DeclaredTypeKeys(nodes, IsPlayers)).ToHashSet();
    }

    private static string QualifiedName(SyntaxNode member, string name) =>
        member.Ancestors().OfType<TypeDeclarationSyntax>().FirstOrDefault() is { } type ? $"{type.Identifier.Text}.{name}" : name;

    // "Spell.Heal(int)" -> ["Spell", "Heal"]: the player's member is the last two names of the path.
    private static bool IsPlayersMember(IReadOnlySet<string> playerMembers, string[] path) =>
        path is [.., var type, var member] && playerMembers.Contains($"{type}.{member}");

    // For calls whose message names only the method (no type): the hidden validation calling the player's version.
    private static bool DeclaresMethodNamed(IReadOnlySet<string> playerMembers, string method) =>
        playerMembers.Any(member => member.EndsWith("." + method, StringComparison.Ordinal));

    private static LocalizedText? Explain(
        Diagnostic diagnostic,
        bool insidePlayerCode,
        IReadOnlySet<string> playerMembers,
        bool declaredInPlayerType,
        SemanticModel? model,
        bool intermediate) =>
        diagnostic.Id switch
        {
            MissingNameErrorId => ExplainMissingName(diagnostic),
            MissingReturnErrorId => PlayerMessages.MissingReturn,
            UnassignedVariableErrorId => PlayerMessages.UnassignedVariable(SpanText(diagnostic)),
            CannotConvertErrorId or CannotConvertImplicitlyErrorId =>
                ExplainNullableToValue(diagnostic, insidePlayerCode) ?? ExplainTypeMismatch(diagnostic),
            CannotConvertArgumentErrorId =>
                (insidePlayerCode ? null : ExplainMissingOverloadForType(diagnostic, playerMembers))
                    ?? ExplainCallPassedAsDelegate(diagnostic, model, intermediate)
                    ?? ExplainNullableToValue(diagnostic, insidePlayerCode)
                    ?? ExplainTypeMismatch(diagnostic),
            MissingMemberErrorId or MissingMemberOnTypeErrorId => ExplainMissingMember(diagnostic, insidePlayerCode),
            MethodGroupToNonDelegateErrorId => ExplainCountWithoutParentheses(diagnostic),
            WrongArgumentCountErrorId => ExplainDelegateCallArguments(diagnostic, model, intermediate)
                ?? ExplainWrongArgumentCount(diagnostic, insidePlayerCode, playerMembers),
            WrongDelegateParameterCountErrorId => ExplainIntermediateError(diagnostic, playerMembers, insidePlayerCode)
                ?? ExplainDelegateCallArguments(diagnostic, model, intermediate),
            MissingArgumentErrorId => ExplainDelegateCallArguments(diagnostic, model, intermediate)
                ?? ExplainMissingArgumentsOfCall(diagnostic, model),
            DuplicateMethodErrorId => ExplainDuplicateMethod(diagnostic),
            DuplicateDefinitionErrorId => ExplainDuplicateDefinition(diagnostic),
            InstanceMemberInStaticClassErrorId => ExplainMissingStaticAtDeclaration(diagnostic, declaredInPlayerType),
            ObjectReferenceRequiredErrorId => ExplainObjectReferenceRequired(diagnostic, insidePlayerCode, playerMembers),
            StaticMemberViaInstanceErrorId => ExplainStaticViaInstance(diagnostic, insidePlayerCode, playerMembers),
            OperatorTypesErrorId => ExplainEnumComparedWithText(diagnostic, playerMembers) ?? ExplainTypeParameterOperator(diagnostic),
            UnreachableArmErrorId or UnreachableCaseErrorId => intermediate && insidePlayerCode ? PlayerMessages.UnreachablePattern(diagnostic.Id == UnreachableCaseErrorId) : null,
            WithOnNonRecordErrorId => intermediate && insidePlayerCode ? ExplainWithOnNonRecord(diagnostic, model, playerMembers) : null,
            VariableInOrOrNotPatternErrorId => intermediate && insidePlayerCode ? PlayerMessages.VariableInOrOrNotPattern : null,
            _ => ExplainObjectOrientedError(diagnostic, insidePlayerCode) ?? ExplainIntermediateError(diagnostic, playerMembers, insidePlayerCode),
        };

    // An unknown name that is being called is a missing method, not a missing variable.
    private static LocalizedText ExplainMissingName(Diagnostic diagnostic) =>
        InvokedName(diagnostic) is { } method
            ? PlayerMessages.MissingMethod(method)
            : PlayerMessages.MissingVariable(SpanText(diagnostic));

    // A missing member is a missing method when the player is calling it (`x.Heal()`); when the call has a
    // receiver written by the player, the receiver's type is named. Other members only get the Length/Count hint.
    private static LocalizedText? ExplainMissingMember(Diagnostic diagnostic, bool insidePlayerCode)
    {
        if (NameAt(diagnostic) is not { } name)
        {
            return null;
        }

        var type = QuotedNames(diagnostic) is [var first, ..] ? first : null;
        if (!IsInvoked(name))
        {
            return LengthOrCountHint(name.Identifier.Text, type);
        }

        return HasReceiver(name) && insidePlayerCode && type is not null
            ? PlayerMessages.MissingMethodOnType(type, name.Identifier.Text)
            : PlayerMessages.MissingMethod(name.Identifier.Text);
    }

    // `items.Count` on an array or text finds only the LINQ method `Count()`, which is reported as a method group.
    private static LocalizedText? ExplainCountWithoutParentheses(Diagnostic diagnostic) =>
        NameAt(diagnostic) is { Identifier.Text: "Count" } name && HasReceiver(name) ? PlayerMessages.LengthNotCount : null;

    private static LocalizedText? LengthOrCountHint(string member, string? type) =>
        member == "Length" && type is not null
            && (type.StartsWith("List<", StringComparison.Ordinal) || type.StartsWith("Dictionary<", StringComparison.Ordinal))
            ? PlayerMessages.CountNotLength
            : null;

    private static SimpleNameSyntax? NameAt(Diagnostic diagnostic) =>
        diagnostic.Location.SourceTree!.GetRoot().FindNode(diagnostic.Location.SourceSpan) as SimpleNameSyntax;

    private static bool HasReceiver(SimpleNameSyntax name) =>
        name.Parent is MemberAccessExpressionSyntax access && access.Name == name;

    private static bool IsInvoked(SimpleNameSyntax name)
    {
        SyntaxNode target = HasReceiver(name) ? name.Parent! : name;
        return target.Parent is InvocationExpressionSyntax invocation && invocation.Expression == target;
    }

    // The name at the diagnostic when it is the target of an invocation, without type arguments.
    private static string? InvokedName(Diagnostic diagnostic) =>
        NameAt(diagnostic) is { } name && IsInvoked(name) ? name.Identifier.Text : null;

    // A call from the hidden validation that the player's methods can't answer: the player has the method, but
    // not the version being called.
    private static LocalizedText? ExplainMissingOverloadForType(Diagnostic diagnostic, IReadOnlySet<string> playerMembers)
    {
        var invocation = diagnostic.Location.SourceTree!.GetRoot()
            .FindNode(diagnostic.Location.SourceSpan)
            .AncestorsAndSelf()
            .OfType<InvocationExpressionSyntax>()
            .FirstOrDefault();
        var method = invocation?.Expression switch
        {
            SimpleNameSyntax name => name.Identifier.Text,
            MemberAccessExpressionSyntax access => access.Name.Identifier.Text,
            _ => null,
        };
        return method is not null && DeclaresMethodNamed(playerMembers, method) && QuotedNames(diagnostic) is [var type, ..]
            ? PlayerMessages.MissingOverloadForType(method, type)
            : null;
    }

    private static LocalizedText? ExplainWrongArgumentCount(
        Diagnostic diagnostic,
        bool insidePlayerCode,
        IReadOnlySet<string> playerMembers)
    {
        var match = ArgumentCount().Match(diagnostic.GetMessage(MessageCulture));
        if (QuotedNames(diagnostic) is not [var method, ..] || !match.Success)
        {
            return null;
        }

        var count = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
        return !insidePlayerCode && DeclaresMethodNamed(playerMembers, method)
            ? PlayerMessages.MissingOverloadForCount(method, count)
            : PlayerMessages.WrongArgumentCount(method, count);
    }

    // "...required parameter 'b' of 'Spell.Heal<T>(T, T)'": the method is the name before the parenthesis.
    // A constructor is "Golem.Golem(int, int)": its name repeats the type's.
    private static LocalizedText? ExplainMissingArguments(Diagnostic diagnostic)
    {
        if (QuotedNames(diagnostic) is not [var parameter, var signature, ..])
        {
            return null;
        }

        var path = SymbolPath(signature);
        var name = path[^1];
        if (name.Length == 0)
        {
            return null;
        }

        if (path is not [.., var type, _] || type != name)
        {
            return PlayerMessages.MissingArguments(name, parameter);
        }

        // Outside an object creation (and not a `this(...)`) the call is the implicit or explicit `base(...)` of a derived class.
        return EnclosingTypeName(diagnostic) is { } derived && !IsObjectCreation(diagnostic) && !IsInThisInitializer(diagnostic)
            ? PlayerMessages.MissingBaseConstructorArgument(parameter, type, derived)
            : PlayerMessages.MissingConstructorArguments(type, parameter);
    }

    private static bool IsObjectCreation(Diagnostic diagnostic) => diagnostic.Location.SourceTree!.GetRoot()
        .FindNode(diagnostic.Location.SourceSpan)
        .AncestorsAndSelf()
        .Any(node => node is BaseObjectCreationExpressionSyntax);

    private static bool IsInThisInitializer(Diagnostic diagnostic) => diagnostic.Location.SourceTree!.GetRoot()
        .FindNode(diagnostic.Location.SourceSpan)
        .AncestorsAndSelf()
        .Any(node => node.IsKind(SyntaxKind.ThisConstructorInitializer));

    private static string? EnclosingTypeName(Diagnostic diagnostic) => diagnostic.Location.SourceTree!.GetRoot()
        .FindNode(diagnostic.Location.SourceSpan)
        .AncestorsAndSelf()
        .OfType<TypeDeclarationSyntax>()
        .FirstOrDefault()?.Identifier.Text;

    // "Spell.Heal<T>(T, T)" or "Dictionary<string, int>.ContainsKey(string)" -> "Heal" / "ContainsKey".
    private static string MethodNameOf(string signature) => SymbolPath(signature)[^1];

    // "Type 'Spell' already defines a member called 'Heal' with the same parameter types".
    private static LocalizedText? ExplainDuplicateMethod(Diagnostic diagnostic) =>
        QuotedNames(diagnostic) is [_, var method, ..] ? PlayerMessages.DuplicateMethod(method) : null;

    // "The type 'Spell' already contains a definition for 'Validation'": the hidden check lives in a nested type.
    private static LocalizedText? ExplainDuplicateDefinition(Diagnostic diagnostic) =>
        QuotedNames(diagnostic) is [_, RoslynCodeRunner.ValidationTypeName]
            ? PlayerMessages.ReservedName(RoslynCodeRunner.ValidationTypeName)
            : null;

    // The span is the declared method name.
    private static LocalizedText? ExplainMissingStaticAtDeclaration(Diagnostic diagnostic, bool declaredInPlayerType)
    {
        var name = SpanText(diagnostic);
        if (!IsIdentifier(name))
        {
            return null;
        }

        return declaredInPlayerType ? PlayerMessages.MemberInStaticClass(name) : PlayerMessages.MissingStatic(name);
    }

    // A static class the player wrote (World 3), as opposed to the template class of World 2 that holds the player's methods.
    private static bool DeclaredInPlayerType(Diagnostic diagnostic, int lineOffset, int playerLineCount) =>
        diagnostic.Id == InstanceMemberInStaticClassErrorId
        && diagnostic.Location.SourceTree?.GetRoot().FindNode(diagnostic.Location.SourceSpan).AncestorsAndSelf().OfType<TypeDeclarationSyntax>().FirstOrDefault() is { } type
        && type.Identifier.GetLocation().GetLineSpan().StartLinePosition.Line is var line
        && line >= lineOffset
        && line < lineOffset + playerLineCount;

    // "An object reference is required for the non-static field, method, or property 'Spell.Heal(int)'": only a
    // method written by the player is "missing static"; `string.Length` or `List<int>.Count` are not the player's.
    // A field or property of the player's ("Hero.hp") is an instance member used without an object.
    private static LocalizedText? ExplainObjectReferenceRequired(
        Diagnostic diagnostic,
        bool insidePlayerCode,
        IReadOnlySet<string> playerMembers)
    {
        if (QuotedNames(diagnostic) is not [var symbol, ..])
        {
            return null;
        }

        var path = SymbolPath(symbol);
        if (symbol.Contains('('))
        {
            return IsPlayersMember(playerMembers, path) ? PlayerMessages.MissingStatic(path[^1]) : null;
        }

        if (!IsPlayersMember(playerMembers, path))
        {
            return null;
        }

        var member = path[^1];
        return insidePlayerCode
            ? PlayerMessages.InstanceMemberInStaticMember(member)
            : PlayerMessages.MissingStaticMember(member);
    }

    private static List<string> QuotedNames(Diagnostic diagnostic) => QuotedName()
        .Matches(diagnostic.GetMessage(MessageCulture))
        .Select(match => match.Groups[1].Value)
        .ToList();

    private static LocalizedText? ExplainTypeMismatch(Diagnostic diagnostic)
    {
        // Diagnostic arguments are not public API, so the two types are read from the
        // quoted names of the English message, which is stable across compiler cultures.
        var types = QuotedName().Matches(diagnostic.GetMessage(MessageCulture));
        if (types.Count < 2)
        {
            return null;
        }

        var spanText = SpanText(diagnostic);
        var name = IsIdentifier(spanText) ? spanText : AssignedVariable(diagnostic);
        return PlayerMessages.TypeMismatch(name, types[0].Groups[1].Value, types[1].Groups[1].Value);
    }

    // For `int health = 50.5;` the error sits on the literal, so the variable
    // receiving the value is looked up from the surrounding declaration or assignment.
    private static string? AssignedVariable(Diagnostic diagnostic)
    {
        var value = diagnostic.Location.SourceTree!.GetRoot().FindNode(diagnostic.Location.SourceSpan);
        var name = value.Parent switch
        {
            EqualsValueClauseSyntax { Parent: VariableDeclaratorSyntax declarator } => declarator.Identifier.Text,
            AssignmentExpressionSyntax { Left: IdentifierNameSyntax left } assignment when assignment.Right == value =>
                left.Identifier.Text,
            _ => null,
        };
        return name is not null && IsIdentifier(name) ? name : null;
    }

    private static bool IsIdentifier(string text) =>
        SyntaxFacts.IsValidIdentifier(text) && SyntaxFacts.GetKeywordKind(text) == SyntaxKind.None;

    private static string SpanText(Diagnostic diagnostic) =>
        diagnostic.Location.SourceTree!.GetText().ToString(diagnostic.Location.SourceSpan);

    [GeneratedRegex(@"takes (\d+) arguments")]
    private static partial Regex ArgumentCount();

    [GeneratedRegex("'([^']+)'")]
    private static partial Regex QuotedName();

    private static IReadOnlyList<MetadataReference> LoadReferences() =>
        ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator)
            .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path))
            .ToList();
}

