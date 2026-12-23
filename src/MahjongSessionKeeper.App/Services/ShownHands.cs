using MahjongSessionKeeper.Domain.Sessions;
using MahjongSessionKeeper.Domain.Tournaments;

namespace MahjongSessionKeeper.App.Services;

/// <summary>Fetches the hands a tournament shows off from their tables' own records, and keeps them.</summary>
public sealed class ShownHands(ApiClient api)
{
    private readonly Dictionary<BigHand, GameSession> tables = [];

    /// <summary>The table a hand was won at; null until fetched.</summary>
    public GameSession? TableOf(BigHand hand) => tables.GetValueOrDefault(hand);

    /// <summary>Fetches one hand's table if need be. False when it can't be had now, or the hand is no longer there.</summary>
    /// <param name="winner">The winner's name: the table has that of whoever sits there now, maybe their replacement.</param>
    public async Task<bool> LoadAsync(BigHand hand, string winner)
    {
        if (tables.ContainsKey(hand)) return true;
        try
        {
            if ((await api.WatchAsync(hand.Code, null)).Table?.Snapshot.ToSession() is not { } session) return false;
            if (hand.Hand >= session.Hands.Count || session.Hands[hand.Hand] is not WinRecord win || win.HandValue != hand.Points) return false;
            tables[hand] = session.Players[win.Winner] == winner ? session
                : (SessionSnapshot.From(session) with { Players = [.. session.Players.Select((name, seat) => seat == win.Winner ? winner : name)] }).ToSession();
            return true;
        }
        catch (Exception e) when (e is ApiException or FormatException)
        {
            return false; // tried again with the next change, or left out
        }
    }
}
