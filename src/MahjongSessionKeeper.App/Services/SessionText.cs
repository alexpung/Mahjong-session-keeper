using MahjongSessionKeeper.Domain.Rules;
using MahjongSessionKeeper.Domain.Sessions;

namespace MahjongSessionKeeper.App.Services;

/// <summary>Wording shared by the scoreboard and the big-screen display.</summary>
public static class SessionText
{
    public static string Progress(GameSession s, DateTimeOffset now)
    {
        var hand = $"Hand {s.HandNumber + (s.IsOver ? 0 : 1)}";
        switch (s.Settings.Length)
        {
            case RoundLimit r:
                return $"Round {Math.Min(s.RoundNumber + 1, r.Rounds)} of {r.Rounds} · {hand} of {r.TotalHands}";
            case TimeLimit when s.Deadline is { } d:
                var left = d - now;
                return left > TimeSpan.Zero ? $"{hand} · {Math.Ceiling(left.TotalMinutes):0} min left" : $"{hand} · time is up";
            default:
                return hand;
        }
    }

    /// <summary>"Ben won 40 on Cai's discard", "Ann won 15 by self-draw" or "Draw".</summary>
    public static string Outcome(GameSession s, HandRecord hand) => hand switch
    {
        WinRecord w => $"{s.Players[w.Winner]} won {w.HandValue} " +
                       (w.SelfDrawn ? "by self-draw" : w.Discarder is { } d ? $"on {s.Players[d]}'s discard" : "on a discard"),
        _ => "Draw",
    };

    public static string Describe(GameSession s, int index)
    {
        var hand = s.Hands[index];
        var patterns = hand is WinRecord { Patterns.Length: > 0 } w ? $" ({string.Join(", ", w.Patterns)})" : "";
        return $"Hand {index + 1}: {(hand is DrawRecord ? "draw" : Outcome(s, hand))}{patterns}";
    }

    public static int Rank(GameSession s, int seat) => s.Scores.Count(other => other > s.Scores[seat]) + 1;
}
