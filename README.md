# Code Quest: a masmorra do C#

Jogo web onde o jogador é um mago e a magia é código C#. Cada sala da masmorra é um desafio: o código escrito no editor é compilado com Roslyn, validado por testes escondidos e, se passar, a porta abre. Pensado para aprender C# do zero, com interface em PT-PT e EN, Grimório (documentação dentro do jogo) e progresso guardado no `localStorage`. O editor tem autocompletar de C# real (calculado pelo Roslyn no processo à parte).

Estado atual: Mundo 1, níveis 1 a 6 (variáveis, operadores, condições, ciclos, arrays, strings); Mundo 2, níveis 7 a 11 (métodos, sobrecarga e parâmetros opcionais, exceções, List, Dictionary); Mundo 3, níveis 12 a 17 (classes, construtores, herança, polimorfismo, interfaces, static, enum e struct); Mundo 4, níveis 18 a 24 (genéricos, delegates, eventos, lambdas, LINQ, records, nullable). Os Mundos 1 a 4 estão integrados na branch principal.

## Requisitos

- Visual Studio 2026 ou um SDK de .NET que compile projetos `net10.0`. Foi desenvolvido com o SDK 11 que vem com o Visual Studio (não há `global.json`).
- Runtime .NET 10 (`Microsoft.NETCore.App` e `Microsoft.AspNetCore.App` 10.x) para correr a aplicação e os testes. Vem com a instalação do Visual Studio 2026. Só com o SDK 11 o projeto compila, mas não arranca nem os testes correm.
- Internet só na primeira compilação: o LibMan restaura o editor Monaco (versão fixa 0.52.2, da CDN jsDelivr) para `src/CodeQuest.Web/wwwroot/lib` (pasta ignorada pelo git). Depois disso o jogo funciona offline, exceto as fontes do Google Fonts, que passam a usar as fontes do sistema. Os testes E2E também precisam de internet na primeira execução, para descarregar o Chromium.

## Como correr

```powershell
dotnet run --project src/CodeQuest.Web
```

O endereço aparece na consola. Em alternativa, abre `CodeQuest.sln` no Visual Studio e arranca o projeto `CodeQuest.Web`.

## Como correr os testes

```powershell
dotnet test
```

- `CodeQuest.Tests` (xUnit e bUnit): domínio, motor, conteúdo, solução de cada nível e componentes Blazor.
- `CodeQuest.E2ETests` (Playwright): percursos do jogador num browser real, com o servidor a correr em Kestrel. No arranque, o fixture executa `playwright install chromium` (via `Microsoft.Playwright`), por isso não é preciso instalar o browser à mão. A primeira execução descarrega o Chromium e demora mais.

Para correr só um projeto: `dotnet test tests/CodeQuest.Tests` ou `dotnet test tests/CodeQuest.E2ETests`.

## Arquitetura

| Projeto | Responsabilidade | Depende de |
|---|---|---|
| `src/CodeQuest.Core` | Domínio: níveis, Grimório, textos da interface, progresso e estrelas; interface `ICodeRunner`. Só usa a BCL (`System.Text.Json`). | nada |
| `src/CodeQuest.Engine` | Envia o código do jogador ao processo do `CodeQuest.Runner`, que o lê, compila com Roslyn e executa num `AssemblyLoadContext` colecionável (o servidor só confere o tamanho). Verifica APIs proibidas, injeta o limite de ciclos e explica erros a iniciantes. Implementa `ICodeRunner`. | Core |
| `src/CodeQuest.Runner` | Processo de consola que lê, compila e executa o código do jogador (stdin: o texto do jogador e os dados do nível; stdout: o resultado em JSON). | Core, Engine |
| `src/CodeQuest.Web` | Blazor Web App (Interactive Server): páginas, componentes, interop com o Monaco (`CodeEditor.razor.js`) e leitura do progresso no `localStorage`. | Core, Engine |
| `tests/CodeQuest.Tests` | Testes xUnit e bUnit. | Core, Engine, Runner, Web |
| `tests/CodeQuest.E2ETests` | Testes Playwright. | Web |

As dependências apontam para dentro: o Core não conhece Blazor nem Roslyn.

O conteúdo fica em `content/`, na raiz, partilhado pela Web e pelos testes (os três projetos copiam-no para a saída):

```
content/
  levels/<NN-nome>/
    level.json      metadados e textos PT/EN
    Template.cs     código à volta do código do jogador
    Starter.cs      código inicial mostrado no editor
    Solution.cs     solução de referência
    Validation.cs   testes escondidos
    scene.svg       vinheta mostrada no topo do pergaminho
  grimoire/<id>.json   uma página do Grimório por conceito
  ui.json              textos da interface em PT/EN
```

## Como acrescentar um nível

Não é preciso mexer no motor, na interface nem nos `.csproj`: os níveis são descobertos a partir das pastas de `content/levels/`.

No Mundo 4 (`"world": 4` no `level.json`) o motor deixa de rejeitar genéricos, `delegate`, `event` e `record`, e compila com o contexto nullable ativo (`string?`). O `Template.cs` continua a ser só a linha `// {{PLAYER_CODE}}`, e a `Validation.cs` usa os tipos da BCL totalmente qualificados. Três regras novas rejeitam o código antes de correr: um tipo ou método genérico não pode ser usado com um argumento de tipo que contém o próprio parâmetro (`F<P<T>>`, `F<List<T>>`, `F<(T, T)>`, nem inferido); um parâmetro de tipo conta como 1 KB em structs e corpos (uma `struct Pair<T>` com dois campos `T` é rejeitada); e um `record` não pode ter `set`, campos que não sejam `readonly` nem `this` como valor em construtores e inicializadores. Quem testa páginas do Grimório ou níveis do Mundo 4 tem de passar o mundo no `RunRequest` (`new RunRequest(template, código, validação, level.World)`).

1. Cria a pasta `content/levels/<NN-nome>/` (por exemplo `12-...`).
2. `level.json`, com estes campos:
   - `id` (igual ao nome da pasta, por convenção: nada o verifica), `world`, `number`;
   - `title`, `story` e `concept`, cada um com `pt` e `en`;
   - `hints`: lista de textos `{ pt, en }`. Cada nível tem exatamente 2 dicas;
   - `maxStatementsForThreeStars`: nº máximo de instruções (contadas pelo Roslyn) da solução para ter 3 estrelas;
   - `grimoirePageId`: `id` da página do Grimório deste nível;
   - `sceneLabel`: `{ pt, en }` com a descrição curta da vinheta (é o nome acessível da imagem).
3. `Template.cs`: o código C# à volta do código do jogador. Tem de ter exatamente uma linha `// {{PLAYER_CODE}}`, sozinha na linha (os espaços à volta ignoram-se). É aí que o código do jogador é inserido. No Mundo 1 o jogador só escreve o corpo de um método já dado. No Mundo 2 o marcador fica diretamente dentro de `public static partial class Spell` e o jogador escreve métodos `static`. No Mundo 3 o `Template.cs` tem só a linha `// {{PLAYER_CODE}}`, ao nível do ficheiro: o jogador escreve as suas próprias classes (e `struct`, `interface`, `enum`), com campos, propriedades e construtores; ficam rejeitados `namespace`, destrutores, operadores e conversões, eventos, `record`, `delegate`, `async`, `extern`, instruções soltas e tipos chamados `Validation` ou `System`; identificadores começados por `__` ficam reservados. `using` é permitido só para os namespaces permitidos.
4. `Starter.cs`: o código inicial que aparece no editor. Tem de **não** passar na validação.
5. `Solution.cs`: uma solução que passa na validação e cabe em `maxStatementsForThreeStars`.
6. `Validation.cs`: os testes escondidos, compilados juntamente com o `Template.cs` e o código do jogador. Define `public static class Validation` (no Mundo 2, dentro de `public static partial class Spell`, para ver os métodos privados do jogador; no Mundo 3 fica ao nível do ficheiro, como no Mundo 1, e vê os tipos do jogador, que são `internal`, e os seus membros `public`; pode usar reflexão, ignorando os campos `__…` que o motor acrescenta) com `public static IEnumerable<(string Case, string Expected, string Actual)> Run()`. Cada `yield return (caso, esperado, obtido)` é **um caso testado**, passe ou falhe: devolve-se sempre todos. `Case` é a entrada em texto (`attack = 10, defense = 3`) ou o nome da variável a verificar; `Expected` e `Actual` são os valores escritos como literais C# (`6`, `"M6"`, `true`, `{ 2, 3, 5 }`, `{ }`; números com `InvariantCulture`) ou descrições curtas em inglês de um resultado que não é um valor (`throws ArgumentException`, `not a List<string>`), por isso não têm idioma. Numa `Validation` aninhada em `Spell`, ou no Mundo 3 (o jogador pode declarar classes chamadas `List` ou `Math`), os tipos da BCL escrevem-se totalmente qualificados (`global::System.…`) para não colidirem com os nomes do jogador. Uma `Validation` não deve fazer `catch (Exception)` à volta do código do jogador (apanha só a exceção que o nível ensina): o motor devolve na mesma erro de recursão ou tempo esgotado, mas sem a linha. O motor compara `Expected` e `Actual` como texto: o caso passa se forem iguais, e o nível passa se todos passarem. Exemplo:

   ```csharp
   public static class Validation
   {
       public static IEnumerable<(string Case, string Expected, string Actual)> Run()
       {
           foreach (var (attack, defense, multiplier, expected) in new[] { (10, 3, 2, 17), (5, 0, 3, 15) })
           {
               var actual = Spell.Damage(attack, defense, multiplier);
               yield return (
                   $"attack = {attack}, defense = {defense}, multiplier = {multiplier}",
                   FormattableString.Invariant($"{expected}"),
                   FormattableString.Invariant($"{actual}"));
           }
       }
   }
   ```

7. `scene.svg`: a vinheta do nível (obrigatória; viewBox `0 0 540 210`, `preserveAspectRatio="xMidYMid slice"`, estilo de parede de pedra; `aria-hidden="true"`, porque o nome acessível vem de `sceneLabel`). Como o SVG é injetado como marcação, o `SceneSvgValidator` (nos testes) só aceita: XML bem formado com raiz `svg`; elementos e atributos de uma lista permitida; nada de `<style>`, comentários, instruções de processamento ou doctype; `href` só internos (`#id`); `url(...)` só para `#id`.
8. `content/grimoire/<id>.json`: a página do Grimório (`id`, `world`, `title`, `whatItIs`, `syntax` (os três com `pt` e `en`), `example`, `commonMistakes` com 2 ou 3 entradas, `learnUrl` para o Microsoft Learn). O `example` tem de compilar e não pode reutilizar os identificadores do nível. Se o nível usar uma página que já existe, não é preciso criar outra.
9. Corre `dotnet test`. Os testes descobrem o novo nível sozinhos e verificam que a solução passa, que o inicial não passa, que a solução cabe no limite de estrelas, que a vinheta é segura, que há PT e EN em todos os textos, 2 dicas, um único marcador e uma página do Grimório válida.

Regras do código do jogador: só são permitidos os namespaces `System`, `System.Collections.Generic`, `System.Linq` e `System.Text` (mais os tipos do próprio nível), já importados: o jogador nunca escreve `using`. Dentro de `System` ficam proibidos, entre outros, `Environment`, `AppDomain`, `GC`, `Activator`, `Type`, `Delegate`, `Lazy<T>`, a leitura da consola e `dynamic`. O nome `Validation` está reservado (declarado ou mencionado), tal como os tipos de topo que a `Validation` de um nível declara para o jogador usar (`GivenTypeChecker`): esses não levam guardas do motor, por isso não podem ter campos `object` nem campos mutáveis que se referenciem a si próprios. Um nível que precise de mais namespaces tem de alargar essa lista em `ForbiddenApiChecker`.

## Segurança

O código do jogador tem no máximo 20 000 caracteres (a única coisa que o servidor lhe confere) e todo o resto (verificações, contagem de instruções, compilação e execução) acontece num processo à parte (`CodeQuest.Runner`, num `AssemblyLoadContext` colecionável): um estouro de pilha do compilador ou da biblioteca do .NET, ou um feitiço que demora minutos a compilar, mata esse processo e não o servidor (o resultado é explicado ao jogador). Há uma lista de APIs permitidas, um contador que interrompe ciclos infinitos (`LoopGuardRewriter`), 5 segundos de CPU do processo para ler e compilar ("demasiado complicado para ler a tempo") e 3 segundos de CPU para executar, impostos pelo servidor a matar o processo. Isto chega para uso local, mas um processo filho não é uma sandbox (tem as permissões do utilizador). Num alojamento público, o executor tem de correr num contentor ou noutra sandbox; a execução está atrás de `ICodeRunner` precisamente para isso.
