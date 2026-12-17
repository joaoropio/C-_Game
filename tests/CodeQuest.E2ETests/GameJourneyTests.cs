using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace CodeQuest.E2ETests;

[Collection(GameServerCollection.Name)]
public class GameJourneyTests(GameServerFixture server)
{
    private const string Level1Solution = "string name = \"Merlin\";\nint health = 100;\ndouble mana = 50.5;\nbool isAlive = true;\n";
    private const float Timeout = 15_000;
    private const string HotReloadProbePath = "/_framework/dotnet-browser-tools/";

    [Fact]
    public async Task Level1_TypeSolution_DoorOpensAndStarsShown()
    {
        await using var context = await server.Browser.NewContextAsync();
        var page = await context.NewPageAsync();
        var browser = CollectBrowserProblems(context, page);

        await OpenLevelAsync(page, "01-variables");
        await TypeCodeAsync(page, Level1Solution);
        await RunAsync(page);

        await Expect(page.Locator(".victory[role=dialog][aria-modal=true]")).ToBeInViewportAsync(new() { Timeout = Timeout });
        await Expect(page.Locator(".victory button.next")).ToBeFocusedAsync(new() { Timeout = Timeout });
        await Expect(page.Locator(".victory svg.victory-scene")).ToBeAttachedAsync(new() { Timeout = Timeout });
        await Expect(page.Locator(".victory .result-stars")).ToHaveAttributeAsync("aria-label", "3 de 3 estrelas", new() { Timeout = Timeout });
        await Expect(page.Locator(".victory .star.filled")).ToHaveCountAsync(3, new() { Timeout = Timeout });

        // Monaco starts its worker lazily: require positive proof that workerMain.js was served before trusting the problem list.
        await browser.WorkerLoaded.WaitAsync(TimeSpan.FromMilliseconds(Timeout));
        Assert.True(browser.Problems.Count == 0, string.Join(Environment.NewLine, browser.Problems));
    }

    [Theory]
    [InlineData(1280, 800)]
    [InlineData(360, 740)]
    [InlineData(1280, 480)]
    [InlineData(800, 450)]
    public async Task Level1_VictoryDialog_DoorIsCentredInTheDialog(int width, int height)
    {
        await using var context = await server.Browser.NewContextAsync();
        var page = await context.NewPageAsync();
        await page.SetViewportSizeAsync(width, height);

        await OpenLevelAsync(page, "01-variables");
        await TypeCodeAsync(page, Level1Solution);
        await RunAsync(page);
        await Expect(page.Locator(".victory .victory-scene")).ToBeVisibleAsync(new() { Timeout = Timeout });

        var offsets = await page.EvaluateAsync<double[]>(
            """
            () => {
                const centre = element => { const box = element.getBoundingClientRect(); return box.left + box.width / 2; };
                const dialog = centre(document.querySelector('.victory'));
                return ['.victory-scene', '.victory-scene .door-opening']
                    .map(selector => Math.abs(centre(document.querySelector(selector)) - dialog));
            }
            """);

        Assert.All(offsets, offset => Assert.InRange(offset, 0, 2));
    }

    [Fact]
    public async Task Level1_VictoryDialog_NextLevelGoesToLevel2()
    {
        await using var context = await server.Browser.NewContextAsync();
        var page = await context.NewPageAsync();

        await OpenLevelAsync(page, "01-variables");
        await TypeCodeAsync(page, Level1Solution);
        await RunAsync(page);
        await Expect(page.Locator(".victory")).ToBeInViewportAsync(new() { Timeout = Timeout });
        await page.GetByRole(AriaRole.Button, new() { Name = "Próximo nível" }).ClickAsync();

        await Expect(page).ToHaveURLAsync($"{server.BaseUrl}/level/02-operators", new() { Timeout = Timeout });
        await Expect(page.Locator(".victory")).ToHaveCountAsync(0, new() { Timeout = Timeout });
    }

    [Fact]
    public async Task Level1_VictoryDialog_StayKeepsCode()
    {
        await using var context = await server.Browser.NewContextAsync();
        var page = await context.NewPageAsync();

        await OpenLevelAsync(page, "01-variables");
        await TypeCodeAsync(page, Level1Solution);
        await RunAsync(page);
        await Expect(page.Locator(".victory")).ToBeInViewportAsync(new() { Timeout = Timeout });
        await page.Keyboard.PressAsync("Escape");

        await Expect(page.Locator(".victory")).ToHaveCountAsync(0, new() { Timeout = Timeout });
        Assert.Equal(Level1Solution, await page.EvaluateAsync<string>("monaco.editor.getEditors()[0].getValue()"));
    }

    [Fact]
    public async Task FailingRun_ShowsErrorInViewportWithoutScrolling()
    {
        await using var context = await server.Browser.NewContextAsync();
        var page = await context.NewPageAsync();

        await OpenLevelAsync(page, "01-variables");
        await TypeCodeAsync(page, "string name = \"Merlin\";\nint health = ;\n");
        await RunAsync(page);

        await Expect(page.Locator(".result-block .result")).ToBeInViewportAsync(new() { Ratio = 1, Timeout = Timeout });
    }

    [Fact]
    public async Task Level1_VictoryDialog_KeyboardNeverReachesPageBehind()
    {
        await using var context = await server.Browser.NewContextAsync();
        var page = await context.NewPageAsync();

        await OpenLevelAsync(page, "01-variables");
        await TypeCodeAsync(page, Level1Solution);
        await RunAsync(page);
        await Expect(page.Locator(".victory button.next")).ToBeFocusedAsync(new() { Timeout = Timeout });

        for (var presses = 0; presses < 4; presses++)
        {
            await page.Keyboard.PressAsync("Shift+Tab");
            Assert.False(await page.EvaluateAsync<bool>("document.querySelector('.page-content').contains(document.activeElement)"));
        }
    }

    [Fact]
    public async Task CompileError_IsUnderlinedInEditor()
    {
        await using var context = await server.Browser.NewContextAsync();
        var page = await context.NewPageAsync();

        await OpenLevelAsync(page, "01-variables");
        await TypeCodeAsync(page, "string name = \"Merlin\";\nint health = ;\n");
        await RunAsync(page);

        await Expect(page.Locator(".monaco-editor .squiggly-error").First).ToBeAttachedAsync(new() { Timeout = Timeout });
        await Expect(page.Locator(".result")).ToContainTextAsync("Linha 2", new() { Timeout = Timeout });

        var markerLines = await page.EvaluateAsync<int[]>(
            "monaco.editor.getModelMarkers({}).map(marker => marker.startLineNumber)");
        Assert.Equal([2], markerLines);

        // The model markers give the line number; this checks the squiggle is really painted on that line:
        // its overlay row (.view-overlays) and the view line holding "int health" share the same top offset.
        var squiggleTop = await page.EvaluateAsync<string>(
            "[...document.querySelectorAll('.view-overlays > div')].find(row => row.querySelector('.squiggly-error')).style.top");
        var statementTop = await page.EvaluateAsync<string>(
            "[...document.querySelectorAll('.view-lines .view-line')].find(line => line.textContent.replace(/\\u00a0/g, ' ').includes('int health')).style.top");
        Assert.Equal(statementTop, squiggleTop);
    }

    [Fact]
    public async Task InfiniteLoop_ShowsTimedOutMessage()
    {
        await using var context = await server.Browser.NewContextAsync();
        var page = await context.NewPageAsync();

        await OpenLevelAsync(page, "01-variables");
        await TypeCodeAsync(page, Level1Solution + "while (true) { }\n");
        await RunAsync(page);

        await Expect(page.Locator(".result")).ToContainTextAsync("O feitiço demora demasiado", new() { Timeout = Timeout });
    }

    [Fact]
    public async Task Reload_KeepsProgress()
    {
        await using var context = await server.Browser.NewContextAsync();
        var page = await context.NewPageAsync();

        await OpenLevelAsync(page, "01-variables");
        await TypeCodeAsync(page, Level1Solution);
        await RunAsync(page);
        await Expect(page.Locator(".victory")).ToBeVisibleAsync(new() { Timeout = Timeout });
        await page.WaitForFunctionAsync(
            "localStorage.getItem('cq.progress')?.includes('01-variables')",
            null,
            new PageWaitForFunctionOptions { Timeout = Timeout });

        await page.GotoAsync(server.BaseUrl);
        await page.ReloadAsync();

        await Expect(page.Locator("a.room-title[href='/level/02-operators']")).ToBeVisibleAsync(new() { Timeout = Timeout });
        await Expect(page.Locator(".room .star.filled")).ToHaveCountAsync(3, new() { Timeout = Timeout });
    }

    [Fact]
    public async Task SwitchToEnglish_PersistsAfterReload()
    {
        await using var context = await server.Browser.NewContextAsync();
        var page = await context.NewPageAsync();

        await page.GotoAsync(server.BaseUrl);
        await Expect(page.Locator("h1")).ToHaveTextAsync("Mapa da masmorra", new() { Timeout = Timeout });
        await page.GetByRole(AriaRole.Button, new() { Name = "EN", Exact = true }).ClickAsync();
        await Expect(page.Locator("h1")).ToHaveTextAsync("Dungeon map", new() { Timeout = Timeout });

        await page.ReloadAsync();

        await Expect(page.Locator("h1")).ToHaveTextAsync("Dungeon map", new() { Timeout = Timeout });
        Assert.Equal("en", await page.EvaluateAsync<string>("localStorage.getItem('cq.language')"));
    }

    [Fact]
    public async Task CorruptedProgress_ShowsWarning()
    {
        await using var context = await server.Browser.NewContextAsync();
        await context.AddInitScriptAsync("localStorage.setItem('cq.progress', '{not valid json')");
        var page = await context.NewPageAsync();

        await page.GotoAsync(server.BaseUrl);

        await Expect(page.Locator(".notice[role=alert]"))
            .ToContainTextAsync("O progresso guardado não pôde ser lido", new() { Timeout = Timeout });
        await Expect(page.Locator(".map .room:not(.locked)")).ToHaveCountAsync(1, new() { Timeout = Timeout });
    }

    [Fact]
    public async Task Grimoire_CopyExample_AppearsInEditor()
    {
        await using var context = await server.Browser.NewContextAsync();
        var page = await context.NewPageAsync();

        await OpenLevelAsync(page, "01-variables");
        await page.EvaluateAsync("monaco.editor.getEditors()[0].setPosition({ lineNumber: 1, column: 8 })");
        await page.Locator(".grimoire-open").ClickAsync();
        await Expect(page.Locator(".grimoire-panel")).ToBeVisibleAsync(new() { Timeout = Timeout });
        await page.Locator(".grimoire-panel .copy").ClickAsync();

        await page.WaitForFunctionAsync(
            "monaco.editor.getEditors()[0].getValue().includes('bool hasKey = false;')",
            null,
            new PageWaitForFunctionOptions { Timeout = Timeout });
        var lines = await page.EvaluateAsync<string[]>(
            "monaco.editor.getEditors()[0].getModel().getLinesContent()");
        Assert.Equal("string title = \"Aprendiz\";", lines[0]);
        Assert.Equal("bool hasKey = false;", lines[3]);
        Assert.Equal("string name = \"Merlin\";", lines[4]);
    }

    [Fact]
    public async Task Editor_TypingDotAfterAList_ShowsListMembers()
    {
        await using var context = await server.Browser.NewContextAsync();
        var page = await context.NewPageAsync();

        await context.AddInitScriptAsync(
            "localStorage.setItem('cq.progress', JSON.stringify({ version: 1, levels: { '09-exceptions': { completed: true, stars: 1 } }, viewedPages: [] }))");
        await OpenLevelAsync(page, "10-lists");
        await TypeCodeAsync(page, "static int Total = new List<int>()");
        await page.Keyboard.TypeAsync(".");

        await Expect(page.Locator(".suggest-widget.visible")).ToBeVisibleAsync(new() { Timeout = Timeout });
        var add = page.Locator(".suggest-widget.visible .monaco-list-row", new() { HasText = "Add" }).First;
        await Expect(add).ToBeVisibleAsync(new() { Timeout = Timeout });
        // A method (kind 5) is drawn with the method icon: the kind survives the trip from the engine to Monaco.
        await Expect(add.Locator(".codicon-symbol-method")).ToBeAttachedAsync(new() { Timeout = Timeout });
    }

    [Fact]
    public async Task Editor_TypingThenRunningAtOnce_StillPasses()
    {
        await using var context = await server.Browser.NewContextAsync();
        var page = await context.NewPageAsync();

        await OpenLevelAsync(page, "01-variables");
        await page.Locator(".monaco-editor .view-lines").ClickAsync();
        await page.Keyboard.PressAsync("Control+A");
        await page.Keyboard.PressAsync("Delete");
        await page.Keyboard.TypeAsync("string name = \"Merlin\";\nint health = 100;\ndouble mana = 50.5;\nbool isAlive = true;\nCon", new() { Delay = 5 });
        await page.Keyboard.PressAsync("Control+Space");
        await Expect(page.Locator(".suggest-widget.visible")).ToBeVisibleAsync(new() { Timeout = Timeout });
        await page.Keyboard.PressAsync("Escape");
        await page.Keyboard.PressAsync("Backspace");
        await page.Keyboard.PressAsync("Backspace");
        await page.Keyboard.PressAsync("Backspace");
        await RunAsync(page);

        await Expect(page.Locator(".victory[role=dialog]")).ToBeVisibleAsync(new() { Timeout = Timeout });
    }

    [Fact]
    public async Task Editor_SuggestionsOpenThenEscapeThenTab_StillIndents()
    {
        await using var context = await server.Browser.NewContextAsync();
        var page = await context.NewPageAsync();

        await OpenLevelAsync(page, "01-variables");
        await page.Locator(".monaco-editor .view-lines").ClickAsync();
        await page.Keyboard.PressAsync("Control+A");
        await page.Keyboard.PressAsync("Delete");
        await page.Keyboard.TypeAsync("Con");
        await page.Keyboard.PressAsync("Control+Space");
        await Expect(page.Locator(".suggest-widget.visible")).ToBeVisibleAsync(new() { Timeout = Timeout });
        await page.Keyboard.PressAsync("Escape");
        await Expect(page.Locator(".suggest-widget.visible")).ToHaveCountAsync(0, new() { Timeout = Timeout });
        await page.Keyboard.PressAsync("Tab");

        await page.WaitForFunctionAsync(
            "() => monaco.editor.getEditors()[0].getValue() === 'Con '",
            null,
            new PageWaitForFunctionOptions { Timeout = Timeout });
        await Expect(page.GetByRole(AriaRole.Textbox, new() { Name = "Editor content" })).ToBeFocusedAsync(new() { Timeout = Timeout });
    }

    [Fact]
    public async Task LevelTabs_HomeAndEnd_MoveSelectionWithoutScrolling()
    {
        await using var context = await server.Browser.NewContextAsync();
        var page = await context.NewPageAsync();
        await page.SetViewportSizeAsync(800, 500);

        await OpenLevelAsync(page, "01-variables");
        var story = page.GetByRole(AriaRole.Tab, new() { Name = "História" });
        var hints = page.GetByRole(AriaRole.Tab, new() { Name = "Dicas" });
        var concept = page.GetByRole(AriaRole.Tab, new() { Name = "Conceito" });

        // Precondition: the page really scrolls, otherwise scrollY == 200 proves nothing.
        Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollHeight - innerHeight > 400"));
        await page.EvaluateAsync("window.scrollTo(0, 200)");
        await story.FocusAsync();

        await page.Keyboard.PressAsync("End");
        await Expect(hints).ToHaveAttributeAsync("aria-selected", "true", new() { Timeout = Timeout });
        await Expect(hints).ToBeFocusedAsync(new() { Timeout = Timeout });
        Assert.Equal(200, await page.EvaluateAsync<int>("Math.round(window.scrollY)"));

        await page.Keyboard.PressAsync("Home");
        await Expect(story).ToHaveAttributeAsync("aria-selected", "true", new() { Timeout = Timeout });
        await Expect(story).ToBeFocusedAsync(new() { Timeout = Timeout });
        Assert.Equal(200, await page.EvaluateAsync<int>("Math.round(window.scrollY)"));

        await page.Keyboard.PressAsync("ArrowRight");
        await Expect(concept).ToHaveAttributeAsync("aria-selected", "true", new() { Timeout = Timeout });
        await Expect(concept).ToBeFocusedAsync(new() { Timeout = Timeout });
        Assert.Equal(200, await page.EvaluateAsync<int>("Math.round(window.scrollY)"));
    }

    [Fact]
    public async Task Editor_EscapeThenTab_MovesFocusToRunButton()
    {
        await using var context = await server.Browser.NewContextAsync();
        var page = await context.NewPageAsync();

        await OpenLevelAsync(page, "01-variables");
        await page.Locator(".monaco-editor .view-lines").ClickAsync();
        await page.Keyboard.PressAsync("Escape");
        await page.Keyboard.PressAsync("Tab");

        await Expect(page.GetByRole(AriaRole.Button, new() { Name = "Lançar feitiço" })).ToBeFocusedAsync(new() { Timeout = Timeout });
    }

    [Fact]
    public async Task Editor_TabAlone_Indents()
    {
        await using var context = await server.Browser.NewContextAsync();
        var page = await context.NewPageAsync();

        await OpenLevelAsync(page, "01-variables");
        var editor = page.GetByRole(AriaRole.Textbox, new() { Name = "Editor content" });
        await page.Locator(".monaco-editor .view-lines").ClickAsync();
        await page.Keyboard.PressAsync("Control+A");
        await page.Keyboard.PressAsync("Delete");
        await page.Keyboard.PressAsync("Tab");

        await page.WaitForFunctionAsync(
            "() => monaco.editor.getEditors()[0].getValue() === '    '",
            null,
            new PageWaitForFunctionOptions { Timeout = Timeout });
        await Expect(editor).ToBeFocusedAsync(new() { Timeout = Timeout });
    }

    [Fact]
    public async Task Editor_LeaveHint_IsVisibleAndDescribesTheTextarea()
    {
        await using var context = await server.Browser.NewContextAsync();
        var page = await context.NewPageAsync();

        await OpenLevelAsync(page, "01-variables");

        var hint = page.Locator("p.code-editor-hint");
        await Expect(hint).ToBeVisibleAsync(new() { Timeout = Timeout });
        await Expect(hint).ToBeInViewportAsync(new() { Timeout = Timeout });
        var hintId = await hint.GetAttributeAsync("id");
        await Expect(page.GetByRole(AriaRole.Textbox, new() { Name = "Editor content" }))
            .ToHaveAttributeAsync("aria-describedby", hintId!, new() { Timeout = Timeout });
    }

    [Fact]
    public async Task Editor_EscapeThenShiftTab_MovesFocusToPreviousElement()
    {
        await using var context = await server.Browser.NewContextAsync();
        var page = await context.NewPageAsync();

        await OpenLevelAsync(page, "01-variables");
        await page.Locator(".monaco-editor .view-lines").ClickAsync();
        await page.Keyboard.PressAsync("Escape");
        await page.Keyboard.PressAsync("Shift+Tab");

        var movedBefore = await page.EvaluateAsync<bool>(
            """
            () => {
                const active = document.activeElement;
                const editor = document.querySelector('.monaco-editor');
                return active !== document.body && !editor.contains(active) && !!(editor.compareDocumentPosition(active) & Node.DOCUMENT_POSITION_PRECEDING);
            }
            """);
        Assert.True(movedBefore);
    }

    [Fact]
    public async Task Editor_EscapeThenLetterThenTab_Indents()
    {
        await using var context = await server.Browser.NewContextAsync();
        var page = await context.NewPageAsync();

        await OpenLevelAsync(page, "01-variables");
        await page.Locator(".monaco-editor .view-lines").ClickAsync();
        await page.Keyboard.PressAsync("Control+A");
        await page.Keyboard.PressAsync("Delete");
        await page.Keyboard.PressAsync("Escape");
        await page.Keyboard.PressAsync("a");
        await page.Keyboard.PressAsync("Tab");

        await page.WaitForFunctionAsync(
            "() => monaco.editor.getEditors()[0].getValue() === 'a   '",
            null,
            new PageWaitForFunctionOptions { Timeout = Timeout });
        await Expect(page.GetByRole(AriaRole.Textbox, new() { Name = "Editor content" })).ToBeFocusedAsync(new() { Timeout = Timeout });
    }

    [Fact]
    public async Task Editor_FindThenEscapeThenTab_StillIndents()
    {
        await using var context = await server.Browser.NewContextAsync();
        var page = await context.NewPageAsync();

        await OpenLevelAsync(page, "01-variables");
        await page.Locator(".monaco-editor .view-lines").ClickAsync();
        await page.Keyboard.PressAsync("Control+A");
        await page.Keyboard.PressAsync("Delete");
        await page.Keyboard.PressAsync("Control+F");
        await Expect(page.Locator(".monaco-editor .find-widget.visible")).ToBeVisibleAsync(new() { Timeout = Timeout });
        await page.Keyboard.PressAsync("Escape");
        await Expect(page.Locator(".monaco-editor .find-widget.visible")).ToHaveCountAsync(0, new() { Timeout = Timeout });
        await page.Keyboard.PressAsync("Tab");

        await page.WaitForFunctionAsync(
            "() => monaco.editor.getEditors()[0].getValue() === '    '",
            null,
            new PageWaitForFunctionOptions { Timeout = Timeout });
        await Expect(page.GetByRole(AriaRole.Textbox, new() { Name = "Editor content" })).ToBeFocusedAsync(new() { Timeout = Timeout });
    }


    [Fact]
    public async Task Sound_MutedChoiceSurvivesReload()
    {
        await using var context = await server.Browser.NewContextAsync();
        var page = await context.NewPageAsync();

        await page.GotoAsync(server.BaseUrl);
        var toggle = page.Locator("button.sound-toggle");
        await Expect(toggle).ToHaveAttributeAsync("aria-label", "Som desligado", new() { Timeout = Timeout });
        await Expect(toggle).ToHaveAttributeAsync("aria-pressed", "false");
        await toggle.ClickAsync();
        await Expect(toggle).ToHaveAttributeAsync("aria-label", "Som desligado", new() { Timeout = Timeout });
        await Expect(toggle).ToHaveAttributeAsync("aria-pressed", "true");

        await page.ReloadAsync();

        await Expect(page.Locator("button.sound-toggle")).ToHaveAttributeAsync("aria-label", "Som desligado", new() { Timeout = Timeout });
        await Expect(page.Locator("button.sound-toggle")).ToHaveAttributeAsync("aria-pressed", "true");
    }

    [Fact]
    public async Task Sound_NothingStartsBeforeAGesture()
    {
        await using var context = await server.Browser.NewContextAsync();
        var page = await context.NewPageAsync();
        await page.AddInitScriptAsync(
            """
            window.__audioContexts = 0;
            const node = () => ({ connect: target => target, start() {}, stop() {}, frequency: { setValueAtTime() {} }, gain: { setValueAtTime() {}, exponentialRampToValueAtTime() {} } });
            window.AudioContext = class {
                constructor() { window.__audioContexts++; this.state = "running"; this.currentTime = 0; this.destination = {}; }
                createOscillator() { return node(); }
                createGain() { return node(); }
                resume() { return Promise.resolve(); }
            };
            """);

        await OpenLevelAsync(page, "01-variables");
        await page.WaitForTimeoutAsync(500);

        Assert.Equal(0, await page.EvaluateAsync<int>("window.__audioContexts"));

        await page.Locator("h1").ClickAsync();
        await page.WaitForFunctionAsync("() => window.__audioContexts === 1", null, new PageWaitForFunctionOptions { Timeout = Timeout });

        await TypeCodeAsync(page, Level1Solution);
        await RunAsync(page);
        await Expect(page.Locator(".victory")).ToBeInViewportAsync(new() { Timeout = Timeout });

        Assert.Equal(1, await page.EvaluateAsync<int>("window.__audioContexts"));
    }

    [Fact]
    public async Task Sound_TouchTapsCreateAndResumeTheContext_UntilItIsRunning()
    {
        await using var context = await server.Browser.NewContextAsync(new() { HasTouch = true });
        var page = await context.NewPageAsync();
        // Like iOS Safari: the context starts suspended and only a later gesture gets it running.
        await page.AddInitScriptAsync(
            """
            window.__audio = { created: 0, resumes: 0, instance: null };
            window.AudioContext = class {
                constructor() { window.__audio.created++; window.__audio.instance = this; this.state = "suspended"; this.currentTime = 0; this.destination = {}; }
                resume() { window.__audio.resumes++; if (window.__audio.resumes > 3) { this.state = "running"; } return Promise.resolve(); }
                createOscillator() { return { connect: t => t, start() {}, stop() {}, frequency: { setValueAtTime() {} } }; }
                createGain() { return { connect: t => t, gain: { setValueAtTime() {}, exponentialRampToValueAtTime() {} } }; }
            };
            """);
        await OpenLevelAsync(page, "01-variables");
        var state = () => page.EvaluateAsync<string>("() => JSON.stringify({ created: __audio.created, resumes: __audio.resumes, state: __audio.instance?.state ?? null })");
        Assert.Equal("{\"created\":0,\"resumes\":0,\"state\":null}", await state());

        await page.Locator("h1").TapAsync();
        await page.WaitForFunctionAsync("() => __audio.created === 1 && __audio.resumes >= 1", null, new PageWaitForFunctionOptions { Timeout = Timeout });
        Assert.Contains("\"state\":\"suspended\"", await state());

        await page.Locator("h1").TapAsync();
        await page.WaitForFunctionAsync("() => __audio.instance.state === 'running'", null, new PageWaitForFunctionOptions { Timeout = Timeout });
        var settled = await state();

        await page.Locator("h1").TapAsync();
        await page.WaitForTimeoutAsync(300);
        Assert.Equal(settled, await state());
        Assert.Contains("\"created\":1", settled);
    }

    private async Task OpenLevelAsync(IPage page, string levelId)
    {
        await page.GotoAsync($"{server.BaseUrl}/level/{levelId}");
        await Expect(page.Locator(".monaco-editor").First).ToBeVisibleAsync(new() { Timeout = Timeout });
        // A web-font swap after the result is focused would shift the layout; wait for fonts first.
        await page.EvaluateAsync("document.fonts.ready.then(() => true)");
    }

    // Monaco auto-closes brackets and quotes, so typing key by key corrupts the code; inserting the text
    // in one go bypasses that. The model value is read back to make sure the editor really holds the code.
    private static async Task TypeCodeAsync(IPage page, string code)
    {
        await page.Locator(".monaco-editor .view-lines").ClickAsync();
        await page.Keyboard.PressAsync("Control+A");
        await page.Keyboard.InsertTextAsync(code);
        await page.WaitForFunctionAsync(
            "expected => monaco.editor.getEditors()[0].getValue() === expected",
            code,
            new PageWaitForFunctionOptions { Timeout = Timeout });
    }

    private static Task RunAsync(IPage page) => page.Locator("button.run").ClickAsync();

    // The Development host probes a hot-reload settings file that does not exist; unrelated to the game.
    private static bool IsHotReloadProbe(string? location) => location?.Contains(HotReloadProbePath) == true;

    private static BrowserWatch CollectBrowserProblems(IBrowserContext context, IPage page)
    {
        var watch = new BrowserWatch();
        page.Console += (_, message) =>
        {
            var failure = message.Type == "error"
                || (message.Type == "warning" && message.Text.Contains("worker", StringComparison.OrdinalIgnoreCase));
            if (failure && !IsHotReloadProbe(message.Location))
            {
                watch.Problems.Add($"console {message.Type}: {message.Text}");
            }
        };
        page.PageError += (_, error) => watch.Problems.Add($"page error: {error}");
        page.RequestFailed += (_, request) => watch.Problems.Add($"request failed: {request.Url}");
        context.Response += (_, response) =>
        {
            if (response.Status >= 400 && !response.Url.Contains(HotReloadProbePath))
            {
                watch.Problems.Add($"HTTP {response.Status}: {response.Url}");
            }

            if (response.Status == 200 && response.Url.Contains("workerMain.js"))
            {
                watch.WorkerLoadedSource.TrySetResult();
            }
        };
        return watch;
    }

    private sealed class BrowserWatch
    {
        public List<string> Problems { get; } = [];

        public TaskCompletionSource WorkerLoadedSource { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task WorkerLoaded => WorkerLoadedSource.Task;
    }
}
