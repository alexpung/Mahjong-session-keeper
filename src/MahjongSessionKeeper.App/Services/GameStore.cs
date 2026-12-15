using System.Text.Json;
using MahjongSessionKeeper.Domain.Sessions;
using Microsoft.JSInterop;

namespace MahjongSessionKeeper.App.Services;

/// <summary>Whether a game also has a copy in the cloud.</summary>
public enum CloudCopy
{
    /// <summary>Not saved there (no score server, or not saved yet).</summary>
    None,
    Saved,
    /// <summary>The keeper removed it from the cloud: it is only on this phone.</summary>
    Removed,
}

/// <summary>A game kept on this phone.</summary>
public sealed record LocalGame(SessionSnapshot Snapshot, DateTimeOffset SavedAt, CloudCopy Cloud = CloudCopy.None, DateTimeOffset? CloudUntil = null)
{
    public Guid Id => Snapshot.Id;
}

/// <summary>
/// Every game played on this phone, in the browser's local storage, saved after each change: a reload, a closed
/// tab or no signal loses nothing. Kept on the phone only; the cloud copy is <see cref="SessionSync"/>'s.
/// Safari can clear a site's storage after 7 days without a visit, unless the site is on the Home Screen.
/// </summary>
public sealed class GameStore
{
    private const string StorageKey = "msk.games";
    public const int MaxGames = 60;

    private readonly IJSRuntime js;
    private readonly SessionState sessions;
    private List<LocalGame> games = [];
    private bool loaded;

    public GameStore(IJSRuntime js, SessionState sessions)
    {
        this.js = js;
        this.sessions = sessions;
        sessions.Changed += () => _ = SaveCurrentAsync();
    }

    public event Action? Changed;

    /// <summary>Newest first.</summary>
    public IReadOnlyList<LocalGame> All => games;

    public LocalGame? Get(Guid id) => games.FirstOrDefault(g => g.Id == id);

    public async Task InitializeAsync()
    {
        if (loaded) return;
        loaded = true;
        try
        {
            var json = await js.InvokeAsync<string?>("localStorage.getItem", StorageKey);
            if (json is not null) games = JsonSerializer.Deserialize<List<LocalGame>>(json, SessionSnapshot.JsonOptions) ?? [];
            // Ask the browser not to clear this site's storage when space runs low (best effort).
            await js.InvokeAsync<bool>("navigator.storage.persist");
        }
        catch (Exception e) when (e is JSException or JsonException) { }
        games = [.. games.OrderByDescending(g => g.SavedAt)];
    }

    private Task SaveCurrentAsync() => sessions.Current is { } current ? SaveAsync(current) : Task.CompletedTask;

    public Task SaveAsync(GameSession session)
    {
        var snapshot = SessionSnapshot.From(session);
        var old = Get(session.Id);
        return PutAsync(new LocalGame(snapshot, DateTimeOffset.UtcNow, old?.Cloud ?? CloudCopy.None, old?.CloudUntil));
    }

    /// <summary>Notes where the game's cloud copy stands.</summary>
    public Task SetCloudAsync(Guid id, CloudCopy cloud, DateTimeOffset? until) =>
        Get(id) is { } game && (game.Cloud != cloud || game.CloudUntil != until)
            ? PutAsync(game with { Cloud = cloud, CloudUntil = cloud == CloudCopy.Saved ? until : null })
            : Task.CompletedTask;

    public async Task RemoveAsync(Guid id)
    {
        games.RemoveAll(g => g.Id == id);
        await WriteAsync();
    }

    private async Task PutAsync(LocalGame game)
    {
        games.RemoveAll(g => g.Id == game.Id);
        games.Insert(0, game);
        // Room for a season of games; the oldest finished ones go first.
        while (games.Count > MaxGames)
        {
            var oldest = games.LastOrDefault(g => g.Snapshot.ToSession().IsOver) ?? games[^1];
            games.Remove(oldest);
        }
        await WriteAsync();
    }

    private async Task WriteAsync()
    {
        try
        {
            await js.InvokeVoidAsync("localStorage.setItem", StorageKey, JsonSerializer.Serialize(games, SessionSnapshot.JsonOptions));
        }
        catch (JSException) { } // storage full or blocked: the game is still in memory and in the cloud
        Changed?.Invoke();
    }
}
