using System.Net;
using Microsoft.JSInterop;

namespace MahjongSessionKeeper.App.Services;

/// <summary>
/// Keeps asking the server for something while the page is in sight: a tournament, for its players, its organizer
/// or the big screen. The server answers without content while nothing has changed.
/// </summary>
/// <param name="ask">Asks for it, given the tag of the copy held; null when that is still right.</param>
/// <param name="serverTime">The server's time in an answer, for clocks that agree across the hall.</param>
public sealed class Follower<T>(IJSRuntime js, TimeSpan every, Func<string?, CancellationToken, Task<(T? Value, string? ETag)>> ask,
    Func<T, DateTimeOffset> serverTime) : IAsyncDisposable where T : class
{
    private static readonly TimeSpan[] Backoff = [TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(6), TimeSpan.FromSeconds(12), TimeSpan.FromSeconds(20)];

    private CancellationTokenSource? polling;
    private CancellationTokenSource? nap;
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
    public void Refresh() => nap?.Cancel();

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
                (Gone, Value, Problem) = (true, null, "No tournament has that code. Check it with the organizer.");
                Changed?.Invoke(before);
                return;
            }
            catch (ApiException e)
            {
                Problem = Value is null ? e.Message : "Connection lost, reconnecting…";
                wait = Backoff[Math.Min(failures++, Backoff.Length - 1)];
                Changed?.Invoke(Value);
            }

            nap = CancellationTokenSource.CreateLinkedTokenSource(ct);
            try
            {
                await Task.Delay(wait, nap.Token);
            }
            catch (OperationCanceledException)
            {
                if (ct.IsCancellationRequested) return;
            }
            finally
            {
                nap.Dispose();
                nap = null;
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
        catch (JSException)
        {
            return false;
        }
    }

    public async ValueTask DisposeAsync()
    {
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
