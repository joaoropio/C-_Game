using Bunit;
using CodeQuest.Core;
using CodeQuest.Web.Components;
using CodeQuest.Web.Services;
using Microsoft.Extensions.DependencyInjection;

namespace CodeQuest.Tests.Web;

public sealed class SoundToggleTests : BunitContext
{
    [Fact]
    public async Task SoundToggle_TogglesAndPersists()
    {
        this.AddGameServices();
        var cut = Render<SoundToggle>();
        var button = cut.Find("button");
        Assert.Equal("false", button.GetAttribute("aria-pressed"));
        Assert.Equal("Som desligado", button.GetAttribute("aria-label"));

        await button.ClickAsync(new());

        Assert.Equal("off", this.LastSavedValue(TestContextExtensions.SoundKey));
        Assert.Equal("true", cut.Find("button").GetAttribute("aria-pressed"));
        Assert.Equal("Som desligado", cut.Find("button").GetAttribute("aria-label"));

        await cut.Find("button").ClickAsync(new());

        Assert.Equal("on", this.LastSavedValue(TestContextExtensions.SoundKey));
        Assert.Equal("false", cut.Find("button").GetAttribute("aria-pressed"));
    }

    [Fact]
    public async Task SoundToggle_LabelFollowsLanguage()
    {
        this.AddGameServices();
        var cut = Render<SoundToggle>();

        await cut.InvokeAsync(() => Services.GetRequiredService<UiText>().SetLanguageAsync(Language.En));
        Assert.Equal("Sound off", cut.Find("button").GetAttribute("aria-label"));

        await cut.Find("button").ClickAsync(new());
        Assert.Equal("Sound off", cut.Find("button").GetAttribute("aria-label"));
    }

    [Fact]
    public async Task SoundSettings_Load_ReadsSavedChoice()
    {
        this.AddGameServicesWithoutStorage();
        this.SetupStorage(null, null, savedSound: "off");
        var sound = Services.GetRequiredService<SoundSettings>();

        await sound.LoadAsync();

        Assert.False(sound.Enabled);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("on")]
    [InlineData("garbage")]
    public async Task SoundSettings_Load_AnythingButOff_IsOn(string? saved)
    {
        this.AddGameServicesWithoutStorage();
        this.SetupStorage(null, null, savedSound: saved);
        var sound = Services.GetRequiredService<SoundSettings>();

        await sound.LoadAsync();

        Assert.True(sound.Enabled);
    }
}
