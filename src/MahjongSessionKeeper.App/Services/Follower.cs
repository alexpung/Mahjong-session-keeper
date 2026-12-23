using System.Net;
using Microsoft.JSInterop;

namespace MahjongSessionKeeper.App.Services;

/// <summary>
/// Keeps up with something on the server while the page is in sight: a tournament, for its players, its organizer
/// or the big screen. It asks when the live connection says there is news, and every few seconds without one. The
/// server answers without content when nothing has changed.
/// </summary>
/// <param name="every">How often to ask without a live connection.</param>
/// <param name="follow">Follows it over the live connection, once it is known to exist.</param>
/// <param name="canWait">News about this table (0: no table in particular) may wait a moment, to be fetched together with what follows.</param>
/// <param name="ask">Asks for it, given the tag of the copy held; null when that is still right.</param>
/// <param name="serverTime">The server's time in an answer, for clocks that agree across the hall.</param>
public sealed class Follower<T>(IJSRuntime js, TimeSpan every, Func<string?, CancellationToken, Task<(T? Value, string? ETag)>> ask,
    Func<T, DateTimeOffset> serverTime, Func<T, Action<int>, Live.Following> follow, Func<int, bool>? canWait = null) : IAsyncDisposable where T : class
{
    /// <summary>For something this phone has seen before: its code was right.</summary>
    private const string NoLongerThere = "This tournament is no longer available: the organizer deleted it, or it has expired.";

    private static readonly TimeSpan[] Backoff = [TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(6), TimeSpan.FromSeconds(12), TimeSpan.FromSeconds(20)];

    private CancellationTokenSource? polling;
    private static readonly TimeSpan Together = TimeSpan.FromSeconds(3);

    private readonly Wake wake = new();
    private Live.Following? following;
    private bool gathering;
    private IJSObjectReference? visibility;
    private string? etag;
    private int answers;

    public T? Value { get; private set; }

    /// <summary>What went wrong, in English for <see cref="Lang"/>; null when all is well.</summary>
    public string? Problem { get; private set; }

    /// <summary>There is no such thing (any more): it stopped asking.</summary>
    public bool Gone { get; private set; }

    /// <summary>How far the server's clock is ahead of this device's.</summary>
    public TimeSpan Offset { get; private set; }

    /// <summary>Raised after every change, with what was held before.</summary>
    public event Action<T?>? Changed;

    public void Start()
    {
        if (polling is not null) return;
        polling = new CancellationTokenSource();
        _ = PollAsync(polling.Token);
    }

    /// <summary>Asks again now, after this phone changed something.</summary>
    public void Refresh() => wake.Poke();

    private void OnNews(int table)
    {
        if (table == Live.Missed || canWait?.Invoke(table) != true) wake.Poke();
        else if (!gathering) _ = GatherAsync();
    }

    private async Task GatherAsync()
    {
        gathering = true;
        await Task.Delay(Together);
        gathering = false;
        wake.Poke();
    }

    /// <summary>Takes an answer that came with a change, without waiting to ask for it.</summary>
    public void Take(T value)
    {
        answers++;
        etag = null;
        Set(value);
    }

    private void Set(T value)
    {
        var before = Value;
        Value = value;
        Offset = serverTime(value) - DateTimeOffset.UtcNow;
        Problem = null;
        Changed?.Invoke(before);
    }

    private async Task PollAsync(CancellationToken ct)
    {
        var failures = 0;
        while (!ct.IsCancellationRequested)
        {
            var wait = every;
            try
            {
                if (Value is not null && await IsHiddenAsync())
                {
                    await Task.Delay(TimeSpan.FromSeconds(1), ct);
                    continue;
                }
                var asked = answers;
                var (value, tag) = await ask(etag, ct);
                if (ct.IsCancellationRequested) return;
                failures = 0;
                if (following is null && value is not null) following = follow(value, OnNews);
                wait = following?.IsLive == true ? Live.Anyway : every;
                // A change made meanwhile brought a newer copy: this answer is from before it.
                if (asked == answers)
                {
                    etag = tag;
                    if (value is not null) Set(value);
                    else if (Problem is not null)
                    {
                        Problem = null;
                        Changed?.Invoke(Value);
                    }
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (ApiException e) when (e.Status == HttpStatusCode.NotFound)
            {
                var before = Value;
                (Gone, Value, Problem) = (true, null, before is null ? "No tournament has that code. Check it with the organizer." : NoLongerThere);
                following?.Dispose();
                Changed?.Invoke(before);
                return;
            }
            catch (ApiException e)
            {
                Problem = Value is null ? e.Message : "Connection lost, reconnecting…";
                wait = Backoff[Math.Min(failures++, Backoff.Length - 1)];
                Changed?.Invoke(Value);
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

    private async Task<bool> IsHiddenAsync()
    {
        try
        {
            visibility ??= await js.InvokeAsync<IJSObjectReference>("import", "./js/visibility.js");
            return await visibility.InvokeAsync<bool>("isHidden");
        }
        catch (Exception e) when (e is JSException or ObjectDisposedException) // left while it was asked
        {
            return false;
        }
    }

    public async ValueTask DisposeAsync()
    {
        following?.Dispose();
        if (polling is not null)
        {
            await polling.CancelAsync();
            polling.Dispose();
            polling = null;
        }
        if (visibility is not null)
        {
            try { await visibility.DisposeAsync(); } catch (JSDisconnectedException) { }
        }
    }
}
