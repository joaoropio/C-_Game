using Microsoft.JSInterop;

namespace CodeQuest.Web.Services;

public sealed class SoundSettings(IJSRuntime js)
{
    private const string StorageKey = "cq.sound";
    private const string ModulePath = "./sound.js";

    private Task<IJSObjectReference>? moduleTask;

    public bool Enabled { get; private set; } = true;

    public event Action? Changed;

    public async Task LoadAsync()
    {
        try
        {
            var saved = await js.InvokeAsync<string?>("localStorage.getItem", StorageKey);
            Enabled = saved != "off";
            Changed?.Invoke();
            // Imported now, not on the first sound, so its gesture listener exists before the player acts.
            await ModuleAsync();
        }
        catch (Exception exception) when (exception is JSException or JSDisconnectedException or OperationCanceledException)
        {
        }
    }

    public async Task SetAsync(bool enabled)
    {
        Enabled = enabled;
        Changed?.Invoke();
        try
        {
            await js.InvokeVoidAsync("localStorage.setItem", StorageKey, enabled ? "on" : "off");
        }
        catch (Exception exception) when (exception is JSException or JSDisconnectedException or OperationCanceledException)
        {
        }
    }

    // The module reference lives and dies with the circuit, so it needs no disposal.
    // Sound is decoration: a missing AudioContext, a failed import or a closed circuit must never reach the page.
    public async Task PlayAsync(string name)
    {
        if (!Enabled)
        {
            return;
        }

        try
        {
            if (await ModuleAsync() is { } loaded)
            {
                await loaded.InvokeVoidAsync("play", name);
            }
        }
        catch (Exception exception) when (exception is JSException or JSDisconnectedException or OperationCanceledException)
        {
        }
    }

    // One import shared by overlapping callers; a failed import is forgotten so a later call may retry.
    private async Task<IJSObjectReference?> ModuleAsync()
    {
        try
        {
            moduleTask ??= js.InvokeAsync<IJSObjectReference>("import", ModulePath).AsTask();
            return await moduleTask;
        }
        catch (Exception exception) when (exception is JSException or JSDisconnectedException or OperationCanceledException)
        {
            moduleTask = null;
            return null;
        }
    }
}
