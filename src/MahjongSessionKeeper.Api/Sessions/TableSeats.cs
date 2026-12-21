using MahjongSessionKeeper.Domain.Rules.Japanese;
using MahjongSessionKeeper.Domain.Sessions;
using Microsoft.Extensions.Options;

namespace MahjongSessionKeeper.Api.Sessions;

/// <summary>What a guest's phone sends to claim a seat: the seat (0 to 3), or null to leave the one it holds.</summary>
public sealed record SeatClaim(int? Seat);

/// <summary>The seats and riichi calls of a table, as the scorekeeper's phone reads them.</summary>
public sealed record TableState(IReadOnlyList<bool> Taken, IReadOnlyList<TableCall> Calls);

/// <summary>
/// Players at the table can claim their seat from the guest page and declare riichi from their own phone.
/// A phone proves which seat is its own with a guest key: random, made and kept by the phone, sent in
/// <see cref="Header"/>, and stored only as a hash (like a keeper key). A seat holds one key and a key holds one
/// seat, and a riichi is taken only from the key that holds that seat. The scorekeeper's phone picks the calls up
/// and records them; it can also free a seat.
/// </summary>
public static class TableSeats
{
    public const string Header = "X-Guest-Key";

    /// <summary>Calls kept per table: a few at most are ever waiting.</summary>
    public const int MaxCalls = 8;

    /// <summary>The hash of the guest key the request carries, or null.</summary>
    public static string? GuestOf(HttpContext http) =>
        KeeperKeys.Normalize(http.Request.Headers[Header].ToString()) is { } key ? KeeperKeys.Hash("guest:" + key) : null;

    /// <summary>The calls still waiting after the keeper saves this snapshot: those for the hand being played, not yet recorded.</summary>
    public static IReadOnlyList<TableCall>? Waiting(IReadOnlyList<TableCall>? calls, SessionSnapshot snapshot)
    {
        if (calls is not { Count: > 0 }) return null;
        var hands = snapshot.Hands?.Count ?? 0;
        var riichi = snapshot.Riichi ?? [];
        var left = calls.Where(c => c.Hand == hands && !riichi.Contains(c.Seat)).ToList();
        return left.Count > 0 ? left : null;
    }

    public static IReadOnlyList<bool> Taken(SessionDocument d) =>
        [.. Enumerable.Range(0, GameSession.PlayerCount).Select(i => d.SeatHolder(i) is not null)];

    public static void MapTableSeats(this IEndpointRouteBuilder app)
    {
        // Claim a seat, move to another, or leave (seat null).
        app.MapPut("/api/watch/{code}/seat", async (string code, SeatClaim claim, HttpContext http, ISessionStore store, GuestGuard guard,
            IOptions<GuestOptions> options, TimeProvider clock, ILogger<GuestGuard> log, CancellationToken ct) =>
        {
            if (GuestOf(http) is not { } guest) return NoGuestKey();
            if (claim.Seat is < 0 or >= GameSession.PlayerCount) return Results.Problem("There is no such seat.", statusCode: 400);
            var (document, error) = await GuestEndpoints.LookupAsync(code, http, store, guard, options, clock, log, fresh: true, ct);
            if (document is null) return error!;
            if (claim.Seat is { } wanted && document.SeatHolder(wanted) is { } holder && holder != guest)
                return Results.Problem("Someone else has already claimed that seat.", statusCode: StatusCodes.Status409Conflict);

            var seats = Enumerable.Range(0, GameSession.PlayerCount).Select(i => document.SeatHolder(i) == guest ? null : document.SeatHolder(i)).ToArray();
            if (claim.Seat is { } seat) seats[seat] = guest;
            await store.SaveAsync(document with { Seats = seats, UpdatedAt = clock.GetUtcNow() }, ct);
            guard.Forget(document.ShareCode);
            return Results.Ok(new { seat = claim.Seat });
        }).RequireRateLimiting(GuestEndpoints.RateLimitPolicy);

        // Riichi, from the phone that holds the seat: waits for the scorekeeper's phone to record it.
        app.MapPost("/api/watch/{code}/riichi", async (string code, HttpContext http, ISessionStore store, GuestGuard guard,
            IOptions<GuestOptions> options, TimeProvider clock, ILogger<GuestGuard> log, CancellationToken ct) =>
        {
            if (GuestOf(http) is not { } guest) return NoGuestKey();
            var (document, error) = await GuestEndpoints.LookupAsync(code, http, store, guard, options, clock, log, fresh: true, ct);
            if (document is null) return error!;
            if (document.SeatOf(guest) is not { } seat)
                return Results.Problem("Claim your seat first: only the player in a seat can declare riichi for it.", statusCode: StatusCodes.Status403Forbidden);

            GameSession session;
            try
            {
                session = document.Snapshot.ToSession();
            }
            catch (FormatException)
            {
                return Results.Problem("This table's data couldn't be read.", statusCode: 409);
            }
            if (session.Settings is not JapaneseSettings) return Results.Problem("Riichi is for riichi rules.", statusCode: 409);
            if (session.IsOver) return Results.Problem("The session is over.", statusCode: 409);
            if (session.PendingRiichi[seat]) return Results.Ok(new { seat });

            var hand = session.Hands.Count;
            var calls = (document.Calls ?? []).Where(c => c.Hand == hand).ToList();
            if (calls.Any(c => c.Seat == seat)) return Results.Ok(new { seat });
            calls.Add(new TableCall(Guid.NewGuid(), seat, hand, clock.GetUtcNow()));
            await store.SaveAsync(document with { Calls = [.. calls.TakeLast(MaxCalls)], UpdatedAt = clock.GetUtcNow() }, ct);
            guard.Forget(document.ShareCode);
            return Results.Ok(new { seat });
        }).RequireRateLimiting(GuestEndpoints.RateLimitPolicy);
    }

    private static IResult NoGuestKey() =>
        Results.Problem("A guest key is needed (the X-Guest-Key header).", statusCode: StatusCodes.Status401Unauthorized);
}
