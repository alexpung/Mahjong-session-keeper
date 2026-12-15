using System.Text.Json;
using Microsoft.JSInterop;

namespace MahjongSessionKeeper.App.Services;

/// <summary>
/// The signed-in Google account. The API's token is kept in the browser's local storage so a
/// reload (or the next game night) doesn't need a new sign-in until it expires.
/// </summary>
public sealed class Account(ApiOptions options, IJSRuntime js, IServiceProvider services)
{
    private const string StorageKey = "msk.account";

    private sealed record Saved(string Token, DateTimeOffset ExpiresAt, string Email, string Name);

    private Saved? saved;
    private bool initialized;

    public bool IsConfigured => options.IsConfigured;
    public bool IsSignedIn => saved is not null;
    public string? Token => saved?.Token;
    public string? Email => saved?.Email;
    public string? Name => saved?.Name;

    /// <summary>Why the account was last signed out, if it wasn't the user's choice.</summary>
    public string? Notice { get; private set; }

    public event Action? Changed;

    private ApiClient Api => services.GetRequiredService<ApiClient>();

    /// <summary>Loads the saved sign-in, then checks it with the server in the background.</summary>
    public async Task InitializeAsync()
    {
        if (initialized || !IsConfigured) return;
        initialized = true;
        try
        {
            var json = await js.InvokeAsync<string?>("localStorage.getItem", StorageKey);
            var loaded = json is null ? null : JsonSerializer.Deserialize<Saved>(json);
            if (loaded is not null && loaded.ExpiresAt > DateTimeOffset.UtcNow.AddMinutes(5)) saved = loaded;
            else if (loaded is not null) await js.InvokeVoidAsync("localStorage.removeItem", StorageKey);
        }
        catch (JsonException)
        {
            await js.InvokeVoidAsync("localStorage.removeItem", StorageKey);
        }

        if (saved is not null)
        {
            Changed?.Invoke();
            _ = CheckAsync();
        }
    }

    private async Task CheckAsync()
    {
        try
        {
            await Api.MeAsync();
        }
        catch (ApiException e) when (e.Status == System.Net.HttpStatusCode.Forbidden)
        {
            await SignOutAsync(e.Message);
        }
        catch (ApiException)
        {
            // Offline or the server is waking up: keep the sign-in, calls will retry.
        }
    }

    /// <summary>Signs in with a credential from the Google button. Returns an error to show, or null.</summary>
    public async Task<string?> SignInAsync(string googleCredential)
    {
        try
        {
            var (token, expiresAt) = await Api.SignInAsync(googleCredential);
            saved = new Saved(token, expiresAt, "", "");
            var (email, name) = await Api.MeAsync();
            saved = saved with { Email = email, Name = name };
            Notice = null;
            await js.InvokeVoidAsync("localStorage.setItem", StorageKey, JsonSerializer.Serialize(saved));
            Changed?.Invoke();
            return null;
        }
        catch (ApiException e)
        {
            saved = null;
            return e.Message;
        }
    }

    public async Task SignOutAsync(string? notice = null)
    {
        var wasSignedIn = saved is not null;
        saved = null;
        Notice = notice;
        await js.InvokeVoidAsync("localStorage.removeItem", StorageKey);
        if (wasSignedIn) Changed?.Invoke();
    }
}
