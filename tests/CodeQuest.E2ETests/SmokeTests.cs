using Microsoft.Playwright;

namespace CodeQuest.E2ETests;

[Collection(GameServerCollection.Name)]
public class SmokeTests(GameServerFixture server)
{
    [Fact]
    public async Task HomePage_Loads()
    {
        await using var context = await server.Browser.NewContextAsync();
        var page = await context.NewPageAsync();

        var response = await page.GotoAsync(server.BaseUrl);

        Assert.NotNull(response);
        Assert.Equal(200, response.Status);
        Assert.False(string.IsNullOrWhiteSpace(await page.TitleAsync()));
    }

    [Fact]
    public async Task HomePage_LoadsEveryResourceWithoutErrors()
    {
        await using var context = await server.Browser.NewContextAsync();
        var page = await context.NewPageAsync();
        // The SDK's Debug-only hot reload probe (/_framework/dotnet-browser-tools/) answers 404 outside `dotnet watch`; it is not the game's.
        var failed = new List<string>();
        page.Response += (_, response) =>
        {
            if (response.Status >= 400 && !response.Url.Contains("/_framework/dotnet-browser-tools/"))
            {
                failed.Add($"{response.Status} {response.Url}");
            }
        };

        await page.GotoAsync(server.BaseUrl, new PageGotoOptions { WaitUntil = WaitUntilState.Load });
        await page.WaitForSelectorAsync(".next-world");
        await page.WaitForTimeoutAsync(1000);

        Assert.True(failed.Count == 0, string.Join(" | ", failed));
        Assert.True(await page.EvaluateAsync<bool>("async () => (await fetch(document.querySelector('link[rel=icon]').href)).ok"));
    }

    [Fact]
    public async Task LevelPage_LoadsTheEditorFromTheGameItself()
    {
        await using var context = await server.Browser.NewContextAsync();
        var page = await context.NewPageAsync();
        var ownHost = new Uri(server.BaseUrl).Authority;
        // Google Fonts (App.razor) is cosmetic and falls back to system fonts offline; it is not part of the editor.
        string[] fontHosts = ["fonts.googleapis.com", "fonts.gstatic.com"];
        var foreign = new List<string>();
        var failedLib = new List<string>();
        page.Response += (_, response) =>
        {
            if (response.Status >= 400 && response.Url.Contains("/lib/"))
            {
                failedLib.Add($"{response.Status} {response.Url}");
            }
        };
        page.WebSocket += (_, socket) =>
        {
            if (new Uri(socket.Url).Authority != ownHost)
            {
                foreign.Add(socket.Url);
            }
        };
        page.Request += (_, request) =>
        {
            var uri = new Uri(request.Url);
            if (uri.Scheme is "http" or "https" or "ws" or "wss" && uri.Authority != ownHost && !fontHosts.Contains(uri.Host))
            {
                foreign.Add(request.Url);
            }
        };

        await page.GotoAsync($"{server.BaseUrl}/level/01-variables");
        await page.GetByRole(AriaRole.Textbox, new() { Name = "Editor content" }).WaitForAsync(new() { Timeout = 30000 });
        await page.WaitForTimeoutAsync(1000);

        Assert.True(foreign.Count == 0, string.Join(" | ", foreign));
        Assert.True(failedLib.Count == 0, string.Join(" | ", failedLib));
    }
}
