using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.JSInterop;

namespace MahjongSessionKeeper.App.Services;

/// <summary>
/// The page's one live connection to the score server (SignalR over a WebSocket). The server says when something
/// followed has changed; whoever follows it then asks for it. Without the connection (offline, or a server that
/// takes no more) <see cref="Following.IsLive"/> is false, and followers ask every few seconds instead.
/// </summary>
public sealed class Live(ApiOptions options, IJSRuntime js)
{
    /// <summary>How often a page asks by itself with a live connection, in case some news got lost.</summary>
    public static readonly TimeSpan Anyway = TimeSpan.FromSeconds(60);

    /// <summary>A free server plan takes 5 connections and refuses the rest: trying again costs it something too.</summary>
    private static readonly TimeSpan[] Retry = [TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(1)];

    private readonly List<Following> followings = [];
    private HubConnection? connection;
    private bool connecting;
    private bool watchingSight;
    private readonly Wake again = new();

    /// <summary>One thing being followed. Dispose it to stop.</summary>
    /// <param name="news">Called when it changed (with the number of the table it is about, 0 when none), and with -1 when
    /// something may have been missed: the connection came, went or the page is back in sight.</param>
    public sealed class Following(Live live, string method, object[] arguments, Action<int> news) : IDisposable
    {
        internal string Method => method;
        internal object[] Arguments => arguments;
        internal string? Topic { get; set; }
        internal void Tell(int table) => news(table);

        /// <summary>News arrives by itself: no need to keep asking.</summary>
        public bool IsLive => Topic is not null;

        public void Dispose() => live.Stop(this);
    }

    public const int Missed = -1;

    public Following FollowTable(string code, Action<int> news) => Follow(new(this, "FollowTable", [code], news));
    public Following FollowGame(Guid id, string keeperKey, Action<int> news) => Follow(new(this, "FollowGame", [id, keeperKey], news));
    public Following FollowTournament(string code, Action<int> news) => Follow(new(this, "FollowTournament", [code], news));

    private Following Follow(Following following)
    {
        followings.Add(following);
        if (connection?.State == HubConnectionState.Connected) _ = JoinAsync(connection, following);
        else _ = ConnectAsync();
        return following;
    }

    private void Stop(Following following)
    {
        if (!followings.Remove(following)) return;
        var topic = following.Topic;
        following.Topic = null;
        if (followings.Count == 0) _ = CloseWhenUnusedAsync();
        else if (topic is not null && connection is { State: HubConnectionState.Connected } open) Leave(open, following, topic);
    }

    /// <summary>Leaves a topic, unless another page follows the same thing, or has just asked to.</summary>
    private void Leave(HubConnection open, Following left, string topic)
    {
        if (!followings.Any(f => f.Method == left.Method && f.Arguments.SequenceEqual(left.Arguments)))
            _ = QuietlyAsync(() => open.InvokeAsync("Unfollow", topic));
    }

    /// <summary>Going from one page to the next keeps the connection.</summary>
    private async Task CloseWhenUnusedAsync()
    {
        await Task.Delay(TimeSpan.FromSeconds(5));
        if (followings.Count > 0 || connection is not { } unused) return;
        connection = null;
        await QuietlyAsync(async () => await unused.DisposeAsync());
    }

    private async Task ConnectAsync()
    {
        if (connecting || !options.IsConfigured) return;
        connecting = true;
        try
        {
            await WatchSightAsync();
            for (var tries = 0; followings.Count > 0 && connection?.State != HubConnectionState.Connected; tries++)
            {
                if (connection is { } dead)
                {
                    connection = null;
                    await QuietlyAsync(async () => await dead.DisposeAsync());
                }
                var made = Make();
                try
                {
                    await made.StartAsync();
                    connection = made;
                }
                catch (Exception)
                {
                    await QuietlyAsync(async () => await made.DisposeAsync());
                    await again.WaitAsync(Retry[Math.Min(tries, Retry.Length - 1)], default);
                }
            }
        }
        finally
        {
            connecting = false;
        }
        if (connection is not { } open) return;
        if (followings.Count == 0) await CloseWhenUnusedAsync();
        foreach (var following in followings.ToList()) await JoinAsync(open, following);
    }

    private HubConnection Make()
    {
        // Straight to a WebSocket: there is nothing to negotiate, and no extra requests.
        var made = new HubConnectionBuilder().WithUrl(new Uri(options.BaseUri, "api/live"), o =>
        {
            o.Transports = HttpTransportType.WebSockets;
            o.SkipNegotiation = true;
        }).Build();
        made.On<string, int>("changed", (topic, table) =>
        {
            foreach (var following in followings.Where(f => f.Topic == topic).ToList()) following.Tell(table);
        });
        made.Closed += why =>
        {
            if (connection != made) return Task.CompletedTask;
            foreach (var following in followings.ToList())
            {
                following.Topic = null;
                following.Tell(Missed);
            }
            _ = ConnectAsync();
            return Task.CompletedTask;
        };
        return made;
    }

    private async Task JoinAsync(HubConnection open, Following following)
    {
        if (following.Topic is not null) return;
        await QuietlyAsync(async () =>
        {
            var topic = (string?)await open.InvokeCoreAsync(following.Method, typeof(string), following.Arguments);
            if (topic is null || connection != open) return;
            if (!followings.Contains(following))
            {
                Leave(open, following, topic); // stopped before the answer came
                return;
            }
            following.Topic = topic;
            following.Tell(Missed); // changed between the last look and now, perhaps
        });
    }

    /// <summary>A phone that was locked may hold a connection that died without a word: look again, and try to connect again.</summary>
    [JSInvokable]
    public async Task InSight()
    {
        again.Poke();
        foreach (var following in followings.ToList()) following.Tell(Missed);
        if (connection is not { State: HubConnectionState.Connected } open) return;
        var ping = open.InvokeAsync("Unfollow", "");
        if (await Task.WhenAny(ping, Task.Delay(TimeSpan.FromSeconds(5))) == ping && ping.IsCompletedSuccessfully) return;
        _ = QuietlyAsync(() => ping);
        await QuietlyAsync(() => open.StopAsync());
    }

    private async Task WatchSightAsync()
    {
        if (watchingSight) return;
        watchingSight = true;
        await QuietlyAsync(async () =>
        {
            var visibility = await js.InvokeAsync<IJSObjectReference>("import", "./js/visibility.js");
            await visibility.InvokeVoidAsync("whenInSight", DotNetObjectReference.Create(this));
        });
    }

    private static async Task QuietlyAsync(Func<Task> act)
    {
        try { await act(); }
        catch (Exception) { } // the connection is going, or gone: Closed takes it from there
    }
}

/// <summary>A wait that can be cut short, also by something that happened just before it began.</summary>
public sealed class Wake
{
    private TaskCompletionSource? waiting;
    private bool poked;

    public void Poke()
    {
        poked = true;
        waiting?.TrySetResult();
    }

    public async Task WaitAsync(TimeSpan time, CancellationToken ct)
    {
        if (!poked)
        {
            waiting = new();
            using var timer = CancellationTokenSource.CreateLinkedTokenSource(ct);
            await Task.WhenAny(waiting.Task, Task.Delay(time, timer.Token));
            await timer.CancelAsync();
            waiting = null;
        }
        poked = false;
        ct.ThrowIfCancellationRequested();
    }
}
