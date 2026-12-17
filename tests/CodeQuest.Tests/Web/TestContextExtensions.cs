using Bunit;
using CodeQuest.Web.Services;
using Microsoft.Extensions.DependencyInjection;

namespace CodeQuest.Tests.Web;

internal static class TestContextExtensions
{
    public const string LanguageKey = "cq.language";
    public const string ProgressKey = "cq.progress";
    public const string SoundKey = "cq.sound";
    public const string SetItem = "localStorage.setItem";

    public static void AddGameServices(this BunitContext context, string? savedLanguage = null, string? savedProgress = null)
    {
        context.AddGameServicesWithoutStorage();
        context.SetupStorage(savedLanguage, savedProgress);
    }

    // Returns the sound module so a test can inspect what was played; the only registration of ./sound.js.
    public static BunitJSModuleInterop AddGameServicesWithoutStorage(this BunitContext context)
    {
        context.Services.AddSingleton(LoadContent());
        context.Services.AddCodeRunner();
        context.Services.AddScoped<UiText>();
        context.Services.AddScoped<SoundSettings>();
        var sound = context.JSInterop.SetupModule("./sound.js");
        sound.SetupVoid("play", _ => true).SetVoidResult();
        context.Services.AddScoped<ProgressStore>();
        return sound;
    }

    public static GameContent LoadContent() => new(Path.Combine(AppContext.BaseDirectory, "content"));

    public static void SetupStorage(this BunitContext context, string? savedLanguage, string? savedProgress, string? savedSound = null)
    {
        context.JSInterop.Setup<string?>("localStorage.getItem", LanguageKey).SetResult(savedLanguage);
        context.JSInterop.Setup<string?>("localStorage.getItem", ProgressKey).SetResult(savedProgress);
        context.JSInterop.Setup<string?>("localStorage.getItem", SoundKey).SetResult(savedSound);
        context.JSInterop.SetupVoid(SetItem, _ => true).SetVoidResult();
    }

    public static string LastSavedValue(this BunitContext context, string key) =>
        context.JSInterop.Invocations[SetItem]
            .Last(invocation => (string?)invocation.Arguments[0] == key)
            .Arguments[1]!.ToString()!;
}

