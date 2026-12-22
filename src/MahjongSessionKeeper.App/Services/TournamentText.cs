using System.Globalization;
using MahjongSessionKeeper.Domain.Rules;
using MahjongSessionKeeper.Domain.Sessions;
using MahjongSessionKeeper.Domain.Tournaments;
using Microsoft.AspNetCore.Components;

namespace MahjongSessionKeeper.App.Services;

/// <summary>Wording shared by the tournament's pages.</summary>
public static class TournamentText
{
    /// <summary>"Round 2 of 4", "Elimination round 1", "Final".</summary>
    public static MarkupString Round(Lang L, Tournament t, TournamentRound r)
    {
        if (r.Final) return L.H("Final", "決賽", "決勝");
        if (!r.Elimination) return L.H($"Round {r.Number} of {t.Rules.Rounds}", $"第 {r.Number}／{t.Rules.Rounds} 輪", $"第{r.Number}回戦／全{t.Rules.Rounds}回戦");
        var n = r.Number - (t.Rules.HasRoundRobin ? t.Rounds.Count(x => !x.Elimination) : 0);
        return L.H($"Elimination round {n}", $"淘汰賽第 {n} 輪", $"決勝トーナメント{n}回戦");
    }

    public static MarkupString Stage(Lang L, Tournament t) => t switch
    {
        { IsOver: true } => L.H("Final standings", "最終排名", "最終順位"),
        { Current: null } => L.H("Players are entering", "報名中", "受付中"),
        { Current: { State: RoundState.Finished, Elimination: false } r } => L.H($"Standings after round {r.Number} of {t.Rules.Rounds}", $"第 {r.Number}／{t.Rules.Rounds} 輪後排名", $"第{r.Number}回戦終了時の順位／全{t.Rules.Rounds}回戦"),
        { Current: { State: RoundState.Finished } r } => L.H($"Standings after round {r.Number}", $"第 {r.Number} 輪後排名", $"第{r.Number}回戦終了時の順位"),
        { Current: { } r } => Round(L, t, r),
    };

    /// <summary>Tournament points kept in tenths: "+52.3" in riichi, "+120" chips in Zung Jung.</summary>
    public static string Points(Tournament t, int tenths) =>
        t.Rules.Game.Ruleset == RulesetKind.Japanese
            ? (tenths / 10m).ToString("+0.0;−0.0;0.0", CultureInfo.InvariantCulture)
            : (tenths / 10).ToString("+#,0;−#,0;0", CultureInfo.InvariantCulture);

    public static string Format(Lang L, TournamentFormat format) => format switch
    {
        TournamentFormat.RoundRobin => L.T("Round robin", "循環賽", "総当たり（予選のみ）"),
        TournamentFormat.RoundRobinThenElimination => L.T("Round robin, then elimination", "循環賽，再淘汰賽", "予選のあと決勝トーナメント"),
        _ => L.T("Elimination", "淘汰賽", "勝ち抜き戦"),
    };

    /// <summary>What the rules mean for the players, in a sentence or two.</summary>
    public static IEnumerable<MarkupString> Summary(Lang L, TournamentRules r)
    {
        if (r.HasRoundRobin)
            yield return L.H($"{r.Rounds} rounds, with new opponents each time as far as possible.", $"共 {r.Rounds} 輪，盡量每輪遇上不同對手。", $"全{r.Rounds}回戦。できるだけ毎回違う相手と当たります。");
        if (r.Format == TournamentFormat.RoundRobinThenElimination)
            yield return L.H($"The best {r.Qualifiers} go on to the elimination rounds.", $"前 {r.Qualifiers} 名晉級淘汰賽。", $"上位{r.Qualifiers}人が決勝トーナメントへ進みます。");
        if (r.HasElimination)
            yield return r.Elimination == EliminationRule.LowestTotals
                ? L.H($"After each elimination round, at least the {r.OutPerRound} lowest totals go out, down to a final table.", $"每輪淘汰賽後，累積分數最低的至少 {r.OutPerRound} 人出局，直至剩下決賽桌。", $"各回戦のあと、合計点の下位{r.OutPerRound}人以上が敗退し、最後の1卓が決勝です。")
                : L.H($"The first {r.AdvancePerTable} at each table go on, down to a final table.", $"每桌前 {r.AdvancePerTable} 名晉級，直至剩下決賽桌。", $"各卓の上位{r.AdvancePerTable}人が勝ち上がり、最後の1卓が決勝です。");
        yield return r.Ranking == RankingRule.TotalScore
            ? L.H("Ranked by total score.", "按總分排名。", "順位は合計点で決まります。")
            : L.H("Ranked by how far you get, and in the final by place at the table.", "按晉級輪次排名，決賽按桌上名次。", "順位は勝ち残った順、決勝は卓の着順で決まります。");
        if (r.RoundMinutes is { } minutes)
            yield return r.ExtraHands == 0
                ? L.H($"{minutes} minutes a round; when time is up, finish the hand.", $"每輪 {minutes} 分鐘；時間到便打完該局。", $"1回戦{minutes}分。時間になったらその局で終了です。")
                : L.H($"{minutes} minutes a round; when time is up, finish the hand and play {r.ExtraHands} more.", $"每輪 {minutes} 分鐘；時間到便打完該局，再打 {r.ExtraHands} 局。", $"1回戦{minutes}分。時間になったらその局のあと{r.ExtraHands}局打って終了です。");
    }

    /// <summary>A player's starting seat: "East" / 東.</summary>
    public static string Seat(Lang L, int seat) => L.WindName((Wind)seat);

    /// <summary>"Table 3".</summary>
    public static MarkupString Table(Lang L, int number) => L.H($"Table {number}", $"第 {number} 桌", $"{number}卓");
}
