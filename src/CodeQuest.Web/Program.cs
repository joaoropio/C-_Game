using CodeQuest.Core.Running;
using CodeQuest.Engine;
using CodeQuest.Web.Components;
using CodeQuest.Web.Services;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();
builder.Services.AddSingleton(new GameContent(Path.Combine(AppContext.BaseDirectory, "content")));
builder.Services.AddSingleton<RoslynCodeRunner>();
builder.Services.AddSingleton<ICodeRunner>(services => services.GetRequiredService<RoslynCodeRunner>());
builder.Services.AddSingleton<ICodeCompleter>(services => services.GetRequiredService<RoslynCodeRunner>());
builder.Services.AddScoped<UiText>();
builder.Services.AddScoped<ProgressStore>();

var app = builder.Build();
app.Services.GetRequiredService<RoslynCodeRunner>().WarmUp();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    app.UseHsts();
}

app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.UseHttpsRedirection();
app.UseAntiforgery();

app.MapStaticAssets();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Run();

public partial class Program { }
