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
    public static MarkupString Round(Lang L, Tournament t, TournamentRound r) => Round(L, t, r.Number, r.Elimination, r.Final);

    public static MarkupString Round(Lang L, Tournament t, int number, bool elimination, bool final)
    {
        if (final) return L.H("Final", "決賽", "決勝");
        if (!elimination) return L.H($"Round {number} of {t.Rules.Rounds}", $"第 {number}／{t.Rules.Rounds} 輪", $"第{number}回戦／全{t.Rules.Rounds}回戦");
        var n = number - (t.Rules.HasRoundRobin ? t.Rules.Rounds : 0);
        return L.H($"Elimination round {n}", $"淘汰賽第 {n} 輪", $"決勝トーナメント{n}回戦");
    }

    /// <summary>"1st", "2nd", "11th", "23rd".</summary>
    public static string Ordinal(int n) => n + ((n % 100) is >= 11 and <= 13 ? "th" : (n % 10) switch { 1 => "st", 2 => "nd", 3 => "rd", _ => "th" });

    /// <summary>"Biggest hand", "2nd biggest hand".</summary>
    public static MarkupString Biggest(Lang L, int place) => place == 1
        ? L.H("Biggest hand of the tournament", "全場最大的一手牌", "大会で一番高い手")
        : L.H($"{Ordinal(place)} biggest hand", $"第 {place} 大的一手牌", $"高い手 第{place}位");

    /// <summary>What the organizer called the break, or just "Break".</summary>
    public static MarkupString Break(Lang L, RoundBreak b) => b.Name is { } name ? L.H(name, name, name) : L.H("Break", "休息", "休憩");

    /// <summary>One wording in each language, to build longer ones from without mixing the languages up.</summary>
    private readonly record struct Words(string En, string Zh, string Ja)
    {
        public MarkupString In(Lang L) => L.H(En, Zh, Ja);
    }

    /// <summary>"45 min", "1 h 30 min".</summary>
    public static MarkupString Length(Lang L, int minutes) => Length(minutes).In(L);

    private static Words Length(int minutes)
    {
        var (h, m) = (minutes / 60, minutes % 60);
        return new(h == 0 ? $"{m} min" : m == 0 ? $"{h} h" : $"{h} h {m} min",
            h == 0 ? $"{m} 分鐘" : m == 0 ? $"{h} 小時" : $"{h} 小時 {m} 分", h == 0 ? $"{m}分" : m == 0 ? $"{h}時間" : $"{h}時間{m}分");
    }

    private static Words GameLength(RulesetKind ruleset, int rounds) => (ruleset, rounds) switch
    {
        (RulesetKind.Japanese, 1) => new("East round only", "東風戰", "東風戦"),
        (RulesetKind.Japanese, 2) => new("East and South", "東南戰", "東南戦"),
        _ => new(rounds == 1 ? "1 wind round a game" : $"{rounds} wind rounds a game", $"每局打 {rounds} 圈", $"1対局{rounds}場"),
    };

    /// <summary>"East and South", "4 wind rounds a game", as plain text.</summary>
    public static string GameLength(Lang L, RulesetKind ruleset, int rounds) =>
        GameLength(ruleset, rounds) is var w ? L.T(w.En, w.Zh, w.Ja) : "";

    /// <summary>"no clock, East and South"; <paramref name="extra"/> adds the hands after time.</summary>
    private static Words Describe(TournamentRules r, RoundLength length, bool extra = false)
    {
        List<Words> parts = [length.Minutes is { } minutes ? Length(minutes) : new("no clock", "不計時", "時計なし")];
        if (extra && length is { Minutes: not null, ExtraHands: > 0 and var n }) parts.Add(new($"then {n} more after the hand", $"時間到後打完該局再打 {n} 局", $"時間後はその局のあと{n}局"));
        if (length.GameRounds is { } rounds) parts.Add(GameLength(r.Game.Ruleset, rounds));
        return new(string.Join(", ", parts.Select(p => p.En)), string.Join("，", parts.Select(p => p.Zh)), string.Join("、", parts.Select(p => p.Ja)));
    }

    /// <summary>"This round: no clock", for a round unlike the others; else null.</summary>
    public static MarkupString? OwnLength(Lang L, Tournament t)
    {
        if (t.Current is not { State: not RoundState.Finished } round || t.LengthOf(round) is var length && length == t.Rules.UsualLength) return null;
        var what = Describe(t.Rules, length);
        return L.H($"This round: {what.En}", $"本輪：{what.Zh}", $"この回戦：{what.Ja}");
    }

    public static MarkupString Stage(Lang L, Tournament t) => t switch
    {
        { IsOver: true } => L.H("Final standings", "最終排名", "最終順位"),
        { Current: null } => L.H("Players are entering", "報名中", "受付中"),
        { Break: { } rest, Current.State: RoundState.Finished } => Break(L, rest.Break),
        { Current: { State: RoundState.Finished, Elimination: false } r } => L.H($"Standings after round {r.Number} of {t.Rules.Rounds}", $"第 {r.Number}／{t.Rules.Rounds} 輪後排名", $"第{r.Number}回戦終了時の順位／全{t.Rules.Rounds}回戦"),
        { Current: { State: RoundState.Finished } r } => L.H($"Standings after round {r.Number}", $"第 {r.Number} 輪後排名", $"第{r.Number}回戦終了時の順位"),
        { Current: { } r } => Round(L, t, r),
    };

    /// <summary>Tournament points kept in tenths: "+52.3" in riichi, "+120" chips in Zung Jung, "4" place points.</summary>
    public static string Points(Tournament t, int tenths) =>
        t.Rules.PlacePoints is not null ? PlacePoints(tenths) : Score(t, tenths);

    /// <summary>"4", "3.5", "−1".</summary>
    private static string PlacePoints(int tenths) => (tenths / 10m).ToString("#,0.#;−#,0.#;0", CultureInfo.InvariantCulture);

    /// <summary>The score itself, also where place points count.</summary>
    public static string Score(Tournament t, int tenths) =>
        t.Rules.Game.Ruleset == RulesetKind.Japanese
            ? (tenths / 10m).ToString("+0.0;−0.0;0.0", CultureInfo.InvariantCulture)
            : (tenths / 10).ToString("+#,0;−#,0;0", CultureInfo.InvariantCulture);

    public static MarkupString Format(Lang L, TournamentFormat format) => Format(format).In(L);

    private static Words Format(TournamentFormat format) => format switch
    {
        TournamentFormat.RoundRobin => new("Round robin", "循環賽", "総当たり（予選のみ）"),
        TournamentFormat.RoundRobinThenElimination => new("Round robin, then elimination", "循環賽，再淘汰賽", "予選のあと決勝トーナメント"),
        _ => new("Elimination", "淘汰賽", "勝ち抜き戦"),
    };

    /// <summary>"Round robin · 4 rounds".</summary>
    public static MarkupString FormatNote(Lang L, TournamentRules r)
    {
        var f = Format(r.Format);
        var by = r.PlacePoints is null ? new Words("", "", "") : new(" · place points", "・名次分", "・順位点");
        return r.HasRoundRobin
            ? L.H($"{f.En} · {(r.Rounds == 1 ? "1 round" : $"{r.Rounds} rounds")}{by.En}", $"{f.Zh}・{r.Rounds} 輪{by.Zh}", $"{f.Ja}・{r.Rounds}回戦{by.Ja}")
            : L.H($"{f.En}{by.En}", $"{f.Zh}{by.Zh}", $"{f.Ja}{by.Ja}");
    }

    /// <summary>"90 min a round · breaks: 2".</summary>
    public static MarkupString ClockNote(Lang L, TournamentRules r)
    {
        var n = r.Schedule.Breaks.Count;
        var breaks = n == 0 ? new Words("", "", "") : new($" · breaks: {n}", $"・休息 {n} 次", $"・休憩{n}回");
        if (Own(r).Count is > 0 and var own) breaks = new($" · different rounds: {own}{breaks.En}", $"・另設長度 {own} 項{breaks.Zh}", $"・個別の長さ{own}件{breaks.Ja}");
        if (r.CarryOvers is { Count: > 0 } carry)
        {
            var kept = string.Join(", ", carry.Select(c => $"{c.Percent}%"));
            breaks = new($"{breaks.En} · carry-over: {kept}", $"{breaks.Zh}・保留分數 {kept}", $"{breaks.Ja}・持ち越し{kept}");
        }
        if (r.RoundMinutes is not { } minutes) return L.H("No clock" + breaks.En, "不計時" + breaks.Zh, "時計なし" + breaks.Ja);
        var length = Length(minutes);
        return L.H($"{length.En} a round{breaks.En}", $"每輪 {length.Zh}{breaks.Zh}", $"1回戦{length.Ja}{breaks.Ja}");
    }

    /// <summary>When big hands are shown: "Breaks · Rounds · Final top 3".</summary>
    public static MarkupString ShowcaseNote(Lang L, HandShowcase s)
    {
        List<Words> when = [];
        if (s.DuringBreaks) when.Add(new("Breaks", "休息時", "休憩中"));
        if (s.DuringRounds) when.Add(new("Rounds", "對局中", "対局中"));
        if (s.AtEnd > 0) when.Add(new($"Final top {s.AtEnd}", $"賽後最大 {s.AtEnd} 手", $"終了後トップ{s.AtEnd}"));
        return when.Count == 0 ? L.H("Off", "關閉", "オフ")
            : L.H(string.Join(" · ", when.Select(w => w.En)), string.Join("・", when.Select(w => w.Zh)), string.Join("・", when.Select(w => w.Ja)));
    }

    public static MarkupString Background(Lang L, ScreenBackground background) => background switch
    {
        ScreenBackground.Red => L.H("Dark red", "深紅", "深紅"),
        ScreenBackground.Navy => L.H("Navy", "深藍", "紺"),
        ScreenBackground.Ink => L.H("Ink wash", "水墨", "水墨画"),
        ScreenBackground.Gold => L.H("Gold clouds", "金雲", "金雲"),
        ScreenBackground.Tiles => L.H("Mahjong tiles", "麻雀牌", "麻雀牌"),
        _ => L.H("Green felt", "綠色桌布", "緑のマット"),
    };

    /// <summary>Its look in css/screens.css.</summary>
    public static string BackgroundClass(ScreenBackground background) => background switch
    {
        ScreenBackground.Red => "screen-red",
        ScreenBackground.Navy => "screen-navy",
        ScreenBackground.Ink => "screen-ink",
        ScreenBackground.Gold => "screen-gold",
        ScreenBackground.Tiles => "screen-tiles",
        _ => "screen-green",
    };

    /// <summary>Text already in the chosen language, made safe to show as markup.</summary>
    public static MarkupString Plain(string text) => new(System.Net.WebUtility.HtmlEncode(text));

    /// <summary>The lengths of their own that count: a final only where there is one.</summary>
    private static List<RoundPlan> Own(TournamentRules r) => [.. r.Schedule.Rounds.Where(p => p.For == PlannedRounds.One || r.HasElimination)];

    /// <summary>What the rules mean for the players, in a sentence or two.</summary>
    public static IEnumerable<MarkupString> Summary(Lang L, TournamentRules r)
    {
        if (r.HasRoundRobin)
            yield return r.Rounds == 1 ? L.H("1 round.", "共 1 輪。", "1回戦のみ。")
                : L.H($"{r.Rounds} rounds, with new opponents each time as far as possible.", $"共 {r.Rounds} 輪，盡量每輪遇上不同對手。", $"全{r.Rounds}回戦。できるだけ毎回違う相手と当たります。");
        if (r.Format == TournamentFormat.RoundRobinThenElimination)
            yield return L.H($"The best {r.Qualifiers} go on to the elimination rounds.", $"前 {r.Qualifiers} 名晉級淘汰賽。", $"上位{r.Qualifiers}人が決勝トーナメントへ進みます。");
        if (r.HasElimination)
            yield return r.Elimination == EliminationRule.LowestTotals
                ? L.H($"After each elimination round, at least the {r.OutPerRound} lowest totals go out, down to a final table.", $"每輪淘汰賽後，累積分數最低的至少 {r.OutPerRound} 人出局，直至剩下決賽桌。", $"各回戦のあと、合計点の下位{r.OutPerRound}人以上が敗退し、最後の1卓が決勝です。")
                : L.H($"The first {r.AdvancePerTable} at each table go on, down to a final table.", $"每桌前 {r.AdvancePerTable} 名晉級，直至剩下決賽桌。", $"各卓の上位{r.AdvancePerTable}人が勝ち上がり、最後の1卓が決勝です。");
        if (r.HasElimination && r.Elimination == EliminationRule.RoundPlacing)
            yield return r.Game.TiesShared
                ? L.H("If players tie for the last such place at a table, the organizer decides who goes on.", "如同桌玩家在最後的晉級名次同分，由主辦決定誰晉級。", "卓の最後の進出順位で同点の場合は、だれが進出するかを主催者が決めます。")
                : L.H("If players tie at a table, the seat that dealt first places higher.", "同桌同分時，先做莊者名次較高。", "卓で同点の場合は、起家に近い方が上位です。");
        if (r.HasElimination)
            yield return L.H("If players are level on everything at the cut, the organizer decides who advances.", "如晉級位的玩家各項成績完全相同，由主辦決定誰晉級。", "進出ラインですべての成績が並んだ場合は、だれが進出するかを主催者が決めます。");
        if (r.PlacePoints is { Count: GameSession.PlayerCount } places)
        {
            string[] p = [.. places.Select(PlacePoints)];
            yield return L.H($"Place points at each table, 1st to 4th: {p[0]}, {p[1]}, {p[2]}, {p[3]}. Players level on score share them.", $"每桌第一至第四名的名次分：{p[0]}、{p[1]}、{p[2]}、{p[3]}。同分者平分。", $"各卓1位から4位の順位点：{p[0]}・{p[1]}・{p[2]}・{p[3]}。同点なら分け合います。");
        }
        yield return r.Ranking == RankingRule.TotalScore && r.PlacePoints is not null
            ? L.H("Ranked by total place points, then by total score. Penalties come off the score.", "先按名次分總和排名，再按總得分。罰分從得分扣除。", "順位は順位点の合計、次に得点の合計で決まります。罰符は得点から引かれます。")
            : r.Ranking == RankingRule.TotalScore
            ? L.H("Ranked by total score.", "按總分排名。", "順位は合計点で決まります。")
            : L.H("Ranked by how far you get, and in the final by place at the table.", "按晉級輪次排名，決賽按桌上名次。", "順位は勝ち残った順、決勝は卓の着順で決まります。");
        foreach (var (round, percent) in r.CarryOvers)
        {
            var after = r.Format == TournamentFormat.RoundRobinThenElimination && round == r.Rounds
                ? new Words("After the round robin", "循環賽後", "予選のあと") : new($"After round {round}", $"第 {round} 輪後", $"{round}回戦のあと");
            yield return (percent == 0
                ? new Words($"{after.En}, everyone starts again from 0 points.", $"{after.Zh}，所有人由 0 分重新開始。", $"{after.Ja}、全員0ポイントから再開します。")
                : new($"{after.En}, points so far are added up and {percent}% of them carry over.", $"{after.Zh}，至今分數加總後保留 {percent}%。", $"{after.Ja}、それまでの合計の{percent}%を持ち越します。")).In(L);
        }
        if (r.RoundMinutes is { } minutes)
            yield return r.ExtraHands == 0
                ? L.H($"{minutes} minutes a round; when time is up, finish the hand.", $"每輪 {minutes} 分鐘；時間到便打完該局。", $"1回戦{minutes}分。時間になったらその局で終了です。")
                : L.H($"{minutes} minutes a round; when time is up, finish the hand and play {r.ExtraHands} more.", $"每輪 {minutes} 分鐘；時間到便打完該局，再打 {r.ExtraHands} 局。", $"1回戦{minutes}分。時間になったらその局のあと{r.ExtraHands}局打って終了です。");
        foreach (var plan in Own(r))
        {
            var what = Describe(r, plan.Length, extra: true);
            var which = plan.For switch
            {
                PlannedRounds.Final => new Words("Final", "決賽", "決勝"),
                PlannedRounds.Elimination => new("Elimination rounds", "淘汰賽", "決勝トーナメント"),
                _ => new($"Round {plan.Round}", $"第 {plan.Round} 輪", $"{plan.Round}回戦"),
            };
            yield return new Words($"{which.En}: {what.En}" + ".", $"{which.Zh}：{what.Zh}。", $"{which.Ja}：{what.Ja}。").In(L);
        }
    }

    /// <summary>A player's starting seat: "East" / 東.</summary>
    public static MarkupString Seat(Lang L, int seat) => L.H(((Wind)seat).ToString(), Lang.WindChar((Wind)seat), Lang.WindChar((Wind)seat));

    /// <summary>"Table 3".</summary>
    public static MarkupString Table(Lang L, int number) => L.H($"Table {number}", $"第 {number} 桌", $"{number}卓");
}
