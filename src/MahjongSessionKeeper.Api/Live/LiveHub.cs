using System.Security.Cryptography;
using System.Text;
using MahjongSessionKeeper.Api.Sessions;
using MahjongSessionKeeper.Api.Tournaments;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Options;

namespace MahjongSessionKeeper.Api.Live;

/// <summary>
/// Tells pages the moment something they show has changed, so that they needn't keep asking. Only that something
/// changed is sent, never what: the page then asks for it as before, with its own key, so who may see what is
/// decided in one place. To follow something takes the same code or key as reading it, and wrong codes count the same.
/// </summary>
public sealed class LiveHub(ISessionStore store, GuestGuard guard, IOptions<GuestOptions> guests,
    TournamentService tournaments, KeeperGuard keepers, LiveLimits limits, TimeProvider clock) : Hub
{
    public const string Path = "/api/live";

    /// <summary>A page follows one or two things: a judge's follows the tournament and a table.</summary>
    private const int MostTopics = 8;

    /// <summary>Follows a table by its share code. Returns the topic its news comes under, or null when it can't be followed.</summary>
    public async Task<string?> FollowTable(string code)
    {
        if (Asked() is not { } http) return null;
        var (document, _) = await GuestEndpoints.FindAsync(code, http, store, guard, guests.Value, clock, fresh: false, Context.ConnectionAborted);
        return document is null ? null : await JoinAsync(LiveSignals.Table(document.Id));
    }

    /// <summary>Follows what players declare at a game, for the scorekeeper's phone.</summary>
    public async Task<string?> FollowGame(Guid id, string key)
    {
        if (Asked() is not { } http || KeeperKeys.Normalize(key) is not { } normalized) return null;
        // Ids and keys can be made up: not from what the guests' pages need.
        if (!keepers.TryFollow(GuestGuard.LockoutKey(http))) return null;
        return await store.GetAsync(id, Context.ConnectionAborted) is { } d && d.OwnerKeyHash == KeeperKeys.Hash(normalized)
            ? await JoinAsync(LiveSignals.Calls(id)) : null;
    }

    /// <summary>Follows a tournament by its code.</summary>
    public async Task<string?> FollowTournament(string code)
    {
        if (Asked() is not { } http) return null;
        try
        {
            return await tournaments.FindAsync(code, http, Context.ConnectionAborted) is { } d && d.TournamentCode == ShareCodes.Normalize(code)
                ? await JoinAsync(LiveSignals.Tournament(d.Id)) : null;
        }
        catch (Exception e) when (e is TournamentLimits.BusyException or TournamentService.LockedOutException)
        {
            return null; // the page keeps asking, and gets the reason that way
        }
    }

    public async Task Unfollow(string topic)
    {
        if (Asked() is null) return;
        if (Topics.Remove(topic)) await Groups.RemoveFromGroupAsync(Context.ConnectionId, topic);
    }

    /// <summary>The page that asks; null when it asked so much that its connection is closed.</summary>
    private HttpContext? Asked()
    {
        if (limits.TryAsk(Context.Items)) return Context.GetHttpContext();
        Context.Abort();
        return null;
    }

    private HashSet<string> Topics => (HashSet<string>)(Context.Items["topics"] ??= new HashSet<string>());

    private async Task<string?> JoinAsync(string topic)
    {
        if (Topics.Count >= MostTopics && !Topics.Contains(topic)) return null;
        Topics.Add(topic);
        await Groups.AddToGroupAsync(Context.ConnectionId, topic);
        return topic;
    }
}

/// <summary>Sends the news. Call it once the change is saved and any copy in memory is replaced: pages ask at once.</summary>
public sealed class LiveSignals(IHubContext<LiveHub> hub, ILogger<LiveSignals> log)
{
    /// <summary>The message: the topic, and for a tournament the number of the table it is about (0 for the tournament itself).</summary>
    public const string Message = "changed";

    // Topics don't give away the ids they stand for.
    public static string Table(Guid session) => Topic("table", session);
    public static string Calls(Guid session) => Topic("calls", session);
    public static string Tournament(Guid tournament) => Topic("tournament", tournament);

    private static string Topic(string kind, Guid id) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"live:{kind}:{id}")).AsSpan(0, 12));

    public void TableChanged(Guid session) => Send(Table(session));

    /// <summary>A player's phone claimed a seat or declared something.</summary>
    public void CallsChanged(Guid session) => Send(Calls(session));

    public void TournamentChanged(Guid tournament, int table = 0) => Send(Tournament(tournament), table);

    /// <summary>Nobody waits for it: a page that misses it finds out when it next asks by itself.</summary>
    private void Send(string topic, int table = 0) => _ = SendAsync(topic, table);

    private async Task SendAsync(string topic, int table)
    {
        try
        {
            await hub.Clients.Group(topic).SendAsync(Message, topic, table);
        }
        catch (Exception e)
        {
            log.LogWarning(e, "Couldn't tell pages about a change.");
        }
    }
}
