using MahjongSessionKeeper.Domain.Sessions;

namespace MahjongSessionKeeper.App.Services;

/// <summary>The games this phone knows: its own, and those in the cloud under its key (from another phone too).</summary>
public static class GameListing
{
    /// <param name="OnPhone">Kept on this phone.</param>
    /// <param name="CloudUntil">When the cloud copy is removed; null when there is none.</param>
    public sealed record Row(Guid Id, IReadOnlyList<string> Players, DateTimeOffset StartedAt, DateTimeOffset UpdatedAt,
        int HandsPlayed, bool IsOver, bool OnPhone, DateTimeOffset? CloudUntil);

    public static IEnumerable<Row> FromPhone(GameStore games) => games.All.Select(g =>
    {
        var s = g.Snapshot.ToSession();
        return new Row(g.Id, s.Players, s.StartedAt, g.SavedAt, s.HandNumber, s.IsOver, true,
            g.Cloud == CloudCopy.Saved && g.CloudUntil > DateTimeOffset.UtcNow ? g.CloudUntil : null);
    });

    /// <summary>This phone's games and the cloud's, newest first. Offline, just this phone's.</summary>
    public static async Task<List<Row>> LoadAsync(GameStore games, Account account, ApiClient api)
    {
        var rows = FromPhone(games).ToDictionary(r => r.Id);
        if (account.IsConfigured)
        {
            try
            {
                foreach (var c in await api.ListSessionsAsync())
                {
                    rows[c.Id] = rows.TryGetValue(c.Id, out var mine)
                        ? mine with { CloudUntil = c.ExpiresAt }
                        : new Row(c.Id, c.Players, c.StartedAt, c.UpdatedAt, c.HandsPlayed, c.IsOver, false, c.ExpiresAt);
                }
            }
            catch (ApiException) { } // offline or busy: this phone's games will do
        }
        return [.. rows.Values.OrderByDescending(r => r.UpdatedAt)];
    }

    /// <summary>A game from this phone, or else from the cloud.</summary>
    public static async Task<GameSession> OpenAsync(Guid id, GameStore games, ApiClient api) =>
        games.Get(id) is { } local ? local.Snapshot.ToSession() : (await api.GetSessionAsync(id)).Snapshot.ToSession();
}
