using MahjongSessionKeeper.Domain.Rules;
using MahjongSessionKeeper.Domain.Sessions;
using Microsoft.AspNetCore.Components;

namespace MahjongSessionKeeper.App.Services;

/// <summary>Wording shared by the scoreboard and the big-screen display.</summary>
public static class SessionText
{
    /// <summary>The current hand as "East 1" / 東一局 / 東1局, or "Final scores" once the session is over.</summary>
    public static MarkupString Round(Lang L, GameSession s) =>
        s.IsOver ? L.H("Final scores", "終局", "終局") : L.RoundMarkup(s.HandNumber);

    /// <summary>How far through the session: "Hand 6 of 16", "25 min left".</summary>
    public static string Progress(Lang L, GameSession s, DateTimeOffset now)
    {
        var played = s.HandNumber;
        var n = played + (s.IsOver ? 0 : 1);
        switch (s.Settings.Length)
        {
            case RoundLimit r:
                return s.IsOver
                    ? L.T($"{r.TotalHands} hands played", $"已打 {r.TotalHands} 局", $"{r.TotalHands}局終了")
                    : L.T($"Hand {n} of {r.TotalHands}", $"第 {n}／{r.TotalHands} 局", $"第{n}局／全{r.TotalHands}局");
            case TimeLimit when s.Deadline is { } d && !s.IsOver:
                var left = d - now;
                var hand = L.T($"Hand {n}", $"第 {n} 局", $"第{n}局");
                if (left <= TimeSpan.Zero) return $"{hand} · {L.T("time is up", "時間已到", "時間切れ")}";
                var minutes = (int)Math.Ceiling(left.TotalMinutes);
                return $"{hand} · {L.T($"{minutes} min left", $"尚餘 {minutes} 分鐘", $"残り{minutes}分")}";
            default:
                return L.T($"{played} hands played", $"已打 {played} 局", $"{played}局終了");
        }
    }

    /// <summary>"Ben won 40 on Cai's discard" / 「Ben 食糊 40 分（Cai 出銃）」 / 「Ben ロン 40点（Cai 放銃）」, or a draw.</summary>
    public static string Outcome(Lang L, GameSession s, HandRecord hand)
    {
        var (en, zh, ja) = OutcomeText(s, hand);
        return L.T(en, zh, ja);
    }

    /// <summary>As <see cref="Outcome"/>, with the English quieter when both languages show.</summary>
    public static MarkupString OutcomeMarkup(Lang L, GameSession s, HandRecord hand)
    {
        var (en, zh, ja) = OutcomeText(s, hand);
        return L.H(en, zh, ja);
    }

    private static (string En, string Zh, string Ja) OutcomeText(GameSession s, HandRecord hand) => hand switch
    {
        WinRecord { SelfDrawn: true } w =>
            ($"{s.Players[w.Winner]} won {w.HandValue} by self-draw", $"{s.Players[w.Winner]} 自摸 {w.HandValue} 分",
             $"{s.Players[w.Winner]} ツモ {w.HandValue}点"),
        WinRecord { Discarder: { } d } w =>
            ($"{s.Players[w.Winner]} won {w.HandValue} on {s.Players[d]}'s discard",
             $"{s.Players[w.Winner]} 食糊 {w.HandValue} 分（{s.Players[d]} 出銃）",
             $"{s.Players[w.Winner]} ロン {w.HandValue}点（{s.Players[d]} 放銃）"),
        WinRecord w =>
            ($"{s.Players[w.Winner]} won {w.HandValue} on a discard", $"{s.Players[w.Winner]} 食糊 {w.HandValue} 分",
             $"{s.Players[w.Winner]} ロン {w.HandValue}点"),
        _ => ("Draw", "流局", "流局"),
    };

    /// <summary>The patterns of a won hand in the current language.</summary>
    public static string Patterns(Lang L, WinRecord w, string separator) =>
        string.Join(separator, w.Patterns.Select(L.T));

    /// <summary>As <see cref="Patterns"/>, with the English quieter when both languages show.</summary>
    public static MarkupString PatternsMarkup(Lang L, WinRecord w, string separator) =>
        new(string.Join(System.Net.WebUtility.HtmlEncode(separator), w.Patterns.Select(p => $"<span class=\"pattern\">{L.H(p).Value}</span>")));

    /// <summary>One line of the hand history: "East 3: Ben won 40 on Cai's discard (Mixed One-Suit)".</summary>
    public static string Describe(Lang L, GameSession s, int index)
    {
        var hand = s.Hands[index];
        var patterns = hand is WinRecord { Patterns.Length: > 0 } w
            ? L.IsCjk ? $"（{Patterns(L, w, "、")}）" : $" ({Patterns(L, w, ", ")})"
            : "";
        var colon = L.IsCjk ? "：" : ": ";
        return $"{L.Round(index)}{colon}{Outcome(L, s, hand)}{patterns}";
    }

    public static int Rank(GameSession s, int seat) => s.Scores.Count(other => other > s.Scores[seat]) + 1;
}
