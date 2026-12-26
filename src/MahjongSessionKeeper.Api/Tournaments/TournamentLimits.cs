using System.Threading.RateLimiting;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace MahjongSessionKeeper.Api.Tournaments;

/// <summary>
/// What keeps one person from spoiling tournaments for everyone else: anyone may make one, so each may only save so
/// much, and what strangers ask is paid from an allowance of its own.
/// </summary>
public sealed class TournamentLimits : IDisposable
{
    /// <summary>One tournament, phone or address did too much: answered as 429, with a message fit to show.</summary>
    public sealed class TooManyException(string message) : Exception(message);

    /// <summary>Everyone together did: answered as 503.</summary>
    public sealed class BusyException : Exception;

    private const string TooManyChanges = "Too many changes at once. Wait a minute, then try again.";
    private const string TooManyEntries = "Too many people are entering at once. Try again in a minute.";

    private static readonly TimeSpan Minute = TimeSpan.FromMinutes(1);

    private readonly TournamentOptions options;
    private readonly PartitionedRateLimiter<Guid> organizers, others, alerts, tables;
    private readonly PartitionedRateLimiter<string> entries, phones, strangers, logos;
    private readonly RateLimiter changesInAll, strangersInAll, alertsInAll;

    // The wrong judge codes each address tried, and the phones that gave the right one.
    private readonly MemoryCache wrongJudgeCodes = new(new MemoryCacheOptions { SizeLimit = 100_000 });
    private readonly MemoryCache judges = new(new MemoryCacheOptions { SizeLimit = 20_000 });

    public TournamentLimits(IOptions<TournamentOptions> options)
    {
        var o = this.options = options.Value;
        organizers = Each<Guid>(o.ChangesPerMinute, Minute);
        others = Each<Guid>(o.ChangesPerMinute, Minute);
        changesInAll = Window(o.ChangesPerMinuteInAll, Minute);
        entries = Each<string>(o.EntriesPerMinute, Minute);
        phones = Each<string>(o.CallsPerMinute, Minute);
        strangers = Each<string>(o.StrangersLookupsPerMinute, Minute);
        logos = Each<string>(o.LogosPerMinute, Minute);
        strangersInAll = Window(o.StrangersLookupsPerMinuteInAll, Minute);
        tables = Each<Guid>(o.AlertsPerTable, TimeSpan.FromSeconds(90));
        alerts = Each<Guid>(o.AlertsPerMinute, Minute);
        alertsInAll = Window(o.AlertsPerMinuteInAll, Minute);
    }

    private static PartitionedRateLimiter<T> Each<T>(int most, TimeSpan window) where T : notnull =>
        PartitionedRateLimiter.Create<T, T>(key => RateLimitPartition.GetFixedWindowLimiter(key, _ =>
            new FixedWindowRateLimiterOptions { PermitLimit = Math.Max(1, most), Window = window, QueueLimit = 0 }));

    private static FixedWindowRateLimiter Window(int most, TimeSpan window) =>
        new(new FixedWindowRateLimiterOptions { PermitLimit = Math.Max(1, most), Window = window, QueueLimit = 0 });

    /// <summary>
    /// The organizer changes a tournament, which saves this many items. Apart from what players and judges do, so that
    /// they can't use up what the organizer needs to put things right.
    /// </summary>
    public void OrganizerSaves(Guid tournament, int items) => Save(organizers, tournament, items);

    /// <summary>A player or a judge changes something.</summary>
    public void OthersSave(Guid tournament, int items = 1) => Save(others, tournament, items);

    private void Save(PartitionedRateLimiter<Guid> limiter, Guid tournament, int items)
    {
        if (!Take(limiter, tournament, Math.Clamp(items, 1, Math.Max(1, options.ChangesPerMinute)))) throw new TooManyException(TooManyChanges);
        if (!Take(changesInAll, Math.Clamp(items, 1, Math.Max(1, options.ChangesPerMinuteInAll)))) throw new BusyException();
    }

    /// <summary>Someone enters a tournament, or uses their own code.</summary>
    public void Enters(string client)
    {
        if (!Take(entries, client)) throw new TooManyException(TooManyEntries);
    }

    /// <summary>An address fetches a logo.</summary>
    public void FetchesLogo(string client)
    {
        if (!Take(logos, client)) throw new TooManyException("Too many requests at once. Wait a minute, then try again.");
    }

    /// <summary>A player's phone declares something.</summary>
    public void Calls(string phone)
    {
        if (!Take(phones, phone)) throw new TooManyException(TooManyChanges);
    }

    /// <summary>A read of the database for a key, an id or a code that this server hasn't seen lately: anyone can make those up.</summary>
    public void StrangerAsks(string client)
    {
        if (!Take(strangers, client) || !Take(strangersInAll)) throw new BusyException();
    }

    /// <summary>
    /// Whether to notify the judges' phones of a table's call. Refused ones are still on the judges' pages: a table that
    /// takes its call back and calls again over and over has rung those phones already.
    /// </summary>
    public bool MayAlert(Guid tournament, Guid table, int phonesToNotify) => Take(tables, table) && MayAlert(tournament, phonesToNotify);

    /// <summary>Whether to send a notification that shows that they work.</summary>
    public bool MayAlert(Guid tournament, int phonesToNotify) =>
        Take(alerts, tournament) && Take(alertsInAll, Math.Clamp(phonesToNotify, 1, Math.Max(1, options.AlertsPerMinuteInAll)));

    /// <summary>
    /// Whether a judge code is the right one. An address that tried too many different wrong ones isn't believed for a
    /// while, except the phones that had the right one before: a hall shares its address with whoever guesses there.
    /// </summary>
    public bool IsJudgeCode(string client, string? phone, Guid tournament, bool right, string code)
    {
        var known = (tournament, phone, code);
        if (right && phone is not null && judges.TryGetValue(known, out _)) return true;
        var tried = wrongJudgeCodes.GetOrCreate(client, entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(options.LockoutMinutes);
            entry.Size = 1;
            return new HashSet<string>();
        });
        if (tried is not null)
            lock (tried)
            {
                if (tried.Count >= options.FailedCodesAllowed) return false;
                // The same one again isn't a guess: a phone keeps asking with a code that was replaced.
                if (!right) tried.Add(code);
            }
        if (right && phone is not null) judges.Set(known, true, new MemoryCacheEntryOptions { SlidingExpiration = TimeSpan.FromHours(12), Size = 1 });
        return right;
    }

    private static bool Take<T>(PartitionedRateLimiter<T> limiter, T key, int permits = 1)
    {
        using var lease = limiter.AttemptAcquire(key, permits);
        return lease.IsAcquired;
    }

    private static bool Take(RateLimiter limiter, int permits = 1)
    {
        using var lease = limiter.AttemptAcquire(permits);
        return lease.IsAcquired;
    }

    public void Dispose()
    {
        foreach (var limiter in new IDisposable[] { organizers, others, alerts, tables, entries, phones, strangers, logos, changesInAll, strangersInAll, alertsInAll, wrongJudgeCodes, judges })
            limiter.Dispose();
    }
}
