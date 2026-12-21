using Microsoft.JSInterop;

namespace MahjongSessionKeeper.App.Services;

/// <summary>
/// This phone's keeper key (<see cref="KeeperKey"/>), kept in local storage. There is no sign-in: the key is
/// made the first time the app runs, and typing it in on another phone shows the same games there.
/// </summary>
public sealed class Account(ApiOptions options, IJSRuntime js)
{
    private const string StorageKey = "msk.key";
    private const string OldSignIn = "msk.account"; // the Google sign-in this replaced

    public bool IsConfigured => options.IsConfigured;

    /// <summary>The key, normalized; null until loaded, or when there is no score server.</summary>
    public string? Key { get; private set; }

    public string? DisplayKey => Key is null ? null : KeeperKey.Display(Key);

    public event Action? Changed;

    public async Task InitializeAsync()
    {
        if (!IsConfigured || Key is not null) return;
        try
        {
            await js.InvokeVoidAsync("localStorage.removeItem", OldSignIn);
            Key = KeeperKey.Normalize(await js.InvokeAsync<string?>("localStorage.getItem", StorageKey));
            if (Key is null)
            {
                Key = KeeperKey.New();
                await js.InvokeVoidAsync("localStorage.setItem", StorageKey, Key);
            }
        }
        catch (JSException)
        {
            Key ??= KeeperKey.New(); // storage blocked (private browsing): a key for this visit only
        }
        await GuestKeyAsync();
        Changed?.Invoke();
    }

    /// <summary>Switches to a key from another phone. Returns an error to show, or null.</summary>
    public async Task<string?> UseKeyAsync(string typed)
    {
        if (KeeperKey.Normalize(typed) is not { } key) return "That isn't a key: it has 24 letters and digits.";
        Key = key;
        try
        {
            await js.InvokeVoidAsync("localStorage.setItem", StorageKey, Key);
        }
        catch (JSException) { }
        Changed?.Invoke();
        return null;
    }

    private const string GuestStorageKey = "msk.guest";

    /// <summary>
    /// This phone's guest key: proves which seat it claimed at a table it watches. Separate from the keeper key,
    /// so a seat claim never shows the keeper key to the server for someone else's game.
    /// </summary>
    public string? GuestKey { get; private set; }

    public async Task<string> GuestKeyAsync()
    {
        if (GuestKey is not null) return GuestKey;
        try
        {
            GuestKey = KeeperKey.Normalize(await js.InvokeAsync<string?>("localStorage.getItem", GuestStorageKey));
            if (GuestKey is null)
            {
                GuestKey = KeeperKey.New();
                await js.InvokeVoidAsync("localStorage.setItem", GuestStorageKey, GuestKey);
            }
        }
        catch (JSException)
        {
            GuestKey ??= KeeperKey.New();
        }
        return GuestKey;
    }
}
