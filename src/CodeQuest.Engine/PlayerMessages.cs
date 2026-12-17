using CodeQuest.Core;

namespace CodeQuest.Engine;

internal static class PlayerMessages
{
    public static readonly LocalizedText NoSpellWritten = new(
        "Ainda não escreveste nenhum feitiço.",
        "You haven't written any spell yet.");

    public static readonly LocalizedText SpellTooLong = new(
        "O feitiço é comprido demais (mais de 20 000 caracteres).",
        "The spell is too long (more than 20,000 characters).");

    public static readonly LocalizedText SpellTooComplicated = new(
        "O feitiço é demasiado complicado para ler a tempo: simplifica-o.",
        "The spell is too complicated to read in time: simplify it.");

    public static LocalizedText ExtraClosingBrace(int line) => new(
        $"Tens uma \"}}\" a mais na linha {line}.",
        $"There's an extra \"}}\" on line {line}.");

    public static LocalizedText UnclosedBrace(int line) => new(
        $"Falta fechar uma \"{{\" aberta na linha {line}.",
        $"A \"{{\" opened on line {line} is never closed.");

    public static LocalizedText MissingVariable(string name) => new(
        $"Falta declarar a variável \"{name}\".",
        $"You still need to declare the variable \"{name}\".");

    public static readonly LocalizedText MissingReturn = new(
        "O feitiço tem de devolver um valor com return.",
        "The spell must return a value with return.");

    public static LocalizedText UnassignedVariable(string name) => new(
        $"Dá um valor à variável \"{name}\" antes de a usares.",
        $"Give the variable \"{name}\" a value before you use it.");

    public static LocalizedText TypeMismatch(string? name, string actualType, string expectedType) => name is null
        ? new LocalizedText(
            $"O valor é do tipo {actualType}, mas aqui é preciso {expectedType}.",
            $"The value is of type {actualType}, but {expectedType} is needed here.")
        : new LocalizedText(
            $"O valor de \"{name}\" é do tipo {actualType}, mas aqui é preciso {expectedType}.",
            $"The value of \"{name}\" is of type {actualType}, but {expectedType} is needed here.");

    public static readonly LocalizedText UnreadableSpell = new(
        "Há um erro no feitiço que a porta não consegue ler. Verifica tipos e nomes.",
        "There is an error in the spell that the door can't read. Check types and names.");

    public static LocalizedText MissingMethod(string name) => new(
        $"Falta o método \"{name}\".",
        $"The method \"{name}\" is missing.");

    public static LocalizedText MissingMethodOnType(string type, string name) => new(
        $"\"{type}\" não tem nenhum método \"{name}\". Verifica o nome.",
        $"\"{type}\" has no method \"{name}\". Check the name.");

    public static readonly LocalizedText CountNotLength = new(
        "Numa lista usa Count, não Length.",
        "On a list use Count, not Length.");

    public static readonly LocalizedText LengthNotCount = new(
        "Num array (ou texto) usa Length, não Count.",
        "On an array (or text) use Length, not Count.");

    public static readonly LocalizedText StatementsBelongInMethods = new(
        "Aqui só podes escrever métodos: põe as instruções dentro de um método.",
        "Only methods go here: put statements inside a method.");

    public static LocalizedText MissingOverloadForType(string name, string type) => new(
        $"Falta uma versão de \"{name}\" que receba {type}.",
        $"There's no version of \"{name}\" that takes {type}.");

    public static LocalizedText MissingOverloadForCount(string name, int count) => count == 1
        ? new LocalizedText(
            $"Falta uma versão de \"{name}\" que receba 1 argumento.",
            $"There's no version of \"{name}\" that takes 1 argument.")
        : new LocalizedText(
            $"Falta uma versão de \"{name}\" que receba {count} argumentos.",
            $"There's no version of \"{name}\" that takes {count} arguments.");

    public static LocalizedText ReservedName(string name) => new(
        $"O nome {name} está reservado; escolhe outro nome.",
        $"The name {name} is reserved; pick another name.");

    public static LocalizedText WrongArgumentCount(string name, int count) => count == 1
        ? new LocalizedText(
            $"O método \"{name}\" não recebe 1 argumento.",
            $"The method \"{name}\" doesn't take 1 argument.")
        : new LocalizedText(
            $"O método \"{name}\" não recebe {count} argumentos.",
            $"The method \"{name}\" doesn't take {count} arguments.");

    public static LocalizedText MissingArguments(string name, string parameter) => new(
        $"Falta o valor de \"{parameter}\" na chamada ao método \"{name}\".",
        $"Missing arguments in the call to method \"{name}\": no value for \"{parameter}\".");

    public static LocalizedText DuplicateMethod(string name) => new(
        $"Já existe um método \"{name}\" com estes mesmos parâmetros.",
        $"There is already a method \"{name}\" with these same parameters.");

    public static LocalizedText MissingStatic(string name) => new(
        $"Falta static no método \"{name}\".",
        $"The method \"{name}\" needs to be static.");

    public static LocalizedText MissingReturnType(string name) => new(
        $"Falta o tipo do resultado do método \"{name}\" (por exemplo int, ou void se não devolver nada).",
        $"The method \"{name}\" is missing its return type (for example int, or void if it returns nothing).");

    public static readonly LocalizedText NamespaceNotAllowed = new(
        "Não uses namespace aqui.",
        "Don't use a namespace here.");

    public static LocalizedText ForbiddenSpell(string symbol, int line) => new(
        $"Esse feitiço é proibido nesta masmorra: \"{symbol}\" (linha {line}).",
        $"That spell is forbidden in this dungeon: \"{symbol}\" (line {line}).");

    public static LocalizedText StackallocNotAllowed(int line) => new(
        $"stackalloc não é permitido nesta masmorra (linha {line}).",
        $"stackalloc is not allowed in this dungeon (line {line}).");

    public static LocalizedText StructTooBig(string name) => new(
        $"A struct \"{name}\" é grande demais (mais de 1 KB) e rebentaria a pilha: usa uma class ou menos campos.",
        $"The struct \"{name}\" is too big (over 1 KB) and would blow the stack: use a class or fewer fields.");

    public static LocalizedText FrameTooBig(string method) => new(
        $"O método \"{method}\" guarda demasiado na pilha (mais de 32 KB em structs): usa class ou menos variáveis.",
        $"The method \"{method}\" keeps too much on the stack (over 32 KB of structs): use a class or fewer variables.");

    public static LocalizedText HiddenObjectMember(string name) => new(
        $"\"{name}\" já existe em todos os objetos: escreve override para o substituir.",
        $"\"{name}\" already exists on every object: write override to replace it.");

    public static LocalizedText TypeAlreadyGiven(string name) => new(
        $"\"{name}\" já é dado pelo nível: usa-o, não o declares.",
        $"\"{name}\" is already given by the level: use it, don't declare it.");

    public static LocalizedText GenericExpansion(string name) => new(
        $"\"{name}\" chama-se a si próprio com um tipo cada vez maior (F<P<T>>): isso não tem fim. Usa o mesmo T.",
        $"\"{name}\" calls itself with an ever larger type (F<P<T>>): that never ends. Use the same T.");

    public static LocalizedText RecordMustBeImmutable(string pt, string en) => new(
        $"Um record é imutável: {pt} não é permitido aqui (usa init ou parâmetros do record).",
        $"A record is immutable: {en} is not allowed here (use init or the record's parameters).");

    public static readonly LocalizedText GenericsNotYet = new(
        "Ainda não podes escrever genéricos (<T>): chegam no Mundo 4.",
        "You can't write generics (<T>) yet: they arrive in World 4.");

    public static readonly LocalizedText TypesNotAllowed = new(
        "Ainda não podes criar tipos: escreve só métodos static.",
        "You can't create types yet: write only static methods.");

    public static readonly LocalizedText OnlyMethodsAllowed = new(
        "Para já só podes escrever métodos static, sem campos, propriedades nem construtores.",
        "For now you can only write static methods, not fields, properties or constructors.");

    public static LocalizedText NotYetInThisWorld(string pt, string en) => new(
        $"Ainda não podes escrever {pt} aqui.",
        $"You can't write {en} here yet.");

    public static readonly LocalizedText OnlyTypesAtFileLevel = new(
        "Aqui só podes escrever classes (e outros tipos): põe o código dentro de uma classe.",
        "Only classes (and other types) go here: put your code inside a class.");

    public static LocalizedText StaticConstructorFailed(string type) => new(
        $"O construtor static de \"{type}\" (ou o valor inicial de um campo static) lançou um erro.",
        $"The static constructor of \"{type}\" (or a static field's initial value) threw an error.");

    public static LocalizedText AsyncNotAllowed(int line) => new(
        $"Ainda não podes usar async nesta masmorra (linha {line}).",
        $"You can't use async in this dungeon yet (line {line}).");

    public static LocalizedText ExternNotAllowed(int line) => new(
        $"Ainda não podes usar extern nesta masmorra (linha {line}).",
        $"You can't use extern in this dungeon yet (line {line}).");

    public static LocalizedText MissingClass(string name) => new(
        $"Falta a classe \"{name}\".",
        $"The class \"{name}\" is missing.");

    public static LocalizedText UnknownType(string name) => new(
        $"Não existe nenhum tipo \"{name}\". Verifica o nome.",
        $"There is no type \"{name}\". Check the name.");

    public static LocalizedText NoConstructorForCount(string type, int count) => count == 1
        ? new LocalizedText(
            $"\"{type}\" não tem um construtor que receba 1 argumento.",
            $"\"{type}\" has no constructor that takes 1 argument.")
        : new LocalizedText(
            $"\"{type}\" não tem um construtor que receba {count} argumentos.",
            $"\"{type}\" has no constructor that takes {count} arguments.");

    public static LocalizedText MissingConstructorArguments(string type, string parameter) => new(
        $"Falta o valor de \"{parameter}\" ao criar \"{type}\".",
        $"No value for \"{parameter}\" when creating \"{type}\".");

    public static LocalizedText MissingBaseConstructorArgument(string parameter, string baseType, string derivedType) => new(
        $"Falta passar \"{parameter}\" ao construtor de \"{baseType}\": usa : base(...) no construtor de \"{derivedType}\".",
        $"\"{parameter}\" must be passed to the constructor of \"{baseType}\": use : base(...) in the constructor of \"{derivedType}\".");

    public static LocalizedText NotPublic(string member, string type) => new(
        $"\"{member}\" não é public, por isso não se pode usar aqui, fora da classe \"{type}\". Falta public?",
        $"\"{member}\" isn't public, so it can't be used here, outside the class \"{type}\". Is public missing?");

    public static LocalizedText BaseCallWithoutBaseClass(string type) => new(
        $"\"{type}\" ainda não herda de nenhuma classe, por isso base(...) não tem para onde ir: acrescenta \": ClasseBase\" depois do nome.",
        $"\"{type}\" doesn't inherit from any class yet, so base(...) has nowhere to go: add \": BaseClass\" after its name.");

    public static LocalizedText SealedBase(string type) => new(
        $"\"{type}\" não pode ser herdada (é sealed ou struct): usa uma class sem sealed como base.",
        $"\"{type}\" can't be inherited from (it is sealed or a struct): use a class without sealed as the base.");

    public static LocalizedText ConstructorNotPublic(string type) => new(
        $"O construtor de \"{type}\" não é public, por isso new não o pode usar fora da classe. Põe public antes de {type}(...).",
        $"The constructor of \"{type}\" isn't public, so new can't use it outside the class. Put public before {type}(...).");

    public static LocalizedText ConstructorWithReturnType(string type) => new(
        $"Um construtor não tem tipo de retorno: tira o void (ou o tipo) antes de \"{type}\".",
        $"A constructor has no return type: remove the void (or the type) before \"{type}\".");

    public static LocalizedText CannotAssignHere(string member) => new(
        $"\"{member}\" não se pode mudar aqui: não tem set (ou o set é private).",
        $"\"{member}\" can't be changed here: it has no set (or its set is private).");

    public static LocalizedText CannotAssignFromOutside(string member) => new(
        $"\"{member}\" não se pode mudar de fora da classe (o set é private ou não existe).",
        $"\"{member}\" can't be changed from outside the class (its set is private or missing).");

    public static LocalizedText NothingToOverride(string name) => new(
        $"Não há nenhum \"{name}\" na classe base para substituir: verifica o nome, os parâmetros e se a classe herda da base (\": Base\").",
        $"There is no \"{name}\" in the base class to override: check the name, the parameters and that the class inherits from the base (\": Base\").");

    public static LocalizedText NotOverridable(string name) => new(
        $"\"{name}\" na classe base não é virtual nem abstract, por isso não se pode fazer override.",
        $"\"{name}\" in the base class is neither virtual nor abstract, so it can't be overridden.");

    public static LocalizedText VirtualNotPublic(string name) => new(
        $"\"{name}\" é virtual, abstract ou override, por isso tem de ser public.",
        $"\"{name}\" is virtual, abstract or override, so it must be public.");

    public static LocalizedText OverrideChangesAccess(string name, string access) => new(
        $"O override de \"{name}\" tem de ter o mesmo acesso que o da classe base ({access}).",
        $"The override of \"{name}\" must have the same access as in the base class ({access}).");

    public static LocalizedText MissingImplementation(string type, string member, string required) => new(
        $"\"{type}\" ainda não implementa \"{member}\" (pedido por \"{required}\").",
        $"\"{type}\" doesn't implement \"{member}\" yet (required by \"{required}\").");

    public static LocalizedText InterfaceMemberNotPublic(string name) => new(
        $"\"{name}\" vem de uma interface, por isso tem de ser public.",
        $"\"{name}\" comes from an interface, so it must be public.");

    public static LocalizedText AbstractInNonAbstractClass(string name, string type) => new(
        $"\"{name}\" é abstract, por isso \"{type}\" também tem de ser: escreve abstract class {type}.",
        $"\"{name}\" is abstract, so \"{type}\" must be abstract too: write abstract class {type}.");

    public static LocalizedText MissingBody(string name) => new(
        $"\"{name}\" não tem corpo: escreve {{ ... }} ou, numa classe abstract, marca-o com abstract.",
        $"\"{name}\" has no body: write {{ ... }} or, in an abstract class, mark it abstract.");

    public static LocalizedText SecondBaseClass(string name) => new(
        $"Uma classe só herda de uma base, e \"{name}\" é uma classe: para a pôr a seguir à base, \"{name}\" tem de ser uma interface.",
        $"A class inherits from a single base, and \"{name}\" is a class: to list it after the base, \"{name}\" must be an interface.");

    public static LocalizedText BaseClassNotFirst(string list) => new(
        $"A classe base vem primeiro e só depois as interfaces: escreve \": {list}\".",
        $"The base class comes first, then the interfaces: write \": {list}\".");

    public static LocalizedText AbstractInstance(string type) => new(
        $"Não se pode fazer new de \"{type}\": é abstrata (ou uma interface).",
        $"You can't use new on \"{type}\": it is abstract (or an interface).");

    public static LocalizedText InstanceMemberInStaticMember(string name) => new(
        $"\"{name}\" pertence a cada objeto: um membro static não lhe pode aceder sem um objeto (ou \"{name}\" tem de ser static).",
        $"\"{name}\" belongs to each object: a static member can't use it without an object (or make \"{name}\" static).");

    public static LocalizedText MissingStaticMember(string name) => new(
        $"Falta static em \"{name}\".",
        $"\"{name}\" needs to be static.");

    public static LocalizedText StaticMemberViaInstance(string name) => new(
        $"\"{name}\" é static: pertence à classe e não a cada objeto. Tira o static.",
        $"\"{name}\" is static: it belongs to the class, not to each object. Remove the static.");

    public static LocalizedText StaticMemberViaInstanceByName(string type, string name) => new(
        $"\"{name}\" é static: usa-o pelo nome da classe (\"{type}.{name}\") e não por um objeto, ou tira o static.",
        $"\"{name}\" is static: use it through the class name (\"{type}.{name}\"), not through an object, or remove the static.");

    public static LocalizedText EnumMemberViaValue(string enumName, string value) => new(
        $"\"{value}\" é um valor do enum \"{enumName}\": escreve {enumName}.{value} e não uma variável seguida de .{value}.",
        $"\"{value}\" is a value of the enum \"{enumName}\": write {enumName}.{value}, not a variable followed by .{value}.");

    public static LocalizedText StaticClassInstance(string name) => new(
        $"\"{name}\" é static: não se cria com new; chama os seus métodos pelo nome da classe ({name}.Método(...)).",
        $"\"{name}\" is static: you don't create it with new; call its methods through the class name ({name}.Method(...)).");

    public static LocalizedText StaticClassVariable(string name) => new(
        $"\"{name}\" é static: não se declaram variáveis desse tipo; usa {name}.Método(...) diretamente.",
        $"\"{name}\" is static: you can't declare variables of that type; use {name}.Method(...) directly.");

    public static LocalizedText EnumComparedWithText(string enumName, string member) => new(
        $"\"{enumName}\" é um enum, não um texto: compara com {enumName}.{member}.",
        $"\"{enumName}\" is an enum, not a text: compare it with {enumName}.{member}.");

    public static LocalizedText EnumComparedWithText(string enumName) => new(
        $"\"{enumName}\" é um enum, não um texto: compara com um dos valores do enum.",
        $"\"{enumName}\" is an enum, not a text: compare it with one of the values of the enum.");

    public static readonly LocalizedText StructInitializerWithoutConstructor = new(
        "Numa struct sem construtor os campos não podem ter valor inicial: tira o \"= ...\" ou escreve um construtor.",
        "In a struct without a constructor the fields can't have an initial value: remove the \"= ...\" or write a constructor.");

    public static LocalizedText MemberInStaticClass(string name) => new(
        $"\"{name}\" está numa classe static, por isso também tem de ser static.",
        $"\"{name}\" is in a static class, so it has to be static too.");

    public static readonly LocalizedText DividedByZero = new(
        "Dividiste por zero.",
        "You divided by zero.");

    public static readonly LocalizedText UsedNull = new(
        "Usaste algo que está vazio (null).",
        "You used something that is empty (null).");

    public static readonly LocalizedText PositionDoesNotExist = new(
        "Tentaste usar uma posição que não existe.",
        "You tried to use a position that doesn't exist.");

    public static readonly LocalizedText KeyNotInDictionary = new(
        "Pediste uma chave que o dicionário não tem. Verifica com ContainsKey ou TryGetValue antes de a ler.",
        "You asked for a key the dictionary does not have. Check with ContainsKey or TryGetValue before reading it.");

    public static readonly LocalizedText UnexpectedFormat = new(
        "O texto não tem o formato esperado.",
        "The text isn't in the expected format.");

    public static readonly LocalizedText InfiniteRecursion = new(
        "O feitiço chama-se a si próprio sem parar (recursão infinita).",
        "The spell keeps calling itself and never stops (infinite recursion).");

    public static readonly LocalizedText StackBlown = new(
        "O feitiço rebentou a pilha: há uma recursão ou uma cadeia demasiado funda.",
        "The spell blew the stack: there is a recursion or a chain that goes too deep.");

    public static readonly LocalizedText UsedTooMuchMemory = new(
        "O feitiço gastou memória a mais: cria menos coisas, ou coisas mais pequenas.",
        "The spell used too much memory: create fewer or smaller things.");

    public static readonly LocalizedText SpellTooBigToPrepare = new(
        "O feitiço é grande demais para ser preparado: simplifica-o.",
        "The spell is too big to prepare: simplify it.");

    public static readonly LocalizedText ResultTooBig = new(
        "O resultado é grande demais.",
        "The result is too big.");

    public static readonly LocalizedText SpellFailedWhileRunning = new(
        "O feitiço falhou durante a execução.",
        "The spell failed while running.");

    public static LocalizedText CannotInferTypeArguments(string method, IReadOnlyList<string> typeParameters) => typeParameters is [var only]
        ? new LocalizedText(
            $"Não consigo adivinhar o {only} de \"{method}\": escreve-o, {method}<int>(...)",
            $"I can't guess the {only} of \"{method}\": write it out, {method}<int>(...)")
        : new LocalizedText(
            $"Não consigo adivinhar os tipos {string.Join(", ", typeParameters)} de \"{method}\": escreve-os, {method}<{Repeated("tipo", typeParameters.Count)}>(...)",
            $"I can't guess the types {string.Join(", ", typeParameters)} of \"{method}\": write them out, {method}<{Repeated("type", typeParameters.Count)}>(...)");

    private static string Repeated(string word, int count) => string.Join(", ", Enumerable.Repeat(word, count));

    public static LocalizedText ConstraintNotMet(string owner, string typeParameter, string constraint, string argument) => new(
        $"\"{owner}\" pede um {typeParameter} que seja {constraint}; \"{argument}\" não é.",
        $"\"{owner}\" needs a {typeParameter} that is {constraint}; \"{argument}\" is not.");

    public static LocalizedText LambdaParameterCount(string delegateName, int expected, int actual) => new(
        $"\"{delegateName}\" recebe {expected} {(expected == 1 ? "parâmetro" : "parâmetros")}, mas a lambda tem {actual}.",
        $"\"{delegateName}\" takes {expected} {(expected == 1 ? "parameter" : "parameters")}, but the lambda has {actual}.");

    // "Rang" is an Action: it takes no values. To send an int, use Action<int>. `sent` holds the types of the arguments
    // when the delegate is a library Action and the suggestion makes sense.
    public static LocalizedText DelegateCallArguments(string name, string delegateType, int parameters, IReadOnlyList<string>? sent)
    {
        var pt = $"\"{name}\" é um {delegateType}: {(parameters == 0 ? "não leva valores" : parameters == 1 ? "leva 1 valor" : $"leva {parameters} valores")}.";
        var en = $"\"{name}\" is {(StartsWithVowel(delegateType) ? "an" : "a")} {delegateType}: {(parameters == 0 ? "it takes no values" : parameters == 1 ? "it takes 1 value" : $"it takes {parameters} values")}.";
        if (sent is null)
        {
            return new LocalizedText(pt, en);
        }

        var suggestion = $"Action<{string.Join(", ", sent)}>";
        return sent.Count == 1
            ? new LocalizedText(
                $"{pt} Para enviar um {sent[0]}, usa {suggestion}.",
                $"{en} To send {(StartsWithVowel(sent[0]) ? "an" : "a")} {sent[0]}, use {suggestion}.")
            : new LocalizedText(
                $"{pt} Para enviar {sent.Count} valores, usa {suggestion}.",
                $"{en} To send {sent.Count} values, use {suggestion}.");
    }

    private static bool StartsWithVowel(string text) => "aeiouAEIOU".Contains(text[0]);

    public static LocalizedText EventOutsideItsClass(string type, string name) => new(
        $"Fora da classe \"{type}\" só podes fazer += ou -= no evento \"{name}\".",
        $"Outside the class \"{type}\" you can only use += or -= on the event \"{name}\".");

    public static LocalizedText NullableToValue(string expression, string nullableType, string fallback) => new(
        $"\"{expression}\" pode ser null ({nullableType}): usa {expression} ?? {fallback} ou {expression}.Value.",
        $"\"{expression}\" can be null ({nullableType}): use {expression} ?? {fallback} or {expression}.Value.");

    public static LocalizedText InitOnlyChangedLater(string property) => new(
        $"\"{property}\" só se define ao criar o objeto (init): usa with para fazer uma cópia mudada.",
        $"\"{property}\" can only be set when the object is created (init): use with to make a changed copy.");

    public static LocalizedText InitOnlyChangedLaterInClass(string property, string type) => new(
        $"\"{property}\" só se define ao criar o objeto (init): escreve-o no new (new {type} {{ {property} = ... }}) ou troca o init por set.",
        $"\"{property}\" can only be set when the object is created (init): set it in the new (new {type} {{ {property} = ... }}) or change init to set.");

    public static LocalizedText TypeParameterNotInParameters(string method, string typeParameter) => new(
        $"O {typeParameter} de \"{method}\" não aparece nos parâmetros, por isso não se consegue adivinhar.",
        $"The {typeParameter} of \"{method}\" doesn't appear in its parameters, so it can't be guessed.");

    public static LocalizedText TypeParameterCannotCompare(string typeParameter) => new(
        $"\"{typeParameter}\" ainda não sabe comparar: acrescenta where {typeParameter} : IComparable<{typeParameter}> à declaração.",
        $"\"{typeParameter}\" can't compare itself yet: add where {typeParameter} : IComparable<{typeParameter}> to the declaration.");

    public static LocalizedText TypeParameterOperator(string typeParameter) => new(
        $"Os operadores <, > não funcionam com um {typeParameter} qualquer: usa a.CompareTo(b) com where {typeParameter} : IComparable<{typeParameter}>.",
        $"The operators <, > don't work on just any {typeParameter}: use a.CompareTo(b) with where {typeParameter} : IComparable<{typeParameter}>.");

    public static LocalizedText UnreachablePattern(bool switchStatement) => switchStatement
        ? new(
            "Este padrão nunca é alcançado: um caso mais acima já serve tudo o que ele serviria. Põe o padrão mais específico primeiro e o mais geral depois, ou apaga-o, se os de cima já cobrem tudo.",
            "This pattern is never reached: a case above it already matches everything it would match. Put the more specific pattern first and the more general one after it, or remove it if the cases above already cover everything.")
        : new(
            "Este padrão nunca é alcançado: um braço mais acima já serve tudo o que ele serviria. Põe o padrão mais específico primeiro e o mais geral depois, ou apaga-o, se os de cima já cobrem tudo.",
            "This pattern is never reached: an arm above it already matches everything it would match. Put the more specific pattern first and the more general one after it, or remove it if the arms above already cover everything.");

    public static LocalizedText WithOnAClass(string type) => new(
        $"O with só funciona num record (ou numa struct): escreve record {type}(...).",
        $"with only works on a record (or a struct): write record {type}(...).");

    public static LocalizedText WithOnANonRecord => new(
        "O with só funciona num record ou numa struct.",
        "with only works on a record or a struct.");

    public static LocalizedText CallPassedAsMethod(string method) => new(
        $"Passa o método sem parênteses: {method}.",
        $"Pass the method without parentheses: {method}.");

    public static LocalizedText VariableInOrOrNotPattern => new(
        "Não podes criar uma variável dentro de um padrão com or/not: tira o nome ou separa os casos.",
        "You can't create a variable inside a pattern with or/not: remove the name or split the cases.");

    public static LocalizedText NullToTypeParameter(string typeParameter) => new(
        $"Um {typeParameter} pode não aceitar null: usa default.",
        $"A {typeParameter} may not accept null: use default.");
}
