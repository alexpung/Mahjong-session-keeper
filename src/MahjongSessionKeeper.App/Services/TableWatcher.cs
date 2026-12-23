using System.Net;
using MahjongSessionKeeper.Domain.Sessions;
using Microsoft.JSInterop;

namespace MahjongSessionKeeper.App.Services;

/// <summary>
/// Follows one table by its share code, read only and without signing in, while the page is in sight: asks the
/// server when the live connection says there is news, and every few seconds without one (the server answers
/// without content when nothing changed).
/// Used by the guest page on phones and by the big-screen display.
/// </summary>
public sealed class TableWatcher(ApiClient api, Live live, IJSRuntime js, string? guestKey = null) : IAsyncDisposable
{
    private static readonly TimeSpan[] Backoff = [TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(20), TimeSpan.FromSeconds(30)];

    private CancellationTokenSource? polling;
    private IJSObjectReference? visibility;
    private string? etag;

    /// <summary>The code being followed, in its stored form; null when stopped.</summary>
    public string? Code { get; private set; }

    public GameSession? Session { get; private set; }

    /// <summary>Which seats players have claimed from their phones.</summary>
    public IReadOnlyList<bool> Taken { get; private set; } = [];

    /// <summary>The seat this phone holds (with a guest key), or null.</summary>
    public int? MySeat { get; private set; }

    /// <summary>This phone's riichi is waiting for the scorekeeper's phone.</summary>
    public bool RiichiSent { get; private set; }

    /// <summary>This phone's win is waiting for the scorekeeper's phone.</summary>
    public bool WinSent { get; private set; }

    /// <summary>What this phone answered at the draw being called: ready or not; null before it has.</summary>
    public bool? TenpaiSent { get; private set; }

    /// <summary>A tournament's table: its players declare from the tournament page, not here.</summary>
    public bool IsTournament { get; private set; }

    private readonly Wake wake = new();
    private Live.Following? following;

    /// <summary>Asks again now, after this phone changed something.</summary>
    public void Refresh() => wake.Poke();
    public DateTimeOffset? UpdatedAt { get; private set; }

    /// <summary>What went wrong, in English for <see cref="Lang"/>; null when all is well.</summary>
    public string? Problem { get; private set; }

    /// <summary>Asking for the first time.</summary>
    public bool Loading { get; private set; }

    /// <summary>The server said to slow down: don't offer to try again straight away.</summary>
    public bool CoolingDown { get; private set; }

    /// <summary>Raised after every answer that changes something, with the session before it.</summary>
    public event Action<GameSession?>? Changed;

    public const string NotACode = "That isn't a table code. It has 8 letters and numbers, like ABCD-2345.";

    /// <summary>Starts following <paramref name="input"/> (as typed); returns false if it can't be a code.</summary>
    public async Task<bool> StartAsync(string? input, TimeSpan every)
    {
        await StopAsync();
        var code = ShareCode.Normalize(input);
        if (code is null)
        {
            Problem = NotACode;
            Changed?.Invoke(Session);
            return false;
        }
        Code = code;
        Problem = null;
        Loading = true;
        polling = new CancellationTokenSource();
        _ = PollAsync(code, every, polling.Token);
        Changed?.Invoke(Session);
        return true;
    }

    public async Task StopAsync()
    {
        if (polling is not null)
        {
            await polling.CancelAsync();
            polling.Dispose();
            polling = null;
        }
        following?.Dispose();
        following = null;
        Code = null;
        Session = null;
        UpdatedAt = null;
        etag = null;
        Loading = false;
        Taken = [];
        MySeat = null;
        RiichiSent = false;
        WinSent = false;
        TenpaiSent = null;
    }

    private async Task PollAsync(string code, TimeSpan every, CancellationToken ct)
    {
        var failures = 0;
        while (!ct.IsCancellationRequested)
        {
            var wait = every;
            var before = Session;
            try
            {
                if (Session is not null && await IsHiddenAsync())
                {
                    await Task.Delay(TimeSpan.FromSeconds(2), ct);
                    continue;
                }
                var (table, tag) = await api.WatchAsync(code, etag, guestKey, ct);
                if (ct.IsCancellationRequested) return;
                var changed = Problem is not null || Loading;
                if (table is not null)
                {
                    Session = table.Snapshot.ToSession();
                    UpdatedAt = table.UpdatedAt;
                    Taken = table.Taken ?? [];
                    MySeat = table.MySeat;
                    RiichiSent = table.RiichiSent;
                    WinSent = table.WinSent;
                    TenpaiSent = table.TenpaiSent;
                    IsTournament = table.Tournament;
                    changed = true;
                }
                etag = tag;
                Problem = null;
                Loading = false;
                failures = 0;
                following ??= live.FollowTable(code, _ => wake.Poke());
                wait = following.IsLive ? Live.Anyway : every;
                if (changed) Changed?.Invoke(before);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (ApiException e) when (e.Status == HttpStatusCode.NotFound)
            {
                End(before, before is null
                    ? "No table has that code. Check it with the scorekeeper."
                    : "This table can no longer be watched: its code was changed or the session was removed.");
                return;
            }
            // Someone already watching stays: it waits a little and asks again, like after a lost connection.
            catch (ApiException e) when (e.Status == HttpStatusCode.TooManyRequests && before is null)
            {
                End(before, "Too many tries from this network. Wait a few minutes and try again.");
                CoolingDown = true;
                _ = Task.Delay(TimeSpan.FromMinutes(1)).ContinueWith(_ =>
                {
                    CoolingDown = false;
                    Changed?.Invoke(Session);
                }, TaskScheduler.Default);
                return;
            }
            catch (ApiException e)
            {
                Problem = before is null ? e.Message : "Connection lost, reconnecting…";
                Loading = false;
                wait = Backoff[Math.Min(failures++, Backoff.Length - 1)];
                Changed?.Invoke(before);
            }
            catch (FormatException)
            {
                End(before, "This table's data couldn't be read.");
                return;
            }

            try
            {
                await wake.WaitAsync(wait, ct);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private void End(GameSession? before, string problem)
    {
        following?.Dispose();
        following = null;
        Problem = problem;
        Loading = false;
        Session = null;
        UpdatedAt = null;
        Code = null;
        etag = null;
        Changed?.Invoke(before);
    }

    private async Task<bool> IsHiddenAsync()
    {
        try
        {
            visibility ??= await js.InvokeAsync<IJSObjectReference>("import", "./js/visibility.js");
            return await visibility.InvokeAsync<bool>("isHidden");
        }
        catch (JSException)
        {
            return false;
        }
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync();
        if (visibility is not null)
        {
            try { await visibility.DisposeAsync(); } catch (JSDisconnectedException) { }
        }
    }
}
