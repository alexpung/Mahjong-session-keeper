using MahjongSessionKeeper.Api.Live;
using MahjongSessionKeeper.Domain.Rules.Japanese;
using MahjongSessionKeeper.Domain.Sessions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace MahjongSessionKeeper.Api.Sessions;

/// <summary>What a guest's phone sends to claim a seat: the seat (0 to 3), or null to leave the one it holds.</summary>
public sealed record SeatClaim(int? Seat);

/// <summary>A win declared from the player's phone, for the hand it was won in.</summary>
public sealed record WinCall(int Hand, WinDeclaration? Win);

/// <summary>Whether the player was ready, at a draw the scorekeeper called.</summary>
public sealed record TenpaiCall(int Hand, bool Ready);

/// <summary>The seats of a table and what players declared, as the scorekeeper's phone reads them.</summary>
public sealed record TableState(IReadOnlyList<bool> Taken, IReadOnlyList<TableCall> Calls);

/// <summary>
/// Players at the table can claim their seat from the guest page and declare riichi from their own phone.
/// A phone proves which seat is its own with a guest key: random, made and kept by the phone, sent in
/// <see cref="Header"/>, and stored only as a hash (like a keeper key). A seat holds one key and a key holds one
/// seat, and a call is taken only from the key that holds that seat. Where the scorekeeper allows it
/// (<see cref="GameSession.PlayersDeclare"/>), players also declare their own win, and whether they were ready at a
/// draw. The scorekeeper's phone picks the calls up and records them; it can also free a seat.
/// </summary>
public static class TableSeats
{
    public const string Header = "X-Guest-Key";

    /// <summary>A declared win is a hand of tiles and its yaku: far less than this.</summary>
    private const long MaxBodyBytes = 16 * 1024;

    /// <summary>The hash of the guest key the request carries, or null.</summary>
    public static string? GuestOf(HttpContext http) =>
        KeeperKeys.Normalize(http.Request.Headers[Header].ToString()) is { } key ? KeeperKeys.Hash("guest:" + key) : null;

    /// <summary>
    /// The calls still waiting after the keeper saves this snapshot: those for the hand being played and not yet
    /// recorded, and a win on the last hand's discard while another player can still win on it.
    /// </summary>
    public static IReadOnlyList<TableCall>? Waiting(IReadOnlyList<TableCall>? calls, SessionSnapshot snapshot)
    {
        if (calls is not { Count: > 0 }) return null;
        var session = snapshot.ToSession();
        var left = calls.Where(c => c.Kind switch
        {
            TableCallKind.Riichi => c.Hand == session.Hands.Count && !session.PendingRiichi[c.Seat],
            TableCallKind.Tenpai => c.Hand == session.Hands.Count && session.PlayersDeclare && session.DrawCalled,
            TableCallKind.Win => session.PlayersDeclare && c.Win?.CanStillCount(session, c.Seat, c.Hand) == true,
            _ => false,
        }).ToList();
        return left.Count > 0 ? left : null;
    }

    public static IReadOnlyList<bool> Taken(SessionDocument d) =>
        [.. Enumerable.Range(0, d.Snapshot.Players.Count).Select(i => d.SeatHolder(i) is not null)];

    public static void MapTableSeats(this IEndpointRouteBuilder app)
    {
        // Claim a seat, move to another, or leave (seat null).
        app.MapPut("/api/watch/{code}/seat", (string code, SeatClaim claim, Guest guest, CancellationToken ct) =>
        {
            if (claim.Seat is < 0 or >= GameSession.MaxPlayers) return Task.FromResult(Results.Problem("There is no such seat.", statusCode: 400));
            return guest.ChangeAsync(code, (document, key) =>
            {
                if (claim.Seat >= document.Snapshot.Players.Count) return (null, Results.Problem("There is no such seat.", statusCode: 400));
                if (claim.Seat is { } wanted && document.SeatHolder(wanted) is { } holder && holder != key)
                    return (null, Results.Problem("Someone else has already claimed that seat.", statusCode: StatusCodes.Status409Conflict));

                var left = document.SeatOf(key);
                var seats = Enumerable.Range(0, GameSession.MaxPlayers).Select(i => document.SeatHolder(i) == key ? null : document.SeatHolder(i)).ToArray();
                if (claim.Seat is { } seat) seats[seat] = key;
                // What this phone declared for the seat it leaves goes with it.
                var calls = left == claim.Seat ? document.Calls : document.Calls?.Where(c => c.Seat != left).ToList();
                return (document with { Seats = seats, Calls = calls is { Count: > 0 } ? calls : null }, Results.Ok(new { seat = claim.Seat }));
            }, ct);
        }).RequireRateLimiting(GuestEndpoints.RateLimitPolicy);

        // Riichi, from the phone that holds the seat: waits for the scorekeeper's phone to record it.
        app.MapPost("/api/watch/{code}/riichi", (string code, Guest guest, CancellationToken ct) => guest.CallAsync(code,
            "Claim your seat first: only the player in a seat can declare riichi for it.", (session, seat, calls) =>
            {
                if (session.Settings is not JapaneseSettings) return (null, Conflict("Riichi is for riichi rules."));
                if (session.IsOver) return (null, Conflict("The session is over."));
                if (!session.CanAffordRiichi(seat)) return (null, Conflict("Riichi needs 1,000 points under these rules."));
                var hand = session.Hands.Count;
                if (session.PendingRiichi[seat] || calls.Any(c => c.Kind == TableCallKind.Riichi && c.Seat == seat && c.Hand == hand)) return (null, null);
                return (new TableCall(Guid.NewGuid(), seat, hand, guest.Now), null);
            }, ct)).RequireRateLimiting(GuestEndpoints.RateLimitPolicy);

        // A win, for the hand it was declared in: checked here by recording it on a copy, then left for the
        // scorekeeper's phone. Sending another one replaces it.
        app.MapPost("/api/watch/{code}/win", (string code, WinCall call, Guest guest, CancellationToken ct) => guest.CallAsync(code, ClaimFirst,
            (session, seat, _) =>
            {
                if (!session.PlayersDeclare) return (null, Conflict(NotAllowed));
                if (call.Win is not { } win) return (null, Results.Problem("The declared win is empty.", statusCode: 400));
                try
                {
                    var after = win.ApplyTo(session, seat, call.Hand, guest.Now);
                    if (SessionEndpoints.Problem(SessionSnapshot.From(after)) is { } problem) return (null, Results.Problem(problem, statusCode: 400));
                }
                catch (FormatException e)
                {
                    return (null, Results.Problem(e.Message, statusCode: 400));
                }
                catch (InvalidOperationException e)
                {
                    return (null, Conflict(e.Message));
                }
                return (new TableCall(Guid.NewGuid(), seat, call.Hand, guest.Now, TableCallKind.Win, win), null);
            }, ct)).RequireRateLimiting(GuestEndpoints.RateLimitPolicy).WithMetadata(new RequestSizeLimitAttribute(MaxBodyBytes));

        // Takes a win back while it still waits.
        app.MapDelete("/api/watch/{code}/win", (string code, Guest guest, CancellationToken ct) => guest.ChangeAsync(code, (document, key) =>
        {
            if (document.SeatOf(key) is not { } seat || document.Calls?.Any(c => c.Seat == seat && c.Kind == TableCallKind.Win) != true)
                return (null, Results.NoContent());
            var left = document.Calls.Where(c => c.Seat != seat || c.Kind != TableCallKind.Win).ToList();
            return (document with { Calls = left.Count > 0 ? left : null }, Results.NoContent());
        }, ct)).RequireRateLimiting(GuestEndpoints.RateLimitPolicy);

        // Ready or not, once the scorekeeper has called a draw. The answer can be changed until the draw is recorded.
        app.MapPost("/api/watch/{code}/tenpai", (string code, TenpaiCall call, Guest guest, CancellationToken ct) => guest.CallAsync(code, ClaimFirst,
            (session, seat, _) =>
            {
                if (!session.PlayersDeclare) return (null, Conflict(NotAllowed));
                if (session.IsOver || !session.DrawCalled || call.Hand != session.Hands.Count)
                    return (null, Conflict("The scorekeeper isn't asking who was ready."));
                return (new TableCall(Guid.NewGuid(), seat, call.Hand, guest.Now, TableCallKind.Tenpai, Ready: call.Ready), null);
            }, ct)).RequireRateLimiting(GuestEndpoints.RateLimitPolicy);
    }

    private const string ClaimFirst = "Claim your seat first: only the player in a seat can record its wins or tenpai.";
    private const string NotAllowed = "The scorekeeper hasn't let players record wins or tenpai from their phones in this game.";

    private static IResult Conflict(string message) => Results.Problem(message, statusCode: StatusCodes.Status409Conflict);

    /// <summary>A guest's request that changes something: finds the table by its code, one change at a time, and saves it.</summary>
    public sealed class Guest(IHttpContextAccessor accessor, ISessionStore store, GuestGuard guard, SessionLocks locks,
        IOptions<GuestOptions> options, TimeProvider clock, ILogger<GuestGuard> log, LiveSignals live)
    {
        public DateTimeOffset Now => clock.GetUtcNow();

        /// <param name="change">Given the table and the phone's key hash: the table to save (null leaves it) and the answer.</param>
        public async Task<IResult> ChangeAsync(string code, Func<SessionDocument, string, (SessionDocument? Changed, IResult Answer)> change, CancellationToken ct)
        {
            var http = accessor.HttpContext!;
            if (GuestOf(http) is not { } key)
                return Results.Problem("A guest key is needed (the X-Guest-Key header).", statusCode: StatusCodes.Status401Unauthorized);
            var (found, error) = await GuestEndpoints.LookupAsync(code, http, store, guard, options, clock, log, fresh: true, ct);
            if (found is null) return error!;

            using var turn = await locks.EnterAsync(found.Id, ct);
            // As it is now that it's this phone's turn; the code may just have been replaced.
            if (await store.GetAsync(found.Id, ct) is not { } document || document.ShareCode != found.ShareCode)
                return Results.Problem("No table has that code, or it has been changed.", statusCode: StatusCodes.Status404NotFound);
            if (document.Tournament is not null) return Conflict("This is a tournament table: record your wins on the tournament page.");
            var (changed, answer) = change(document, key);
            if (changed is not null)
            {
                changed = changed with { UpdatedAt = Now };
                // Goes through also when the phone drops off meanwhile: everyone following has to hear of it.
                await store.SaveAsync(changed, CancellationToken.None);
                guard.Changed(changed);
                live.TableChanged(changed.Id);
                live.CallsChanged(changed.Id);
            }
            return answer;
        }

        /// <summary>Adds a call for the seat this phone holds, in place of an earlier one of the same kind.</summary>
        /// <param name="make">The call to add, or why not; neither when there is nothing to do.</param>
        public Task<IResult> CallAsync(string code, string claimFirst,
            Func<GameSession, int, IReadOnlyList<TableCall>, (TableCall? Call, IResult? Problem)> make, CancellationToken ct) =>
            ChangeAsync(code, (document, key) =>
            {
                if (document.SeatOf(key) is not { } seat) return (null, Results.Problem(claimFirst, statusCode: StatusCodes.Status403Forbidden));
                GameSession session;
                try
                {
                    session = document.Snapshot.ToSession();
                }
                catch (FormatException)
                {
                    return (null, Conflict("This table's data couldn't be read."));
                }
                var calls = Waiting(document.Calls, document.Snapshot) ?? [];
                var (call, problem) = make(session, seat, calls);
                if (problem is not null) return (null, problem);
                if (call is null) return (null, Results.Ok(new { seat }));
                return (document with { Calls = [.. calls.Where(c => c.Seat != seat || c.Kind != call.Kind), call] }, Results.Ok(new { seat }));
            }, ct);
    }
}
