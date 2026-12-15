using MahjongSessionKeeper.Domain.Sessions;

namespace MahjongSessionKeeper.App.Services;

public enum SyncStatus
{
    /// <summary>Not signed in (or the API isn't set up): the session lives only on this phone.</summary>
    Off,
    Saving,
    Saved,
    /// <summary>Couldn't save; retrying while the problem looks temporary.</summary>
    Failed,
}

/// <summary>
/// Sends the session to the server after every change, so it is saved and any display
/// following it updates. Saves happen one at a time and always send the latest state.
/// </summary>
public sealed class SessionSync
{
    private static readonly TimeSpan[] RetryDelays = [TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(30)];

    private readonly SessionState sessions;
    private readonly Account account;
    private readonly ApiClient api;
    private SessionSnapshot? pending;
    private bool running;

    public SessionSync(SessionState sessions, Account account, ApiClient api)
    {
        this.sessions = sessions;
        this.account = account;
        this.api = api;
        sessions.Changed += Queue;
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
        if (sessions.Current is not { } current || !account.IsSignedIn) return "Sign in first.";
        try
        {
            shareCode = await api.NewShareCodeAsync(current.Id);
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

    /// <summary>Tries again now after a failure.</summary>
    public void Retry() => Queue();

    private void Queue()
    {
        if (!account.IsSignedIn || sessions.Current is not { } current)
        {
            pending = null;
            Set(SyncStatus.Off, null);
            return;
        }
        pending = SessionSnapshot.From(current);
        if (!running) _ = PumpAsync();
    }

    private async Task PumpAsync()
    {
        running = true;
        var attempt = 0;
        try
        {
            while (pending is { } snapshot && account.IsSignedIn)
            {
                pending = null;
                Set(SyncStatus.Saving, null);
                try
                {
                    var code = await api.SaveSessionAsync(snapshot);
                    if (code is not null)
                    {
                        shareCode = code;
                        shareCodeFor = snapshot.Id;
                    }
                    attempt = 0;
                    SavedAt = DateTimeOffset.Now;
                    Set(SyncStatus.Saved, null);
                }
                catch (ApiException e)
                {
                    Set(SyncStatus.Failed, e.Message);
                    if (!e.IsTransient) break;
                    pending ??= snapshot;
                    await Task.Delay(RetryDelays[Math.Min(attempt++, RetryDelays.Length - 1)]);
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
