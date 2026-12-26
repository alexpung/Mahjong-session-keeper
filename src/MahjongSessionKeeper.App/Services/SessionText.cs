using MahjongSessionKeeper.Domain.Rules;
using MahjongSessionKeeper.Domain.Rules.Custom;
using MahjongSessionKeeper.Domain.Rules.Japanese;
using MahjongSessionKeeper.Domain.Sessions;
using Microsoft.AspNetCore.Components;

namespace MahjongSessionKeeper.App.Services;

/// <summary>Wording shared by the scoreboard and the big-screen display.</summary>
public static class SessionText
{
    /// <summary>The current hand as "East 1" / 東一局 / 東1局, or "Final scores" once the session is over.</summary>
    public static MarkupString Round(Lang L, GameSession s) =>
        s.IsOver ? L.H("Final scores", "終局", "終局") : s.Settings is CustomSettings ? L.H("Playing", "進行中", "対局中") : L.RoundMarkup(s.Position);

    /// <summary>How far through the session: "Hand 6 of 16", "25 min left".</summary>
    public static string Progress(Lang L, GameSession s, DateTimeOffset now)
    {
        if (s.Settings is CustomSettings custom) return custom.Name;
        var played = s.HandNumber;
        var n = played + (s.IsOver ? 0 : 1);
        if (s.Settings is JapaneseSettings)
        {
            var game = s.Settings.Length switch
            {
                RoundLimit { Rounds: JapaneseSettings.EastOnly } => L.T("East round only", "東風戰", "東風戦"),
                RoundLimit { Rounds: JapaneseSettings.EastSouth } => L.T("East and South", "東南戰", "東南戦"),
                RoundLimit r => L.T($"{r.Rounds} rounds", $"{r.Rounds} 圈", $"{r.Rounds}場"),
                _ => "",
            };
            var table = s.IsOver ? "" : RiichiText.Table(L, s.Position with { Honba = 0 }, s.Pot);
            var time = s.Deadline is { } end && !s.IsOver
                ? end <= now ? L.T("time is up", "時間已到", "時間切れ") : L.T($"{(int)Math.Ceiling((end - now).TotalMinutes)} min left", $"尚餘 {(int)Math.Ceiling((end - now).TotalMinutes)} 分鐘", $"残り{(int)Math.Ceiling((end - now).TotalMinutes)}分")
                : "";
            return string.Join(" · ", new[] { game, time, table }.Where(t => t.Length > 0));
        }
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
    public static string Outcome(Lang L, GameSession s, int index)
    {
        var (en, zh, ja) = OutcomeText(s, s.Hands[index], s.PlayersAt(index));
        return L.T(en, zh, ja);
    }

    /// <summary>As <see cref="Outcome"/>, with the English quieter when both languages show.</summary>
    public static MarkupString OutcomeMarkup(Lang L, GameSession s, int index)
    {
        var (en, zh, ja) = OutcomeText(s, s.Hands[index], s.PlayersAt(index));
        return L.H(en, zh, ja);
    }

    private static (string En, string Zh, string Ja) OutcomeText(GameSession s, HandRecord hand, IReadOnlyList<string> players)
    {
        var (en, zh, ja) = PlainOutcome(s, hand, players);
        return hand is WinRecord { Pao: { } pao }
            ? ($"{en}, {players[pao.Seat]} liable (pao)", $"{zh}，{players[pao.Seat]} 包牌", $"{ja}、{players[pao.Seat]} 責任払い")
            : (en, zh, ja);
    }

    private static (string En, string Zh, string Ja) PlainOutcome(GameSession s, HandRecord hand, IReadOnlyList<string> players) => hand switch
    {
        WinRecord { HanFu: not null, SelfDrawn: true } w =>
            ($"{players[w.Winner]} won {w.HandValue:N0} by tsumo", $"{players[w.Winner]} 自摸 {w.HandValue:N0} 點",
             $"{players[w.Winner]} ツモ {w.HandValue:N0}点"),
        WinRecord { HanFu: not null, SameDiscard: true, Discarder: { } d } w =>
            ($"{players[w.Winner]} also won {w.HandValue:N0} on {players[d]}'s discard",
             $"{players[w.Winner]} 同時和 {w.HandValue:N0} 點（{players[d]} 放銃）",
             $"{players[w.Winner]} もロン {w.HandValue:N0}点（{players[d]} 放銃）"),
        WinRecord { HanFu: not null, Discarder: { } d } w =>
            ($"{players[w.Winner]} won {w.HandValue:N0} on {players[d]}'s discard",
             $"{players[w.Winner]} 和 {w.HandValue:N0} 點（{players[d]} 放銃）",
             $"{players[w.Winner]} ロン {w.HandValue:N0}点（{players[d]} 放銃）"),
        DrawRecord { Abortive: true } => ("Abortive draw", "途中流局", "途中流局"),
        DrawRecord d when d.Nagashi.Any(n => n) =>
            ($"Nagashi mangan: {Names(players, d.Nagashi)}", $"流局滿貫：{Names(players, d.Nagashi)}", $"流し満貫：{Names(players, d.Nagashi)}"),
        DrawRecord d when s.Settings is JapaneseSettings => d.Tenpai.Any(t => t)
            ? ($"Draw: {Names(players, d.Tenpai)} ready", $"流局：{Names(players, d.Tenpai)} 聽牌", $"流局：{Names(players, d.Tenpai)} 聴牌")
            : ("Draw: nobody ready", "流局：全員不聽", "流局：全員ノーテン"),
        WinRecord { SelfDrawn: true } w =>
            ($"{players[w.Winner]} won {w.HandValue} by self-draw", $"{players[w.Winner]} 自摸 {w.HandValue} 分",
             $"{players[w.Winner]} ツモ {w.HandValue}点"),
        WinRecord { Discarder: { } d } w =>
            ($"{players[w.Winner]} won {w.HandValue} on {players[d]}'s discard",
             $"{players[w.Winner]} 食糊 {w.HandValue} 分（{players[d]} 出銃）",
             $"{players[w.Winner]} ロン {w.HandValue}点（{players[d]} 放銃）"),
        WinRecord w =>
            ($"{players[w.Winner]} won {w.HandValue} on a discard", $"{players[w.Winner]} 食糊 {w.HandValue} 分",
             $"{players[w.Winner]} ロン {w.HandValue}点"),
        _ => ("Draw", "流局", "流局"),
    };

    private static string Names(IReadOnlyList<string> players, IReadOnlyList<bool> seats) =>
        string.Join(", ", Enumerable.Range(0, GameSession.PlayerCount).Where(i => seats[i]).Select(i => players[i]));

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
        var patterns = hand switch
        {
            WinRecord { Patterns.Length: > 0 } w =>
                L.IsCjk ? $"（{HanFuPrefix(L, s, w, "：")}{Patterns(L, w, "、")}）" : $" ({HanFuPrefix(L, s, w, ": ")}{Patterns(L, w, ", ")})",
            WinRecord w when RiichiText.Of(L, s, w) is { } hanFu => L.IsCjk ? $"（{hanFu}）" : $" ({hanFu})",
            _ => "",
        };
        var colon = L.IsCjk ? "：" : ": ";
        return $"{L.Round(s, index)}{colon}{Outcome(L, s, index)}{patterns}";
    }

    private static string HanFuPrefix(Lang L, GameSession s, WinRecord w, string separator) =>
        RiichiText.Of(L, s, w) is { } hanFu ? hanFu + separator : "";

    /// <summary>A length in rounds: "2 rounds (8 hands)", or in riichi "East and South".</summary>
    public static string Rounds(Lang L, RulesetSettings settings, int rounds) => settings is JapaneseSettings
        ? rounds switch
        {
            JapaneseSettings.EastOnly => L.T("East round only", "東風戰", "東風戦"),
            JapaneseSettings.EastSouth => L.T("East and South", "東南戰", "東南戦"),
            _ => L.T($"{rounds} rounds", $"{rounds} 圈", $"{rounds}場"),
        }
        : L.T(RoundLimit.Describe(rounds));

    /// <summary>A seat's place: tied players share it, or the seat that dealt first is ahead, as the rules say.</summary>
    public static int Rank(GameSession s, int seat) => s.Settings.TiesShared
        ? s.Scores.Count(other => other > s.Scores[seat]) + 1
        : s.Placings.ToList().IndexOf(seat) + 1;
}
