using System.Threading.RateLimiting;
using MahjongSessionKeeper.Api.Live;
using MahjongSessionKeeper.Domain.Sessions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace MahjongSessionKeeper.Api.Sessions;

/// <summary>A game in the keeper's list: enough to pick one without loading them all.</summary>
public sealed record SessionSummary(
    Guid Id, DateTimeOffset UpdatedAt, DateTimeOffset ExpiresAt, DateTimeOffset StartedAt,
    IReadOnlyList<string> Players, int HandsPlayed, bool IsOver);

/// <summary>A game as its keeper reads it back: never the key's hash.</summary>
public sealed record KeptSession(Guid Id, DateTimeOffset UpdatedAt, DateTimeOffset ExpiresAt, SessionSnapshot Snapshot, string? ShareCode);

/// <summary>
/// The scorekeeper's endpoints. No sign-in: a game belongs to the keeper key it was first saved with
/// (<see cref="KeeperKeys"/>), sent in the <c>X-Keeper-Key</c> header. Calls are limited per address
/// (<see cref="RateLimitPolicy"/>), and new games and saves per address, per game and in all (<see cref="KeeperGuard"/>).
/// </summary>
public static class SessionEndpoints
{
    public const int MaxHands = 500;
    public const int MaxPatterns = 40;
    public const int MaxPatternLength = 80;
    public const long MaxBodyBytes = 256 * 1024;
    public const string RateLimitPolicy = "keepers";

    public static void AddKeeperAccess(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<KeeperOptions>(configuration.GetSection(KeeperOptions.Section));
        services.AddSingleton<KeeperGuard>();
        CloudflareTurnstile.Register(services, configuration);
        var perMinute = configuration.GetSection(KeeperOptions.Section).Get<KeeperOptions>()?.RequestsPerMinute ?? new KeeperOptions().RequestsPerMinute;
        services.AddRateLimiter(o => o.AddPolicy(RateLimitPolicy, http => RateLimitPartition.GetSlidingWindowLimiter(GuestGuard.ClientKey(http),
            _ => new SlidingWindowRateLimiterOptions
            {
                PermitLimit = Math.Max(1, perMinute),
                Window = TimeSpan.FromMinutes(1),
                SegmentsPerWindow = 6,
                QueueLimit = 0,
            })));
    }

    public static void MapSessionEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/sessions").RequireRateLimiting(RateLimitPolicy);

        // Every call needs a key; a game saved with another key is treated as not there.
        group.MapGet("/", async (HttpContext http, ISessionStore store, KeeperGuard limits, IOptions<KeeperOptions> options, TimeProvider clock, CancellationToken ct) =>
        {
            if (KeeperKeys.OwnerOf(http) is not { } owner) return NoKey();
            if (!limits.TryRead()) return Busy(http);
            var now = clock.GetUtcNow();
            var documents = await store.ListAsync(owner, now.AddDays(-options.Value.KeepDays), ct);
            return Results.Ok(documents.Where(d => !d.IsExpired(now)).Select(Summarize).ToList());
        });

        group.MapGet("/{id:guid}", async (Guid id, HttpContext http, ISessionStore store, KeeperGuard limits, TimeProvider clock, CancellationToken ct) =>
        {
            if (KeeperKeys.OwnerOf(http) is not { } owner) return NoKey();
            if (!limits.TryRead()) return Busy(http);
            return await FindAsync(store, id, owner, clock, ct) is { } d
                ? Results.Ok(new KeptSession(d.Id, d.UpdatedAt, d.ExpiresAt, d.Snapshot, d.ShareCode))
                : Results.NotFound();
        });

        group.MapPut("/{id:guid}", async (Guid id, [FromBody] SessionSnapshot snapshot, HttpContext http, ISessionStore store,
            GuestGuard guests, LiveSignals live, KeeperGuard limits, ITurnstile turnstile, SessionLocks locks, IOptions<KeeperOptions> options, TimeProvider clock, CancellationToken ct) =>
        {
            if (KeeperKeys.OwnerOf(http) is not { } owner) return NoKey();
            if (snapshot.Id != id) return Results.Problem("The game's id doesn't match the address.", statusCode: 400);
            if (Problem(snapshot) is { } problem) return Results.Problem(problem, statusCode: 400);

            var now = clock.GetUtcNow();
            var existing = await store.GetAsync(id, ct);
            if (existing is not null && existing.IsExpired(now)) existing = null; // gone, as far as anyone can tell
            if (existing is not null && existing.OwnerKeyHash != owner)
                return Results.Problem("This game was saved with another key; only that key can change it.", statusCode: 403);

            // A new game needs a person's browser behind it, when Turnstile is set up (428 asks the app for a token).
            if (existing is null && turnstile.IsEnabled &&
                !await turnstile.VerifyAsync(http.Request.Headers[CloudflareTurnstile.Header].ToString(), CloudflareTurnstile.RemoteIp(http), ct))
                return Results.Problem("Confirm you're a person to save a new game, then try again.", statusCode: StatusCodes.Status428PreconditionRequired);

            switch (limits.TrySave(GuestGuard.LockoutKey(http), id, isNew: existing is null))
            {
                case KeeperGuard.Verdict.TooMany:
                    http.Response.Headers.RetryAfter = "60";
                    return Results.Problem(existing is null ? "Too many new games from here. Try again later." : "Saving too often. Try again shortly.",
                        statusCode: StatusCodes.Status429TooManyRequests);
                case KeeperGuard.Verdict.Busy:
                    return Busy(http);
            }

            // A player's phone may have declared something since: read the game again, now that nobody else changes it.
            using var turn = await locks.EnterAsync(id, ct);
            if (existing is not null) existing = await store.GetAsync(id, ct);

            // The share code is the server's: kept from the saved game, or made for a new one.
            var shareCode = existing?.ShareCode ?? await NewShareCodeAsync(store, ct);
            // Seats claimed from the guest page stay; what players declared stays until recorded or their hand is over.
            var document = new SessionDocument(id, owner, now, snapshot, shareCode, options.Value.KeepDays * 24 * 60 * 60,
                existing?.Seats, TableSeats.Waiting(existing?.Calls, snapshot));
            // From here on it goes through, also when the phone drops off: everyone following has to hear of it.
            await store.SaveAsync(document, CancellationToken.None);
            guests.Changed(document);
            live.TableChanged(id);
            // The keeper's phone still holds what was just dropped, such as answers at a draw that was cancelled.
            if (document.Calls?.Count != existing?.Calls?.Count) live.CallsChanged(id);
            return Results.Ok(new { document.UpdatedAt, document.ExpiresAt, document.ShareCode });
        }).WithMetadata(new RequestSizeLimitAttribute(MaxBodyBytes));

        // A new share code, for when the old one has gone further than it should: the old one stops working at once.
        group.MapPost("/{id:guid}/share-code", async (Guid id, HttpContext http, ISessionStore store,
            GuestGuard guests, LiveSignals live, KeeperGuard limits, SessionLocks locks, TimeProvider clock, CancellationToken ct) =>
        {
            if (KeeperKeys.OwnerOf(http) is not { } owner) return NoKey();
            if (!limits.TryRead()) return Busy(http);
            using var turn = await locks.EnterAsync(id, ct);
            if (await FindAsync(store, id, owner, clock, ct) is not { } existing) return Results.NotFound();

            // Guests with the old code lose their seats too.
            var document = existing with { ShareCode = await NewShareCodeAsync(store, ct), UpdatedAt = clock.GetUtcNow(), Seats = null, Calls = null };
            await store.SaveAsync(document, CancellationToken.None);
            guests.Forget(existing.ShareCode);
            live.TableChanged(id);
            live.CallsChanged(id);
            return Results.Ok(new { document.UpdatedAt, document.ExpiresAt, document.ShareCode });
        });

        // The seats claimed from guests' phones and what players declared, waiting to be recorded.
        group.MapGet("/{id:guid}/table", async (Guid id, HttpContext http, ISessionStore store, KeeperGuard limits, TimeProvider clock, CancellationToken ct) =>
        {
            if (KeeperKeys.OwnerOf(http) is not { } owner) return NoKey();
            if (!limits.TryRead()) return Busy(http);
            return await FindAsync(store, id, owner, clock, ct) is { } d
                ? Results.Ok(new TableState(TableSeats.Taken(d), d.Calls ?? []))
                : Results.NotFound();
        });

        // Frees a seat claimed by mistake (or by the wrong phone).
        group.MapDelete("/{id:guid}/seats/{seat:int}", async (Guid id, int seat, HttpContext http, ISessionStore store,
            GuestGuard guests, LiveSignals live, KeeperGuard limits, SessionLocks locks, TimeProvider clock, CancellationToken ct) =>
        {
            if (KeeperKeys.OwnerOf(http) is not { } owner) return NoKey();
            if (seat is < 0 or >= GameSession.PlayerCount) return Results.Problem("There is no such seat.", statusCode: 400);
            if (!limits.TryRead()) return Busy(http);
            using var turn = await locks.EnterAsync(id, ct);
            if (await FindAsync(store, id, owner, clock, ct) is not { } existing) return Results.NotFound();
            if (existing.SeatHolder(seat) is null) return Results.NoContent();

            var seats = Enumerable.Range(0, GameSession.PlayerCount).Select(i => i == seat ? null : existing.SeatHolder(i)).ToArray();
            var document = existing with
            {
                Seats = seats,
                Calls = existing.Calls?.Where(c => c.Seat != seat).ToList() is { Count: > 0 } left ? left : null,
                UpdatedAt = clock.GetUtcNow(),
            };
            await store.SaveAsync(document, CancellationToken.None);
            guests.Changed(document);
            live.TableChanged(id);
            return Results.NoContent();
        });

        // Removes the game from the server now (the keeper's phone keeps its own copy).
        group.MapDelete("/{id:guid}", async (Guid id, HttpContext http, ISessionStore store,
            GuestGuard guests, LiveSignals live, KeeperGuard limits, SessionLocks locks, TimeProvider clock, CancellationToken ct) =>
        {
            if (KeeperKeys.OwnerOf(http) is not { } owner) return NoKey();
            if (!limits.TryRead()) return Busy(http);
            using var turn = await locks.EnterAsync(id, ct);
            if (await FindAsync(store, id, owner, clock, ct) is not { } existing) return Results.NoContent();

            await store.DeleteAsync(id, CancellationToken.None);
            guests.Forget(existing.ShareCode);
            live.TableChanged(id);
            return Results.NoContent();
        });
    }

    private static IResult Busy(HttpContext http)
    {
        http.Response.Headers.RetryAfter = "60";
        return Results.Problem("The server is busy. Try again shortly.", statusCode: StatusCodes.Status503ServiceUnavailable);
    }

    private static IResult NoKey() =>
        Results.Problem("A keeper key is needed (the X-Keeper-Key header).", statusCode: StatusCodes.Status401Unauthorized);

    /// <summary>The game, if it was saved with this key and hasn't expired.</summary>
    private static async Task<SessionDocument?> FindAsync(ISessionStore store, Guid id, string owner, TimeProvider clock, CancellationToken ct) =>
        await store.GetAsync(id, ct) is { } d && d.OwnerKeyHash == owner && !d.IsExpired(clock.GetUtcNow()) ? d : null;

    /// <summary>A code no other session has. A clash is about one in a trillion, but checking is cheap.</summary>
    private static async Task<string> NewShareCodeAsync(ISessionStore store, CancellationToken ct)
    {
        while (true)
        {
            var code = ShareCodes.New();
            if (await store.FindByShareCodeAsync(code, ct) is null) return code;
        }
    }

    private static SessionSummary Summarize(SessionDocument d)
    {
        var session = d.Snapshot.ToSession();
        return new SessionSummary(d.Id, d.UpdatedAt, d.ExpiresAt, session.StartedAt, session.Players, session.HandNumber, session.IsOver);
    }

    /// <summary>Why a snapshot can't be saved, or null when it's fine.</summary>
    internal static string? Problem(SessionSnapshot snapshot)
    {
        if (snapshot.Hands is { Count: > MaxHands }) return $"A session can have at most {MaxHands} hands.";
        if (snapshot.Hands?.Any(h => h?.Patterns is { } p && (p.Count > MaxPatterns || p.Any(x => x is null || x.Length > MaxPatternLength))) == true)
            return "A hand has too many or too long pattern names.";
        try
        {
            snapshot.ToSession();
            return null;
        }
        catch (FormatException e)
        {
            return e.Message;
        }
        catch (OverflowException)
        {
            return "A session setting is out of range.";
        }
    }
}
