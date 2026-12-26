using System.Threading.RateLimiting;

namespace MahjongSessionKeeper.Api.Sessions;

public sealed class KeeperOptions
{
    public const string Section = "Keepers";

    /// <summary>Saved games are removed this long after their last change (Cosmos DB time to live).</summary>
    public int KeepDays { get; set; } = 14;

    public int KeepSeconds => KeepDays * 24 * 60 * 60;

    /// <summary>Calls one address may make to the keeper endpoints in a minute.</summary>
    public int RequestsPerMinute { get; set; } = 120;

    /// <summary>New games one address may start in an hour: a club on one Wi-Fi runs several tables.</summary>
    public int NewGamesPerHour { get; set; } = 10;

    /// <summary>New games in an hour for everyone together, however many addresses they come from.</summary>
    public int NewGamesPerHourInAll { get; set; } = 120;

    /// <summary>New tournaments one address may make in an hour. Apart from games: using up one leaves the other.</summary>
    public int NewTournamentsPerHour { get; set; } = 10;

    /// <summary>New tournaments in an hour for everyone together.</summary>
    public int NewTournamentsPerHourInAll { get; set; } = 60;

    /// <summary>Saves of one game in a minute. A game saves a few times a hand.</summary>
    public int SavesPerMinutePerGame { get; set; } = 30;

    /// <summary>Saves in a minute for everyone together: past this the server says it is busy instead of spending more.</summary>
    public int SavesPerMinuteInAll { get; set; } = 600;

    /// <summary>Reads (lists, games, deletes, new codes) in a minute for everyone together: each costs a database call.</summary>
    public int ReadsPerMinuteInAll { get; set; } = 1200;

    /// <summary>Times one address may start following games over the live connection in a minute: once for each table, and when a connection was lost.</summary>
    public int FollowsPerMinute { get; set; } = 60;
}

/// <summary>
/// Limits that keep a script from costing money: no account is needed, so anyone may start a game, but only so
/// many per address and in all, and each game and the whole server only save so often. The per-address limit on
/// every call is the <see cref="SessionEndpoints.RateLimitPolicy"/> rate-limiting policy.
/// </summary>
public sealed class KeeperGuard : IDisposable
{
    public enum Verdict
    {
        Allowed,
        /// <summary>This address or game has done too much: wait and try again.</summary>
        TooMany,
        /// <summary>Everyone together has: the server is busy.</summary>
        Busy,
    }

    private readonly PartitionedRateLimiter<string> newGames;
    private readonly PartitionedRateLimiter<string> newTournaments;
    private readonly FixedWindowRateLimiter newTournamentsInAll;
    private readonly PartitionedRateLimiter<string> follows;
    private readonly FixedWindowRateLimiter newGamesInAll;
    private readonly PartitionedRateLimiter<Guid> saves;
    private readonly FixedWindowRateLimiter savesInAll;
    private readonly FixedWindowRateLimiter readsInAll;

    public KeeperGuard(Microsoft.Extensions.Options.IOptions<KeeperOptions> options)
    {
        var o = options.Value;
        newGames = PartitionedRateLimiter.Create<string, string>(client => RateLimitPartition.GetFixedWindowLimiter(client, _ =>
            new FixedWindowRateLimiterOptions { PermitLimit = Math.Max(1, o.NewGamesPerHour), Window = TimeSpan.FromHours(1), QueueLimit = 0 }));
        follows = PartitionedRateLimiter.Create<string, string>(client => RateLimitPartition.GetFixedWindowLimiter(client, _ =>
            new FixedWindowRateLimiterOptions { PermitLimit = Math.Max(1, o.FollowsPerMinute), Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
        newGamesInAll = new FixedWindowRateLimiter(
            new FixedWindowRateLimiterOptions { PermitLimit = Math.Max(1, o.NewGamesPerHourInAll), Window = TimeSpan.FromHours(1), QueueLimit = 0 });
        newTournaments = PartitionedRateLimiter.Create<string, string>(client => RateLimitPartition.GetFixedWindowLimiter(client, _ =>
            new FixedWindowRateLimiterOptions { PermitLimit = Math.Max(1, o.NewTournamentsPerHour), Window = TimeSpan.FromHours(1), QueueLimit = 0 }));
        newTournamentsInAll = new FixedWindowRateLimiter(
            new FixedWindowRateLimiterOptions { PermitLimit = Math.Max(1, o.NewTournamentsPerHourInAll), Window = TimeSpan.FromHours(1), QueueLimit = 0 });
        saves = PartitionedRateLimiter.Create<Guid, Guid>(game => RateLimitPartition.GetSlidingWindowLimiter(game, _ =>
            new SlidingWindowRateLimiterOptions { PermitLimit = Math.Max(1, o.SavesPerMinutePerGame), Window = TimeSpan.FromMinutes(1), SegmentsPerWindow = 6, QueueLimit = 0 }));
        savesInAll = new FixedWindowRateLimiter(
            new FixedWindowRateLimiterOptions { PermitLimit = Math.Max(1, o.SavesPerMinuteInAll), Window = TimeSpan.FromMinutes(1), QueueLimit = 0 });
        readsInAll = new FixedWindowRateLimiter(
            new FixedWindowRateLimiterOptions { PermitLimit = Math.Max(1, o.ReadsPerMinuteInAll), Window = TimeSpan.FromMinutes(1), QueueLimit = 0 });
    }

    /// <summary>A call that reads the database without saving: false when everyone together has made too many.</summary>
    public bool TryRead() => Take(readsInAll);

    /// <summary>A scorekeeper's page starts following its game, which reads it.</summary>
    public bool TryFollow(string client) => Take(follows, client) && TryRead();

    /// <summary>A save of <paramref name="game"/>; <paramref name="isNew"/> when it starts a game.</summary>
    public Verdict TrySave(string client, Guid game, bool isNew)
    {
        if (isNew)
        {
            if (!Take(newGames, client)) return Verdict.TooMany;
            if (!Take(newGamesInAll)) return Verdict.Busy;
        }
        if (!Take(saves, game)) return Verdict.TooMany;
        return Take(savesInAll) ? Verdict.Allowed : Verdict.Busy;
    }

    /// <summary>A new tournament.</summary>
    public Verdict TryStartTournament(string client)
    {
        if (!Take(newTournaments, client)) return Verdict.TooMany;
        return Take(newTournamentsInAll) && Take(savesInAll) ? Verdict.Allowed : Verdict.Busy;
    }

    private static bool Take<T>(PartitionedRateLimiter<T> limiter, T key)
    {
        using var lease = limiter.AttemptAcquire(key);
        return lease.IsAcquired;
    }

    private static bool Take(RateLimiter limiter)
    {
        using var lease = limiter.AttemptAcquire();
        return lease.IsAcquired;
    }

    public void Dispose()
    {
        newGames.Dispose();
        newTournaments.Dispose();
        newTournamentsInAll.Dispose();
        follows.Dispose();
        newGamesInAll.Dispose();
        saves.Dispose();
        savesInAll.Dispose();
        readsInAll.Dispose();
    }
}
