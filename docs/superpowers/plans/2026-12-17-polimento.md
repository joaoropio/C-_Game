# Polimento (bugs pequenos, editor offline, autocompletar, som) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Fix the four small open bugs and change three design choices João approved on 2026-12-17: the editor works offline, has real C# autocomplete, and the game has sound.

**Architecture:**
- Bug fixes stay in the existing Engine and Web files.
- Monaco is restored by LibMan at build time into `wwwroot/lib` and served by the game itself.
- Autocomplete runs in the out-of-process worker, like compilation. It uses a Roslyn `SemanticModel` on the same source the compiler builds, filtered by the same allow-list rules. The server only forwards a request to the worker and its result back.
- Sound is synthesised with the Web Audio API, so there are no audio files and no borrowed assets. A mute toggle is saved in `localStorage`.

**Tech Stack:** .NET 10, Blazor Interactive Server, Roslyn, Monaco 0.52.2, LibMan (`Microsoft.Web.LibraryManager.Build`), xUnit, bUnit, Playwright.

**Spec:** `CLAUDE.md` (binding). João's decisions of 2026-12-17:
- offline editor: yes;
- autocomplete: real C# (Roslyn);
- sound: yes;
- saving: unchanged (localStorage only).

## Global Constraints

- Branch `feat/polish` from `main` (601e8cf). Merge only on João's explicit yes.
- Every player-code operation (parse, bind, completion) runs in the worker, never in the server. The server checks only `PlayerCodePrecheck.CheckLength`.
- All UI text goes in `content/ui.json` with PT and EN, keys in `UiKeys`.
- No assets taken from other games. Sounds are synthesised.
- Saving stays in `localStorage`. No accounts.
- Update `CLAUDE.md` and `README.md` in the task that changes a described behaviour:
  - line "Sem autocompletar por agora. Carregado da CDN jsDelivr…" (Tasks 4 and 7);
  - line "Animações simples … Sem som." (Task 8).
- Commit trailer: `Co-Authored-By: Claude Sonnet 5.5 <noreply@anthropic.com>`.
- Build with 0 warnings. Unit and E2E suites green before every commit.

## Review Focus

1. **Completion must never crash or hang the server.** Input: a 20,000-character nested-interpolation spell, with Ctrl+Space pressed in the middle. Expected: an empty suggestion list within the limit, and the server stays alive (Task 6 test).
2. **Completion must not leak forbidden or engine names.** Expected: nothing starting with `__`, no `Validation`, no `Environment`/`GC`/`Type`/`AppContext`/`Lazy`/`System.IO`, and no `GetType` (Task 6 tests).
3. **Completion must not steal workers from Run.** Typing fast must not make a correct Run come back `ServerBusy` or `TimedOut` (Task 7 E2E: type, then Run straight away, and it passes).
4. **Offline means offline.** Loading a level makes no request to any host but the game's own (Task 4 E2E).
5. **Sound only after a player action, and mute persists across reloads.** No sound plays on page load (Task 8 bUnit + E2E).

---

### Task 1: Line for errors raised in static initialisers

The backlog says "static-guard trip has no line". When the guard or an exception fires inside a static initialiser, `RuntimeErrorExplainer.PlayerLine` drops the frame at the guard entry, and the remaining frames are runtime frames. The `TypeInitializationException` itself carries the access site in its stack trace.

**Files:**
- Modify: `src/CodeQuest.Engine/RuntimeErrorExplainer.cs`
- Test: `tests/CodeQuest.Tests/Engine/StaticInitializerLineTests.cs`

**Interfaces:** Produces nothing new. `RuntimeError.Line` gets filled in more often.

- [ ] **Step 1: Write the failing tests** (World 3 file template `// {{PLAYER_CODE}}`, run through `RoslynCodeRunner`).
  - `StaticFieldInitializerThatRecurses_PointsAtALine`: a class whose `static int X = Down(0);` calls a recursing `static int Down(int n)`, read from a `Spell`-style entry point that `Validation` calls. Assert `RuntimeError`, explanation `PlayerMessages.InfiniteRecursion`, `Line` not null and inside the player code.
  - `StaticConstructorThatThrows_PointsAtTheThrow`: `static Golem() { throw new InvalidOperationException("x"); }`. Assert `StaticConstructorFailed("Golem")` and `Line` equal to the throw's line.
  - `StaticGuardFieldTrip_PointsAtTheAccess`: a static initialiser that trips the guard (`__sguardN`) with no player method frame left after the guard-entry filter. Assert `Line` equals the player line that first touched the type.
    - Construct it from the `LoopGuardRewriter` static-guard injection rules in `CLAUDE.md`.
    - If no such program can be written in any world after the World 4 expansion checker, write that down in the test file's comment and in the report, and keep the two tests above.
- [ ] **Step 2: Run them.** Run `dotnet test tests/CodeQuest.Tests --filter StaticInitializerLineTests`. Record which tests fail.
- [ ] **Step 3: Implement the fallback.** In `Classify`/`Explain`: when `PlayerLine(cause)` is null and the chain holds a `TypeInitializationException`, use `PlayerLine(thatException)`. Apply the same fallback in the `StackTrip` path, which today returns `AfterTrip(trip)` with a null line: pass the line found this way.
- [ ] **Step 4: Run the tests and the full suite.** All green.
- [ ] **Step 5: Commit** `fix: point static initializer errors at a line`.

### Task 2: Stop memory hogs quickly

A spell that allocates hundreds of MB is stopped only by the 3 s CPU limit. On a low-RAM machine, paging stretches this toward the 30 s backstop.

**Files:**
- Modify: `src/CodeQuest.Engine/OutOfProcessExecutor.cs` (worker `ProcessStartInfo`)
- Modify: `src/CodeQuest.Engine/RuntimeErrorExplainer.cs`
- Modify: `src/CodeQuest.Engine/PlayerMessages.cs`
- Modify: `src/CodeQuest.Engine/WorkerHost.cs`
- Test: `tests/CodeQuest.Tests/Engine/RunnerFailureTests.cs`

**Interfaces:** Produces `PlayerMessages.UsedTooMuchMemory`:
- PT: "O feitiço gastou memória a mais: cria menos coisas, ou coisas mais pequenas."
- EN: "The spell used too much memory: create fewer or smaller things."

- [ ] **Step 1: Write the failing test** `Run_SpellThatHoardsMemory_IsStoppedQuicklyAndExplained`.
  - Player code: `var hoard = new List<int[]>(); while (true) { hoard.Add(new int[10_000_000]); }`.
  - Assert `RuntimeError` with `UsedTooMuchMemory`.
  - Assert a wall time under 3 s.
  - Assert the worker that ran it is gone (`executor.LastWorkerId` is not in `WorkerIds`).
- [ ] **Step 2: Run it.** It should fail: today the result is `TimedOut`, after more than 3 s.
- [ ] **Step 3: Implement the memory limit.**
  - Start every worker with the environment variable `DOTNET_GCHeapHardLimit=0x20000000` (512 MB).
  - `ExplanationFor` maps `OutOfMemoryException` to `UsedTooMuchMemory`.
  - `WorkerHost` exits after writing a reply for a run that ended in `OutOfMemoryException`, so a damaged worker is never reused. The executor already replaces a worker that exits.
- [ ] **Step 4: Run the full suite.** Every level solution must still pass under the limit (`Levels` tests), as must the World 4 warm-up and the stress tests. If a correct solution hits the limit, stop and report it rather than raising the limit on your own.
- [ ] **Step 5: Update the docs.** Add one sentence to the `CLAUDE.md` security paragraph: a 512 MB GC heap limit in the worker, `OutOfMemoryException` is explained, and the worker is replaced after it. Commit `fix: stop memory hogs with a heap limit`.

### Task 3: Home/End and arrows on the level tabs don't scroll the page

`LevelPage.OnTabKeyDown` already moves the selection, but the browser's default action still runs: Home/End jump the page to the top or bottom, and the arrows scroll it.

**Files:**
- Modify: `src/CodeQuest.Web/Components/Pages/LevelPage.razor`
- Create: `src/CodeQuest.Web/Components/Pages/LevelPage.razor.js`
- Test: `tests/CodeQuest.E2ETests/GameJourneyTests.cs`

- [ ] **Step 1: Write the failing E2E test** `LevelTabs_HomeAndEnd_MoveSelectionWithoutScrolling`.
  - Use a small viewport (800×500) so the page can scroll.
  - Scroll to 200 px, focus the selected tab, then press End.
  - Assert the "Dicas" tab is selected and focused, and `window.scrollY` is still 200.
  - Press Home: "História" is selected and `scrollY` is still 200.
  - Do the same check for ArrowRight.
- [ ] **Step 2: Run it.** It should fail on `scrollY`.
- [ ] **Step 3: Implement the key handling.**
  - Add a JS module exporting `trapTabKeys(tablist)`. It adds one `keydown` listener that calls `preventDefault()` only for `ArrowLeft`, `ArrowRight`, `Home` and `End`.
  - `LevelPage` imports it in `OnAfterRenderAsync(firstRender)` with an `ElementReference` to the tablist.
  - Selection stays in C#.
- [ ] **Step 4: Run the E2E suite and the unit suite.** All green.
- [ ] **Step 5: Commit** `fix: keep the page still when moving between tabs`.

### Task 4: Monaco served by the game (offline)

**Files:**
- Create: `src/CodeQuest.Web/libman.json`
- Modify: `src/CodeQuest.Web/CodeQuest.Web.csproj`
- Modify: `.gitignore`
- Modify: `src/CodeQuest.Web/Components/CodeEditor.razor.js`
- Test: `tests/CodeQuest.E2ETests/SmokeTests.cs`

**Interfaces:** Produces the folder `wwwroot/lib/monaco-editor/min/vs/…`, served at `/lib/monaco-editor/min/vs`.

- [ ] **Step 1: Write the failing E2E test** `LevelPage_LoadsTheEditorFromTheGameItself`.
  - Record every request the page makes while opening `/level/01-variables` and waiting until the editor has loaded (the `textbox "Editor content"` appears).
  - Assert every request URL's host is the game's own host.
  - Assert the editor has loaded.
- [ ] **Step 2: Run it.** It should fail because of the `cdn.jsdelivr.net` requests.
- [ ] **Step 3: Set up the LibMan restore.**
  - Add `libman.json` with provider `jsdelivr`, library `monaco-editor@0.52.2` and destination `wwwroot/lib/monaco-editor`, restoring only the `min/vs/` files.
  - Check that LibMan's `files` list accepts that folder. If it does not, list the needed files.
  - Add the package reference `Microsoft.Web.LibraryManager.Build`, so a normal `dotnet build` restores them.
  - Add `src/CodeQuest.Web/wwwroot/lib/` to `.gitignore`.
  - The build needs internet once; after that the game runs offline.
- [ ] **Step 4: Point the editor at the local copy.**
  - In `CodeEditor.razor.js`, set `monacoRoot = "/lib/monaco-editor/min"`.
  - The worker loads from the same origin: `getWorkerUrl` can return `${monacoBase}/base/worker/workerMain.js`, with `MonacoEnvironment.baseUrl` set as it is today.
  - Keep the load-failure message path working.
- [ ] **Step 5: Run the checks.** Run `dotnet build` from a clean clone of the branch (to prove the restore works). Then run the E2E and unit suites, all green.
- [ ] **Step 6: Update the docs and commit.**
  - In `CLAUDE.md`, replace "Carregado da CDN jsDelivr com versão fixa (não funciona offline)." with "Servido pelo próprio jogo (LibMan restaura a versão fixa 0.52.2 em `wwwroot/lib` ao compilar; funciona offline depois da primeira compilação)."
  - Update the README's "how to run" section.
  - Commit `feat: serve the editor from the game`.

### Task 5: Leaving the editor with the keyboard

Monaco uses Tab for indentation, so keyboard users can't leave the editor.

**Files:**
- Modify: `src/CodeQuest.Web/Components/CodeEditor.razor.js`
- Modify: `src/CodeQuest.Web/Components/CodeEditor.razor`
- Modify: `src/CodeQuest.Web/Components/CodeEditor.razor.css`
- Modify: `content/ui.json` and `UiKeys` (key `editor.leaveHint`)
- Test: `tests/CodeQuest.E2ETests/GameJourneyTests.cs`
- Test: `tests/CodeQuest.Tests/Web/` (bUnit test for the hint)

**Rule:** Escape, then Tab, moves focus to the next focusable element after the editor; Escape, then Shift+Tab, moves to the previous one. A Tab without a preceding Escape still indents. Any other key after Escape disarms. If a Monaco widget (suggestions or find) is open, Escape closes it first and does not arm.

**Hint text (`editor.leaveHint`):**
- PT: "Para sair do editor com o teclado: Esc e depois Tab."
- EN: "To leave the editor with the keyboard: Esc, then Tab."

It sits under the editor and is linked by `aria-describedby` on Monaco's textarea.

- [ ] **Step 1: Write the failing tests.**
  - E2E `Editor_EscapeThenTab_MovesFocusToRunButton`: click into the editor, press Escape then Tab, and assert the focused element is the "Lançar feitiço" button.
  - E2E `Editor_TabAlone_Indents`: press Tab, and the editor value contains 4 spaces at the cursor; focus stays in the editor.
  - bUnit `CodeEditor_ShowsLeaveHint_InPtAndEn`.
- [ ] **Step 2: Run them.** They should fail.
- [ ] **Step 3: Implement the rule** with `editor.onKeyDown`, plus the hint markup and CSS (small and muted).
- [ ] **Step 4: Run the suites.** All green.
- [ ] **Step 5: Commit** `fix: let keyboard users leave the editor`.

### Task 6: Completion engine in the worker

**Files:**
- Create: `src/CodeQuest.Core/Running/CompletionRequest.cs`
- Create: `src/CodeQuest.Core/Running/CompletionItem.cs`
- Create: `src/CodeQuest.Core/Running/ICodeCompleter.cs`
- Create: `src/CodeQuest.Engine/PlayerCompletion.cs`
- Modify: `src/CodeQuest.Engine/WorkerProtocol.cs`
- Modify: `src/CodeQuest.Engine/WorkerHost.cs`
- Modify: `src/CodeQuest.Engine/OutOfProcessExecutor.cs`
- Modify: `src/CodeQuest.Engine/RoslynCodeRunner.cs`
- Modify: `src/CodeQuest.Engine/ForbiddenApiChecker.cs` (expose the symbol rule)
- Test: `tests/CodeQuest.Tests/Engine/CompletionTests.cs`
- Test: `tests/CodeQuest.Tests/Engine/OutOfProcessProtocolTests.cs`

**Interfaces (produced):**

```csharp
namespace CodeQuest.Core.Running;
public sealed record CompletionRequest(string Template, string PlayerCode, string ValidationSource, int World, int Line, int Column); // Line/Column: 1-based, inside PlayerCode
public enum CompletionKind { Keyword, Local, Parameter, Field, Property, Method, Event, Type, Namespace, EnumMember }
public sealed record CompletionItem(string Label, CompletionKind Kind, string Detail); // Detail: symbol display, e.g. "void List<int>.Add(int item)"; "" for keywords
public interface ICodeCompleter { Task<IReadOnlyList<CompletionItem>> CompleteAsync(CompletionRequest request, CancellationToken cancellationToken); }
```

`RoslynCodeRunner` implements `ICodeCompleter` as well, using the same `OutOfProcessExecutor`.

**Protocol:**
- The request frame becomes `WorkerRequest(RunRequest? Run, CompletionRequest? Complete)`.
- `WorkerReply` gains `IReadOnlyList<CompletionItem>? Completions`.
- A completion writes `Started`, then `Compiled`, then the reply.
- The executor applies its own limits to completion: 2 s CPU and 10 s wall over the whole request.
- On a limit, a dead worker, `ServerBusy`, a length over 20,000, or an engine error, the result is an empty list. The worker is killed or retired exactly as for a run.
- Completion never throws to the caller except on cancellation.

**Rules for `PlayerCompletion.Complete(CompletionRequest) -> IReadOnlyList<CompletionItem>`:**
- Build the same syntax trees and compilation `PlayerCompiler` builds for a run: template plus player code, the `Validation` source, world, and nullable for World ≥ 4. Do not run the `LoopGuardRewriter`. Map `Line`/`Column` to a position via the same player-line offset.
- **After a `.`:** if the token left of the position is `.` (or an identifier after a `.`), get the expression's type (or the type or namespace symbol for a static access) and use `LookupSymbols(position, container, includeReducedExtensionMethods: true)`.
- **Otherwise:** `LookupSymbols(position)`, plus the C# keywords the current world accepts. Never offer `namespace`, `async`, `await`, `unsafe`, `stackalloc`, `extern`, `fixed`, `volatile`, `dynamic`, `goto`; nor `delegate`, `event`, `record` below World 4.
- **Drop:**
  - any symbol whose name starts with `__`;
  - `Validation`;
  - compiler-generated and inaccessible symbols;
  - operators and constructors (`.ctor`);
  - anything `ForbiddenApiChecker` would reject. Extract `internal static bool IsForbidden(ISymbol symbol)` from its existing rules, so the run check and completion share one rule. This drops `object.GetType`.
- Overloads collapse to one item per name: the first overload's `Detail`, plus " (+N)" when there are more.
- Sort by label, case-insensitively. Return at most 300 items.

- [ ] **Step 1: Write the failing tests** in `CompletionTests`. Each one is a small template, player code with a cursor and an expected set. Call `PlayerCompletion.Complete` directly for speed, plus two tests through `RoslynCodeRunner`.
  - `AfterListDot_OffersListMembers`: `var l = new List<int>(); l.` → contains `Add` (Method), `Count` (Property), `Where` (Method, extension); not `GetType`.
  - `AfterStringDot_OffersStringMembers`: `"a".` → contains `Length`, `ToUpper`.
  - `AtStatementStart_OffersLocalsAndKeywords`: contains the local `hp`, `if`, `for`, `return`; not `namespace`, `async`, `goto`.
  - `NeverOffersEngineOrForbiddenNames`: no `__LoopGuard`, `__guard0`, `Validation`, `Environment`, `GC`, `AppContext`, `Type`, `Lazy`, `Activator`.
  - `WorldThreeFile_OffersPlayersOwnMembers`: `class Golem { public int Hp; } … new Golem().` → contains `Hp` (Field).
  - `WorldFour_OffersRecordAndGenericKeywords`: `record` is offered in World 4 and not in World 3.
  - `LevelGivenType_IsOffered`: level `22-linq`: `Ingredient` is offered, and `Validation` is not.
  - `OverloadsCollapse`: `Console.WriteLine` appears once, with " (+" in `Detail`.
  - `ThroughRunner_ReturnsItems`.
  - `ThroughRunner_MaliciousSpell_ReturnsEmptyAndServerStaysHealthy`: the 20,000-character nested-interpolation spell from the compile-runaway tests, with the cursor in it. Assert an empty list in under 12 s wall, then a normal `RunAsync` of `return "ok";` passes.
  - Protocol test: `CompletionRequest`/`Completions` round-trip.
- [ ] **Step 2: Run them.** They should fail to compile or fail.
- [ ] **Step 3: Implement.** Types, the `IsForbidden` extraction, `PlayerCompletion`, protocol, `WorkerHost` dispatch, and the executor's `CompleteAsync` with its limits.
- [ ] **Step 4: Run the full unit suite twice.** Green both times.
- [ ] **Step 5: Commit** `feat: c# completion computed in the worker`.

### Task 7: Autocomplete in the editor

**Files:**
- Modify: `src/CodeQuest.Web/Program.cs`
- Modify: `src/CodeQuest.Web/Components/CodeEditor.razor`
- Modify: `src/CodeQuest.Web/Components/CodeEditor.razor.js`
- Modify: `src/CodeQuest.Web/Components/Pages/LevelPage.razor` (passes level data)
- Test: `tests/CodeQuest.Tests/Web/CodeEditorTests.cs` (bUnit)
- Test: `tests/CodeQuest.E2ETests/GameJourneyTests.cs`

**Interfaces:**
- Consumes `ICodeCompleter` and `CompletionItem` from Task 6.
- `CodeEditor` gains `[Parameter] public CompletionContext? Completion { get; set; }`, with `public sealed record CompletionContext(string Template, string ValidationSource, int World)` in the Web project.
- It also gains `[JSInvokable] public Task<CompletionItem[]> CompleteAsync(string code, int line, int column)`.

**Rules:**
- **DI:** register `RoslynCodeRunner` once as a singleton, exposed as both `ICodeRunner` and `ICodeCompleter`.
- **Bridge:** `create(element, code, dotNetRef)` registers a Monaco `CompletionItemProvider` for `csharp`, with trigger character `.`. It calls `dotNetRef.invokeMethodAsync("CompleteAsync", model.getValue(), position.lineNumber, position.column)` and maps `CompletionKind` to `monaco.languages.CompletionItemKind`. The range is the word at the position.
- **Only one provider for the whole page.** It finds the right editor through the model.
- **Editor options:**
  - `quickSuggestions: { other: true, comments: false, strings: false }`, `suggestOnTriggerCharacters: true`;
  - `wordBasedSuggestions: "off"`, `snippetSuggestions: "none"`;
  - remove the Ctrl+Space no-op command;
  - keep `parameterHints` off (not asked for).
- **Concurrency:** in C#, a newer request cancels the previous one through a `CancellationTokenSource`. A cancelled request returns an empty array.
- **Without a context:** if `Completion` is null, the provider returns no items (the Grimoire examples editor, if any).

- [ ] **Step 1: Write the failing tests.**
  - bUnit `CodeEditor_CompleteAsync_ForwardsLevelDataAndCursor`: with a fake `ICodeCompleter`, assert the request carries the template, validation, world, line and column, and the result is returned.
  - bUnit `CodeEditor_CompleteAsync_NewerCallCancelsOlder`.
  - E2E `Editor_TypingDotAfterAList_ShowsListMembers`: level `10-lists`. Type `var l = new List<int>();` then `l.`; the suggest widget shows `Add`.
  - E2E `Editor_TypingThenRunningAtOnce_StillPasses`: level 1. Type the solution with suggestions popping up, click Run immediately, and the level passes.
- [ ] **Step 2: Run them.** They should fail.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run the full unit and E2E suites.** Green.
- [ ] **Step 5: Update the docs and commit.**
  - In `CLAUDE.md`, replace "Sem autocompletar por agora." with "Autocompletar de C# real: as sugestões são calculadas pelo Roslyn no processo à parte (nunca no servidor), filtradas pelas mesmas regras da lista de APIs permitidas; nunca mostram nomes do motor nem `Validation`."
  - Add one line to the README.
  - Commit `feat: autocomplete in the editor`.

### Task 8: Sound

**Files:**
- Create: `src/CodeQuest.Web/wwwroot/sound.js`
- Create: `src/CodeQuest.Web/Services/SoundSettings.cs`
- Create: `src/CodeQuest.Web/Components/SoundToggle.razor`
- Create: `src/CodeQuest.Web/Components/SoundToggle.razor.css`
- Modify: `src/CodeQuest.Web/Components/Layout/MainLayout.razor` (toggle next to the language switcher)
- Modify: `src/CodeQuest.Web/Components/Pages/LevelPage.razor`
- Modify: `src/CodeQuest.Web/Program.cs`
- Modify: `content/ui.json` and `UiKeys`
- Test: `tests/CodeQuest.Tests/Web/SoundToggleTests.cs`, `LevelPageTests` (bUnit)
- Test: `tests/CodeQuest.E2ETests/GameJourneyTests.cs`

**Interfaces:**
- `sound.js` exports `play(name)` for `"pass"`, `"fail"` and `"star"`:
  - `"pass"`: a short rising three-note arpeggio, about 0.6 s, triangle wave.
  - `"fail"`: two low descending notes, about 0.35 s, soft square wave at low volume.
  - `"star"`: one bright blip, about 0.12 s.
  - All are synthesised with one lazily created `AudioContext`, peak gain ≤ 0.2.
- `play` does nothing if sound is off. It reads `localStorage["cq.sound"]`: `"off"` means muted, and any other value or no value means on.
- `SoundSettings` (scoped) has `bool Enabled`, `Task LoadAsync()`, `Task SetAsync(bool)` (persists to `cq.sound`), `Task PlayAsync(string name)`, and `event Action? Changed`.
- `SoundToggle` is a button with `aria-pressed`.
  - Labels: `sound.on` PT "Som ligado" / EN "Sound on"; `sound.off` PT "Som desligado" / EN "Sound off".
  - Icon: a simple speaker SVG drawn here (with waves, or crossed out).

**When sounds play:**
- Run result `Passed`: play `"pass"`, then `"star"` once per star with 150 ms between them, while the victory dialog opens.
- `ChecksFailed`, `CompilationFailed`, `CodeRejected`, `RuntimeError` or `TimedOut`: play `"fail"`.
- `ServerBusy`: no sound.
- Nothing else plays: no sound on load or navigation.

- [ ] **Step 1: Write the failing tests.**
  - bUnit `SoundToggle_TogglesAndPersists`: with JSInterop in loose mode, a click sets `cq.sound` to `"off"` and back to `"on"`; `aria-pressed` and the label are correct in PT and EN.
  - bUnit `LevelPage_PlaysPassThenStars_OnPassed`: assert the JS calls `play("pass")` then 3× `play("star")` for a 3-star pass.
  - bUnit `LevelPage_PlaysFail_OnFailure`.
  - bUnit `LevelPage_PlaysNothing_OnServerBusy`.
  - E2E `Sound_MutedChoiceSurvivesReload`: click the toggle, reload, and it still shows "Som desligado".
  - E2E `Sound_NothingPlaysOnLoad`: stub `window.AudioContext` before the page scripts; assert it was never constructed after load.
- [ ] **Step 2: Run them.** They should fail.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run the full suites.** Green.
- [ ] **Step 5: Update the docs and commit.**
  - In `CLAUDE.md`, replace "Sem som." with "Som curto sintetizado no browser (passar, falhar, estrelas), com botão para desligar guardado em `localStorage`."
  - Commit `feat: sound effects with a mute toggle`.

### Task 9: Final verification

- [ ] Run `dotnet build`: 0 warnings. Run the unit suite twice and the E2E suite once: all green.
- [ ] **Browser check with the dev server:**
  - Take the network tab offline after the first load: the editor still works.
  - Autocomplete on `l.`.
  - Esc and then Tab leaves the editor.
  - Home and End on the tabs don't scroll the page.
  - Pass level 1: the sound plays (check that the `play` calls happen), and the mute toggle survives a reload.
- [ ] Leave nothing running.
