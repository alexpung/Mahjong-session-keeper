using System.Security.Claims;
using MahjongSessionKeeper.Api.Auth;
using MahjongSessionKeeper.Domain.Sessions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;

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
            IHubContext<SessionHub> hub, TimeProvider clock, ClaimsPrincipal user, CancellationToken ct) =>
        {
            if (snapshot.Id != id) return Results.Problem("The session id doesn't match the address.", statusCode: 400);
            if (Problem(snapshot) is { } problem) return Results.Problem(problem, statusCode: 400);

            if (await store.GetAsync(id, ct) is { } existing && !string.Equals(existing.OwnerEmail, user.Email(), StringComparison.OrdinalIgnoreCase))
                return Results.Problem($"This session is kept by {existing.OwnerName}; only they can change it.", statusCode: 403);

            var document = new SessionDocument(id, user.Email(), user.DisplayName(), clock.GetUtcNow(), snapshot);
            await store.SaveAsync(document, ct);
            await hub.Clients.Group(SessionHub.Group(id)).SendAsync("SessionUpdated", document, ct);
            await hub.Clients.All.SendAsync("SessionsChanged", ct);
            return Results.Ok(new { document.UpdatedAt });
        }).WithMetadata(new RequestSizeLimitAttribute(MaxBodyBytes));

        group.MapDelete("/{id:guid}", async (Guid id, ISessionStore store, IHubContext<SessionHub> hub,
            ClaimsPrincipal user, CancellationToken ct) =>
        {
            if (await store.GetAsync(id, ct) is not { } existing) return Results.NoContent();
            if (!string.Equals(existing.OwnerEmail, user.Email(), StringComparison.OrdinalIgnoreCase))
                return Results.Problem($"This session is kept by {existing.OwnerName}; only they can remove it.", statusCode: 403);

            await store.DeleteAsync(id, ct);
            await hub.Clients.Group(SessionHub.Group(id)).SendAsync("SessionDeleted", id, ct);
            await hub.Clients.All.SendAsync("SessionsChanged", ct);
            return Results.NoContent();
        });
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
