using MahjongSessionKeeper.Api.Sessions;
using Microsoft.Extensions.Options;

namespace MahjongSessionKeeper.Api.Live;

public sealed class LiveOptions
{
    public const string Section = "Live";

    /// <summary>Connections open at a time from one address. A hall shares one: 160 players, with room for judges, screens and spectators.</summary>
    public int ConnectionsPerAddress { get; set; } = 600;

    /// <summary>Connections open at a time in all. Each takes some 70 KB of memory.</summary>
    public int ConnectionsInAll { get; set; } = 5000;

    /// <summary>What one connection may ask in a minute: a page follows one or two things when it opens.</summary>
    public int MessagesPerMinute { get; set; } = 60;
}

/// <summary>
/// Keeps one person's script from filling the server with connections. Pages that are refused one ask every few seconds
/// instead, as they do when there is no connection.
/// </summary>
public sealed class LiveLimits(IOptions<LiveOptions> options, TimeProvider clock)
{
    private readonly Dictionary<string, int> open = [];
    private int all;

    /// <summary>One more connection from this address; false when there are too many. Pair each true with <see cref="Closed"/>.</summary>
    public bool TryOpen(string client)
    {
        lock (open)
        {
            var mine = open.GetValueOrDefault(client);
            if (mine >= options.Value.ConnectionsPerAddress || all >= options.Value.ConnectionsInAll) return false;
            open[client] = mine + 1;
            all++;
            return true;
        }
    }

    public void Closed(string client)
    {
        lock (open)
        {
            all--;
            if (open[client] == 1) open.Remove(client);
            else open[client]--;
        }
    }

    /// <summary>Whether a connection may ask one more thing now. Its calls come one at a time.</summary>
    public bool TryAsk(IDictionary<object, object?> connection)
    {
        var now = clock.GetTimestamp();
        if (connection.TryGetValue(typeof(Asked), out var kept) && kept is Asked asked && clock.GetElapsedTime(asked.Since, now) < TimeSpan.FromMinutes(1))
            return ++asked.Times <= options.Value.MessagesPerMinute;
        connection[typeof(Asked)] = new Asked { Since = now, Times = 1 };
        return true;
    }

    private sealed class Asked
    {
        public long Since;
        public int Times;
    }

    /// <summary>Counts the connections to <see cref="LiveHub"/>: the request for a WebSocket lasts as long as the WebSocket.</summary>
    public async Task CountAsync(HttpContext http, RequestDelegate next)
    {
        if (!http.Request.Path.StartsWithSegments(LiveHub.Path))
        {
            await next(http);
            return;
        }
        var client = GuestGuard.LockoutKey(http);
        if (!TryOpen(client))
        {
            http.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            http.Response.Headers.RetryAfter = "60";
            return;
        }
        try
        {
            await next(http);
        }
        finally
        {
            Closed(client);
        }
    }
}
