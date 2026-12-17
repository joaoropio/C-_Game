using CodeQuest.Core.Running;
using CodeQuest.Engine;

namespace CodeQuest.Web.Services;

public static class CodeRunnerServices
{
    // One RoslynCodeRunner (and so one pool of runner processes), seen as the runner of spells and as the completer of the editor.
    public static IServiceCollection AddCodeRunner(this IServiceCollection services)
    {
        services.AddSingleton<RoslynCodeRunner>();
        services.AddSingleton<ICodeRunner>(provider => provider.GetRequiredService<RoslynCodeRunner>());
        services.AddSingleton<ICodeCompleter>(provider => provider.GetRequiredService<RoslynCodeRunner>());
        return services;
    }
}
