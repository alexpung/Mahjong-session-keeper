using Microsoft.JSInterop;

namespace MahjongSessionKeeper.App.Services;

/// <summary>
/// The seat the scorekeeper plays in, when they play too. Their own riichi button then needs no confirming,
/// unlike everyone else's. While the game is shared, the seat is also claimed on the server (with this phone's
/// guest key), so no one can take it from the guest page. Kept in local storage for the current game.
/// </summary>
public sealed class KeeperSeat(SessionState sessions, SessionSync sync, Account account, ApiClient api, IJSRuntime js)
{
    private const string StorageKey = "msk.keeperSeat";

    private Guid? gameId;
    private int? seat;
    private bool loaded;

    public event Action? Changed;

    /// <summary>The keeper's seat in the current game, or null when they only keep score.</summary>
    public int? Seat => gameId is { } id && id == sessions.Current?.Id ? seat : null;

    public async Task LoadAsync()
    {
        if (loaded) return;
        loaded = true;
        try
        {
            var saved = await js.InvokeAsync<string?>("localStorage.getItem", StorageKey);
            if (saved?.Split(':') is [var id, var s] && Guid.TryParse(id, out var g) && int.TryParse(s, out var n))
            {
                gameId = g;
                seat = n;
                Changed?.Invoke();
            }
        }
        catch (JSException) { }
    }

    /// <summary>Takes a seat, or none. Returns an error to show, or null.</summary>
    public async Task<string?> SetAsync(int? value)
    {
        if (sessions.Current is not { } current) return null;
        if (sync.ShareCode is { } code && account.IsConfigured)
        {
            try
            {
                await api.ClaimSeatAsync(code, value, await account.GuestKeyAsync());
            }
            catch (ApiException e)
            {
                return e.Message;
            }
        }
        gameId = current.Id;
        seat = value;
        Changed?.Invoke();
        try
        {
            if (value is { } n) await js.InvokeVoidAsync("localStorage.setItem", StorageKey, $"{current.Id}:{n}");
            else await js.InvokeVoidAsync("localStorage.removeItem", StorageKey);
        }
        catch (JSException) { }
        return null;
    }
}
