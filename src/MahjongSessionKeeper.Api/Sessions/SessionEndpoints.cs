using System.Security.Claims;
using MahjongSessionKeeper.Api.Auth;
using MahjongSessionKeeper.Domain.Sessions;
using Microsoft.AspNetCore.Mvc;

namespace MahjongSessionKeeper.Api.Sessions;

/// <summary>What the display lists: enough to pick a table without loading every session.</summary>
public sealed record SessionSummary(
    Guid Id, string OwnerName, bool Mine, DateTimeOffset UpdatedAt, DateTimeOffset StartedAt,
    IReadOnlyList<string> Players, int HandsPlayed, bool IsOver);

public static class SessionEndpoints
{
    public const int MaxHands = 500;
    public const int MaxPatterns = 40;
    public const int MaxPatternLength = 80;
    public const long MaxBodyBytes = 256 * 1024;

    /// <summary>Sessions older than this drop off the list (they stay saved).</summary>
    public static readonly TimeSpan ListWindow = TimeSpan.FromDays(7);

    public static void MapSessionEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/sessions").RequireAuthorization(AllowedUserRequirement.Policy);

        group.MapGet("/", async (ISessionStore store, TimeProvider clock, ClaimsPrincipal user, CancellationToken ct) =>
        {
            var documents = await store.ListAsync(clock.GetUtcNow() - ListWindow, ct);
            return documents.Select(d => Summarize(d, user)).ToList();
        });

        group.MapGet("/{id:guid}", async (Guid id, ISessionStore store, CancellationToken ct) =>
            await store.GetAsync(id, ct) is { } document ? Results.Ok(document) : Results.NotFound());

        group.MapPut("/{id:guid}", async (Guid id, [FromBody] SessionSnapshot snapshot, ISessionStore store,
            GuestGuard guests, TimeProvider clock, ClaimsPrincipal user, CancellationToken ct) =>
        {
            if (snapshot.Id != id) return Results.Problem("The session id doesn't match the address.", statusCode: 400);
            if (Problem(snapshot) is { } problem) return Results.Problem(problem, statusCode: 400);

            var existing = await store.GetAsync(id, ct);
            if (existing is not null && !string.Equals(existing.OwnerEmail, user.Email(), StringComparison.OrdinalIgnoreCase))
                return Results.Problem($"This session is kept by {existing.OwnerName}; only they can change it.", statusCode: 403);

            // The share code is the server's: kept from the saved session, or made for a new one.
            var shareCode = existing?.ShareCode ?? await NewShareCodeAsync(store, ct);
            var document = new SessionDocument(id, user.Email(), user.DisplayName(), clock.GetUtcNow(), snapshot, shareCode);
            await store.SaveAsync(document, ct);
            guests.Forget(shareCode);
            return Results.Ok(new { document.UpdatedAt, document.ShareCode });
        }).WithMetadata(new RequestSizeLimitAttribute(MaxBodyBytes));

        // A new share code, for when the old one has gone further than it should: the old one stops working at once.
        group.MapPost("/{id:guid}/share-code", async (Guid id, ISessionStore store,
            GuestGuard guests, TimeProvider clock, ClaimsPrincipal user, CancellationToken ct) =>
        {
            if (await store.GetAsync(id, ct) is not { } existing) return Results.NotFound();
            if (!string.Equals(existing.OwnerEmail, user.Email(), StringComparison.OrdinalIgnoreCase))
                return Results.Problem($"This session is kept by {existing.OwnerName}; only they can change it.", statusCode: 403);

            var document = existing with { ShareCode = await NewShareCodeAsync(store, ct), UpdatedAt = clock.GetUtcNow() };
            await store.SaveAsync(document, ct);
            guests.Forget(existing.ShareCode);
            return Results.Ok(new { document.UpdatedAt, document.ShareCode });
        });

        group.MapDelete("/{id:guid}", async (Guid id, ISessionStore store,
            GuestGuard guests, ClaimsPrincipal user, CancellationToken ct) =>
        {
            if (await store.GetAsync(id, ct) is not { } existing) return Results.NoContent();
            if (!string.Equals(existing.OwnerEmail, user.Email(), StringComparison.OrdinalIgnoreCase))
                return Results.Problem($"This session is kept by {existing.OwnerName}; only they can remove it.", statusCode: 403);

            await store.DeleteAsync(id, ct);
            guests.Forget(existing.ShareCode);
            return Results.NoContent();
        });
    }

    /// <summary>A code no other session has. A clash is about one in a trillion, but checking is cheap.</summary>
    private static async Task<string> NewShareCodeAsync(ISessionStore store, CancellationToken ct)
    {
        while (true)
        {
            var code = ShareCodes.New();
            if (await store.FindByShareCodeAsync(code, ct) is null) return code;
        }
    }

    private static SessionSummary Summarize(SessionDocument d, ClaimsPrincipal user)
    {
        var session = d.Snapshot.ToSession();
        return new SessionSummary(d.Id, d.OwnerName,
            string.Equals(d.OwnerEmail, user.Email(), StringComparison.OrdinalIgnoreCase),
            d.UpdatedAt, session.StartedAt, session.Players, session.HandNumber, session.IsOver);
    }

    /// <summary>Why a snapshot can't be saved, or null when it's fine.</summary>
    private static string? Problem(SessionSnapshot snapshot)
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
    }
}
