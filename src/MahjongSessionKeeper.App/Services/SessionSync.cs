using MahjongSessionKeeper.Domain.Sessions;
using Microsoft.JSInterop;

namespace MahjongSessionKeeper.App.Services;

public enum SyncStatus
{
    /// <summary>No score server for this site: the game lives only on this phone.</summary>
    Off,
    Saving,
    Saved,
    /// <summary>Couldn't save; retrying while the problem looks temporary.</summary>
    Failed,
}

/// <summary>
/// Sends the game to the server after every change, under this phone's keeper key, so it is kept in the cloud
/// (for 14 days after the last change) and any display or phone following it updates. Saves happen one at a
/// time and always send the latest state.
/// </summary>
public sealed class SessionSync
{
    private static readonly TimeSpan[] RetryDelays = [TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(30)];

    private readonly SessionState sessions;
    private readonly Account account;
    private readonly ApiClient api;
    private readonly GameStore store;
    private readonly IJSRuntime js;
    private readonly Wake again = new();
    private bool watchingSight;
    private SessionSnapshot? pending;
    private bool running;
    private Guid? inFlight;
    /// <summary>Games taken out of the cloud: not saved again until they are played on.</summary>
    private readonly HashSet<Guid> removed = [];

    public SessionSync(SessionState sessions, Account account, ApiClient api, GameStore store, IJSRuntime js)
    {
        this.sessions = sessions;
        this.account = account;
        this.api = api;
        this.store = store;
        this.js = js;
        sessions.Changed += OnPlayed;
        account.Changed += Queue;
    }

    public SyncStatus Status { get; private set; } = SyncStatus.Off;
    public string? Error { get; private set; }
    public DateTimeOffset? SavedAt { get; private set; }

    /// <summary>The code guests can watch the current session with, once it has been saved.</summary>
    public string? ShareCode => shareCodeFor == sessions.Current?.Id ? shareCode : null;

    private string? shareCode;
    private Guid? shareCodeFor;

    /// <summary>Gives the session a new share code, so the old one stops working. Returns an error to show, or null.</summary>
    public async Task<string?> ChangeShareCodeAsync()
    {
        if (sessions.Current is not { } current || account.Key is null) return "The score server isn't set up for this site.";
        try
        {
            shareCode = (await api.NewShareCodeAsync(current.Id)).ShareCode;
            shareCodeFor = current.Id;
            Changed?.Invoke();
            return null;
        }
        catch (ApiException e)
        {
            return e.Message;
        }
    }

    public event Action? Changed;

    /// <summary>
    /// Removes a game from the cloud now; it stays on this phone. Saving stops for it until it is played on.
    /// Returns an error to show, or null.
    /// </summary>
    public async Task<string?> RemoveFromCloudAsync(Guid id)
    {
        try
        {
            removed.Add(id);
            if (pending?.Id == id) pending = null;
            // A save already on its way would bring the game back: let it land, then delete.
            while (inFlight == id) await Task.Delay(100);
            await api.DeleteSessionAsync(id);
            await store.SetCloudAsync(id, CloudCopy.Removed, null);
            if (shareCodeFor == id) shareCode = null;
            Changed?.Invoke();
            return null;
        }
        catch (ApiException e)
        {
            removed.Remove(id);
            return e.Message;
        }
    }

    /// <summary>Tries again now after a failure.</summary>
    public void Retry()
    {
        Queue();
        if (Status == SyncStatus.Failed) again.Poke();
    }

    /// <summary>The phone is back online, or back in the scorekeeper's hand: no need to wait for the next try.</summary>
    [JSInvokable]
    public void InSight()
    {
        if (Status == SyncStatus.Failed) again.Poke();
    }

    private async Task WatchSightAsync()
    {
        if (watchingSight) return;
        watchingSight = true;
        try
        {
            var visibility = await js.InvokeAsync<IJSObjectReference>("import", "./js/visibility.js");
            await visibility.InvokeVoidAsync("whenInSight", DotNetObjectReference.Create(this));
        }
        catch (JSException)
        {
            watchingSight = false; // the file didn't load, perhaps offline: it tries again by itself all the same
        }
    }

    private void OnPlayed()
    {
        if (sessions.Current is { } current) removed.Remove(current.Id);
        Queue();
    }

    private void Queue()
    {
        if (account.Key is null || sessions.Current is not { } current)
        {
            pending = null;
            Set(SyncStatus.Off, null);
            return;
        }
        if (removed.Contains(current.Id)) return;
        pending = SessionSnapshot.From(current);
        if (!running) _ = PumpAsync();
    }

    private async Task PumpAsync()
    {
        running = true;
        _ = WatchSightAsync();
        var attempt = 0;
        try
        {
            while (pending is { } snapshot && account.Key is not null)
            {
                pending = null;
                if (removed.Contains(snapshot.Id)) continue;
                Set(SyncStatus.Saving, null);
                try
                {
                    SavedDto saved;
                    inFlight = snapshot.Id;
                    try
                    {
                        saved = await api.SaveSessionAsync(snapshot);
                    }
                    finally
                    {
                        inFlight = null;
                    }
                    if (removed.Contains(snapshot.Id)) continue;
                    if (saved.ShareCode is not null)
                    {
                        shareCode = saved.ShareCode;
                        shareCodeFor = snapshot.Id;
                    }
                    await store.SetCloudAsync(snapshot.Id, CloudCopy.Saved, saved.ExpiresAt);
                    attempt = 0;
                    SavedAt = DateTimeOffset.Now;
                    Set(SyncStatus.Saved, null);
                }
                catch (ApiException e)
                {
                    Set(SyncStatus.Failed, e.Message);
                    if (!e.IsTransient) break;
                    if (!removed.Contains(snapshot.Id)) pending ??= snapshot;
                    await again.WaitAsync(RetryDelays[Math.Min(attempt++, RetryDelays.Length - 1)], default);
                }
            }
        }
        finally
        {
            running = false;
        }
    }

    private void Set(SyncStatus status, string? error)
    {
        Status = status;
        Error = error;
        Changed?.Invoke();
    }
}
