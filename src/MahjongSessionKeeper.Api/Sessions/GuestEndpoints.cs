using System.Security.Cryptography;
using System.Text;
using System.Threading.RateLimiting;
using MahjongSessionKeeper.Api.Hosting;
using MahjongSessionKeeper.Api.Tournaments;
using MahjongSessionKeeper.Domain.Sessions;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace MahjongSessionKeeper.Api.Sessions;

public sealed class GuestOptions
{
    public const string Section = "Guests";

    /// <summary>Guests can follow a table until this long after its last change.</summary>
    public int ViewHours { get; set; } = 24;

    /// <summary>
    /// Requests one address may make in a minute. A display asks every 2 seconds and a phone every 5, so this
    /// covers a tournament hall sharing one address: a display at each of 20 tables and 50 phones. Most answers come
    /// from memory; what the database is asked is limited by <see cref="LookupsPerMinute"/>.
    /// </summary>
    public int RequestsPerMinute { get; set; } = 1200;

    /// <summary>Wrong codes one address may try before it is shut out for <see cref="LockoutMinutes"/>.</summary>
    public int FailedCodesAllowed { get; set; } = 10;

    public int LockoutMinutes { get; set; } = 15;

    /// <summary>Lookups in the database per minute for all guests together, however many addresses they come from.</summary>
    public int LookupsPerMinute { get; set; } = 600;

    /// <summary>
    /// Changes in a minute from guests' phones at one address (seats claimed, riichi, wins, answers at a draw). Each reads and
    /// saves the game, and none counts towards <see cref="LookupsPerMinute"/>, so they can't stop others from watching.
    /// </summary>
    public int ChangesPerMinute { get; set; } = 200;

    /// <summary>The same for all addresses together.</summary>
    public int ChangesPerMinuteInAll { get; set; } = 600;
}

/// <summary>
/// What a guest sees: the table, without who keeps it or the session's id; which seats are claimed, the seat this
/// phone holds, whether its riichi or its win is waiting for the scorekeeper's phone, and what it answered (ready
/// or not) at the draw being called. What other players sent isn't shown. At a tournament's table seats aren't
/// claimed here: its players declare from the tournament page.
/// </summary>
public sealed record GuestTable(SessionSnapshot Snapshot, DateTimeOffset UpdatedAt, IReadOnlyList<bool>? Taken = null, int? MySeat = null,
    bool RiichiSent = false, bool WinSent = false, bool? TenpaiSent = null, bool Tournament = false);

/// <summary>
/// Protects the one endpoint that needs no sign-in. Besides the per-address rate limit
/// (<see cref="GuestEndpoints.RateLimitPolicy"/>):
/// an address that tries too many wrong codes is shut out for a while, the database is asked at most
/// <see cref="GuestOptions.LookupsPerMinute"/> times a minute in all, and a table found by its code is
/// kept in memory for a few seconds so that many phones watching it cost one read.
/// </summary>
public sealed class GuestGuard : IDisposable
{
    private static readonly TimeSpan CacheFor = TimeSpan.FromSeconds(5);

    private readonly GuestOptions options;
    private readonly MemoryCache failures = new(new MemoryCacheOptions { SizeLimit = 100_000 });
    private readonly MemoryCache tables = new(new MemoryCacheOptions { SizeLimit = 1_000 });
    private readonly FixedWindowRateLimiter lookups;
    private readonly FixedWindowRateLimiter changesInAll;
    private readonly PartitionedRateLimiter<string> changes;

    public GuestGuard(IOptions<GuestOptions> options)
    {
        this.options = options.Value;
        lookups = new FixedWindowRateLimiter(new FixedWindowRateLimiterOptions
        {
            PermitLimit = Math.Max(1, this.options.LookupsPerMinute),
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
        });
        changesInAll = new FixedWindowRateLimiter(new FixedWindowRateLimiterOptions
        {
            PermitLimit = Math.Max(1, this.options.ChangesPerMinuteInAll), Window = TimeSpan.FromMinutes(1), QueueLimit = 0,
        });
        changes = PartitionedRateLimiter.Create<string, string>(client => RateLimitPartition.GetFixedWindowLimiter(client, _ =>
            new FixedWindowRateLimiterOptions { PermitLimit = Math.Max(1, this.options.ChangesPerMinute), Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    }

    public TimeSpan Lockout => TimeSpan.FromMinutes(options.LockoutMinutes);

    public bool IsLockedOut(string client) =>
        failures.TryGetValue(client, out FailureCount? count) && count!.Value >= options.FailedCodesAllowed;

    public void RecordFailure(string client)
    {
        // The count starts when the first wrong code arrives and is forgotten a lockout later.
        var count = failures.GetOrCreate(client, entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = Lockout;
            entry.Size = 1;
            return new FailureCount();
        });
        if (count is not null) Interlocked.Increment(ref count.Value);
    }

    public bool TryGetTable(string code, out SessionDocument? document) => tables.TryGetValue(code, out document);

    public void Remember(string code, SessionDocument document)
    {
        lock (tables)
        {
            if (tables.TryGetValue(code, out SessionDocument? held) && held!.UpdatedAt > document.UpdatedAt) return;
            tables.Set(code, document, new MemoryCacheEntryOptions { AbsoluteExpirationRelativeToNow = CacheFor, Size = 1 });
        }
    }

    /// <summary>Drops a remembered table whose code no longer works.</summary>
    public void Forget(string? code)
    {
        if (code is not null) tables.Remove(code);
    }

    /// <summary>
    /// Keeps a table just saved in place of the copy remembered, so a change shows at once. A copy read before the
    /// save and only arriving now doesn't replace it (<see cref="Remember"/>).
    /// </summary>
    public void Changed(SessionDocument document)
    {
        if (document.ShareCode is { } code) Remember(code, document);
    }

    public bool TryStartLookup()
    {
        using var lease = lookups.AttemptAcquire();
        return lease.IsAcquired;
    }

    /// <summary>A change from a guest's phone, which reads the game afresh and saves it.</summary>
    public bool TryStartChange(string client)
    {
        using var mine = changes.AttemptAcquire(client);
        if (!mine.IsAcquired) return false;
        using var lease = changesInAll.AttemptAcquire();
        return lease.IsAcquired;
    }

    /// <summary>Who is asking, for the limits: see <see cref="ClientAddress"/>.</summary>
    public static string ClientKey(HttpContext http) => ClientAddress.Key(http);

    /// <summary>
    /// Who is asking, for the wrong-code lockout and what one customer may start: IPv6 by /56, since one often has many /64s
    /// and could otherwise try 10 codes from each.
    /// </summary>
    public static string LockoutKey(HttpContext http) => ClientAddress.Key(http, ipv6PrefixBits: 56);

    public void Dispose()
    {
        failures.Dispose();
        tables.Dispose();
        lookups.Dispose();
        changes.Dispose();
        changesInAll.Dispose();
    }

    private sealed class FailureCount
    {
        public int Value;
    }
}

public static class GuestEndpoints
{
    public const string RateLimitPolicy = "guests";

    public static void AddGuestAccess(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<GuestOptions>(configuration.GetSection(GuestOptions.Section));
        services.AddSingleton<GuestGuard>();
        services.AddHttpContextAccessor();
        services.AddScoped<TableSeats.Guest>();
        var perMinute = configuration.GetSection(GuestOptions.Section).Get<GuestOptions>()?.RequestsPerMinute ?? new GuestOptions().RequestsPerMinute;
        services.AddRateLimiter(o =>
        {
            o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            o.OnRejected = (context, _) =>
            {
                context.HttpContext.Response.Headers.RetryAfter = "60";
                return ValueTask.CompletedTask;
            };
            o.AddPolicy(RateLimitPolicy, http => RateLimitPartition.GetSlidingWindowLimiter(GuestGuard.ClientKey(http),
                _ => new SlidingWindowRateLimiterOptions
                {
                    PermitLimit = Math.Max(1, perMinute),
                    Window = TimeSpan.FromMinutes(1),
                    SegmentsPerWindow = 6,
                    QueueLimit = 0,
                }));
        });
    }

    public static void MapGuestEndpoints(this IEndpointRouteBuilder app)
    {
        // The table behind a share code. No sign-in, so: limited per address, wrong codes counted, read only,
        // and nothing about who keeps the table. Unknown, replaced and expired codes all get the same 404.
        app.MapGet("/api/watch/{code}", async (string code, HttpContext http, ISessionStore store, GuestGuard guard,
            IOptions<GuestOptions> options, TimeProvider clock, ILogger<GuestGuard> log, CancellationToken ct) =>
        {
            var (document, error) = await LookupAsync(code, http, store, guard, options, clock, log, fresh: false, ct);
            if (document is null) return error!;

            // The seat this phone holds is part of the answer, so it is part of the tag too.
            var etag = $"\"{document.UpdatedAt.UtcTicks:x}{document.SeatOf(TableSeats.GuestOf(http))}\"";
            http.Response.Headers.ETag = etag;
            http.Response.Headers.CacheControl = "no-cache";
            if (http.Request.Headers[TournamentEndpoints.HaveHeader] == etag) return Results.NoContent();
            if (http.Request.Headers.IfNoneMatch.Contains(etag)) return Results.StatusCode(StatusCodes.Status304NotModified); // apps from before X-Have

            // A stand-in id, the same for every guest of this code: the real one stays with signed-in users.
            var mine = document.SeatOf(TableSeats.GuestOf(http));
            var calls = (document.Calls ?? []).Where(c => c.Seat == mine).ToList();
            var hands = document.Snapshot.Hands?.Count ?? 0;
            return Results.Ok(new GuestTable(document.Snapshot with { Id = GuestId(document.ShareCode!) }, document.UpdatedAt,
                TableSeats.Taken(document), mine,
                RiichiSent: calls.Any(c => c.Kind == TableCallKind.Riichi && c.Hand == hands),
                WinSent: calls.Any(c => c.Kind == TableCallKind.Win),
                TenpaiSent: calls.LastOrDefault(c => c.Kind == TableCallKind.Tenpai && c.Hand == hands)?.Ready,
                Tournament: document.Tournament is not null));
        }).RequireRateLimiting(RateLimitPolicy);
    }

    /// <summary>
    /// The table behind a share code, or the answer to give instead: counted against the address's wrong codes,
    /// unknown, replaced and expired codes alike a 404. <paramref name="fresh"/> reads past the few-second cache,
    /// for a change.
    /// </summary>
    internal static async Task<(SessionDocument? Document, IResult? Error)> LookupAsync(string code, HttpContext http, ISessionStore store,
        GuestGuard guard, IOptions<GuestOptions> options, TimeProvider clock, ILogger log, bool fresh, CancellationToken ct)
    {
        var (document, failure) = await FindAsync(code, http, store, guard, options.Value, clock, fresh, ct);
        switch (failure)
        {
            case StatusCodes.Status429TooManyRequests:
                http.Response.Headers.RetryAfter = ((int)guard.Lockout.TotalSeconds).ToString();
                return (null, Results.Problem("Too many wrong codes. Wait a while and try again.", statusCode: failure));
            case StatusCodes.Status503ServiceUnavailable:
                http.Response.Headers.RetryAfter = "30";
                return (null, Results.Problem("The server is busy. Try again shortly.", statusCode: failure));
            case StatusCodes.Status404NotFound:
                if (guard.IsLockedOut(GuestGuard.LockoutKey(http))) log.LogWarning("Guest access shut out for an address after too many wrong codes."); // The guard knows the address, in memory; the log leaves it out.
                return (null, Results.Problem("No table has that code, or it has been changed.", statusCode: failure));
        }
        return (document, null);
    }

    /// <summary>The table behind a share code, or the status that says why not. A code that finds none is counted.</summary>
    internal static async Task<(SessionDocument? Document, int Failure)> FindAsync(string code, HttpContext http, ISessionStore store,
        GuestGuard guard, GuestOptions options, TimeProvider clock, bool fresh, CancellationToken ct)
    {
        var client = GuestGuard.LockoutKey(http);
        if (guard.IsLockedOut(client)) return (null, StatusCodes.Status429TooManyRequests);

        var normalized = ShareCodes.Normalize(code);
        SessionDocument? document = null;
        if (normalized is not null && (fresh || !guard.TryGetTable(normalized, out document)))
        {
            if (!(fresh ? guard.TryStartChange(client) : guard.TryStartLookup())) return (null, StatusCodes.Status503ServiceUnavailable);
            document = await store.FindByShareCodeAsync(normalized, ct);
            if (document is not null) guard.Remember(normalized, document);
        }

        var recent = document is not null && clock.GetUtcNow() - document.UpdatedAt <= TimeSpan.FromHours(options.ViewHours);
        if (document is null || document.ShareCode != normalized || !recent)
        {
            guard.RecordFailure(client);
            return (null, StatusCodes.Status404NotFound);
        }

        return (document, 0);
    }

    internal static Guid GuestId(string code) => new(SHA256.HashData(Encoding.UTF8.GetBytes("guest:" + code)).AsSpan(0, 16));
}
