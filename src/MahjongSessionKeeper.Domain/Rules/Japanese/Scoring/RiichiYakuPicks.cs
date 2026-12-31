using MahjongSessionKeeper.Domain.Rules.ZungJung.Scoring;

namespace MahjongSessionKeeper.Domain.Rules.Japanese.Scoring;

/// <summary>
/// Scores a riichi hand from the yaku ticked, with the fu given, instead of from its tiles. Knows which yaku can't be in
/// one hand, so the picks make sense together. The local yaku and renhou aren't among them.
/// </summary>
public static class RiichiYakuPicks
{
    /// <summary>The yaku to pick from: menzen tsumo is left out, as a closed tsumo always has it.</summary>
    public static IReadOnlyList<YakuInfo> Choices(bool selfDrawn, bool open, JapaneseSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return
        [
            .. RiichiYaku.All.Where(y =>
                y != RiichiYaku.MenzenTsumo && y != RiichiYaku.Renhou
                && (open ? y.OpenHan > 0 : y.ClosedHan > 0)
                && !(open && y == RiichiYaku.Tanyao && !settings.OpenTanyao)
                && !(selfDrawn ? RonOnly : TsumoOnly).Contains(y)
                // Without double yakuman these are the same as the plain ones.
                && (settings.DoubleYakuman || !Doubles.Contains(y))),
        ];
    }

    private static readonly HashSet<YakuInfo> TsumoOnly = [RiichiYaku.Haitei, RiichiYaku.Rinshan, RiichiYaku.Tenhou, RiichiYaku.Chiihou];
    private static readonly HashSet<YakuInfo> RonOnly = [RiichiYaku.Houtei, RiichiYaku.Chankan];
    private static readonly HashSet<YakuInfo> Doubles = [RiichiYaku.Kokushi13, RiichiYaku.SuuankouTanki, RiichiYaku.JunseiChuuren];

    /// <summary>The fu that go with these yaku whatever the tiles; null when they depend on the hand.</summary>
    public static int? FixedFu(IReadOnlyCollection<YakuInfo> picks, bool selfDrawn) =>
        picks.Contains(RiichiYaku.Chiitoitsu) ? 25
        : picks.Contains(RiichiYaku.Pinfu) ? selfDrawn ? 20 : 30
        : null;

    /// <summary>The picks after ticking or unticking one: those it can't go with are dropped, and ippatsu brings riichi along.</summary>
    public static IReadOnlyList<YakuInfo> Toggle(IReadOnlyCollection<YakuInfo> picks, YakuInfo yaku, JapaneseSettings settings)
    {
        ArgumentNullException.ThrowIfNull(picks);
        ArgumentNullException.ThrowIfNull(settings);
        var next = picks.ToList();
        if (!next.Remove(yaku))
        {
            next.RemoveAll(p => !Compatible(p, yaku) || (p.IsYakuman && yaku.IsYakuman && !settings.StackYakuman));
            next.Add(yaku);
            if (yaku == RiichiYaku.Ippatsu && !next.Any(IsRiichi)) next.Add(RiichiYaku.Riichi);
        }
        if (!next.Any(IsRiichi)) next.Remove(RiichiYaku.Ippatsu);
        return next;
    }

    private static bool IsRiichi(YakuInfo y) => y == RiichiYaku.Riichi || y == RiichiYaku.DoubleRiichi;

    /// <summary>The score of these picks: as a hand with their tiles would score.</summary>
    /// <param name="dora">All the dora: ura dora, red fives and Norths set aside too.</param>
    /// <param name="dealer">Whose hand it is; null for either. A win on the first draw is tenhou for the dealer and chiihou for the others, whichever was ticked.</param>
    public static RiichiScore Score(IReadOnlyCollection<YakuInfo> picks, bool selfDrawn, bool open, int dora, int fu, JapaneseSettings settings, bool? dealer = null)
    {
        ArgumentNullException.ThrowIfNull(picks);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentOutOfRangeException.ThrowIfNegative(dora);
        if (dealer is { } east)
            picks = [.. picks.Select(y => y == RiichiYaku.Tenhou || y == RiichiYaku.Chiihou ? east ? RiichiYaku.Tenhou : RiichiYaku.Chiihou : y)];
        // In the order a score lists them.
        var yaku = RiichiYaku.All.Where(picks.Contains).ToList();

        var yakuman = yaku.Where(y => y.IsYakuman).Select(y => new ScoredPattern(RiichiScore.YakumanKind, y.Name, settings.DoubleYakuman ? y.Yakuman : 1)).ToList();
        if (yakuman.Count > 0)
        {
            var count = settings.StackYakuman ? yakuman.Sum(y => y.Value) : yakuman.Max(y => y.Value);
            return new RiichiScore(yakuman, new RiichiValue(0, 0, count), 8000 * count, RiichiLimit.Yakuman, null);
        }

        if (selfDrawn && !open) yaku.Insert(yaku.TakeWhile(y => IsRiichi(y) || y == RiichiYaku.Ippatsu).Count(), RiichiYaku.MenzenTsumo);
        if (yaku.Count == 0) return new RiichiScore([], new RiichiValue(0, fu), 0, RiichiLimit.None, null);

        var lines = yaku.Select(y => new ScoredPattern(RiichiScore.YakuKind, y.Name, open ? y.OpenHan : y.ClosedHan)).ToList();
        if (dora > 0) lines.Add(new(RiichiScore.DoraKind, RiichiYaku.Dora, dora, dora));
        var value = new RiichiValue(lines.Sum(l => l.Value), FixedFu(picks, selfDrawn) ?? fu);
        return new RiichiScore(lines, value, RiichiPoints.BasePoints(value, settings), RiichiPoints.Limit(value, settings), null);
    }

    // ---- Which yaku can be in one hand ----

    private static readonly YakuInfo[] ValueSets = [RiichiYaku.SeatWind, RiichiYaku.RoundWind, RiichiYaku.WhiteDragon, RiichiYaku.GreenDragon, RiichiYaku.RedDragon];

    /// <summary>Yaku that need three sets which aren't runs.</summary>
    private static readonly YakuInfo[] ThreeTriplets = [RiichiYaku.Toitoi, RiichiYaku.Sanankou, RiichiYaku.SanshokuDoukou, RiichiYaku.Sankantsu];

    private static readonly HashSet<(YakuInfo, YakuInfo)> Apart = Build();

    /// <summary>Whether two yaku can be in one hand. A yakuman goes only with another yakuman.</summary>
    public static bool Compatible(YakuInfo a, YakuInfo b) =>
        a == b || (a.IsYakuman == b.IsYakuman && !Apart.Contains((a, b)) && !Apart.Contains((b, a)));

    private static HashSet<(YakuInfo, YakuInfo)> Build()
    {
        var apart = new HashSet<(YakuInfo, YakuInfo)>();
        void Never(YakuInfo a, params IEnumerable<YakuInfo> others)
        {
            foreach (var b in others) apart.Add((a, b));
        }

        Never(RiichiYaku.Riichi, RiichiYaku.DoubleRiichi);
        Never(RiichiYaku.Haitei, RiichiYaku.Rinshan);
        Never(RiichiYaku.Houtei, RiichiYaku.Chankan);
        // Any call or kong ends ippatsu.
        Never(RiichiYaku.Ippatsu, RiichiYaku.Rinshan);

        Never(RiichiYaku.Pinfu, [.. ValueSets, .. ThreeTriplets, RiichiYaku.Shousangen, RiichiYaku.Honroutou, RiichiYaku.Chiitoitsu, RiichiYaku.Rinshan]);
        Never(RiichiYaku.Chiitoitsu, [.. ValueSets, .. ThreeTriplets, RiichiYaku.Shousangen, RiichiYaku.Iipeikou, RiichiYaku.Ryanpeikou,
            RiichiYaku.SanshokuDoujun, RiichiYaku.Ittsu, RiichiYaku.Chanta, RiichiYaku.Junchan, RiichiYaku.Rinshan, RiichiYaku.Chankan]);
        Never(RiichiYaku.Iipeikou, [.. ThreeTriplets, RiichiYaku.Ryanpeikou, RiichiYaku.Honroutou]);
        Never(RiichiYaku.Ryanpeikou, [.. ValueSets, .. ThreeTriplets, RiichiYaku.Shousangen, RiichiYaku.Honroutou, RiichiYaku.SanshokuDoujun,
            RiichiYaku.Ittsu, RiichiYaku.Rinshan]);
        Never(RiichiYaku.Tanyao, [.. ValueSets, RiichiYaku.Shousangen, RiichiYaku.Ittsu, RiichiYaku.Chanta, RiichiYaku.Junchan, RiichiYaku.Honroutou, RiichiYaku.Honitsu]);
        Never(RiichiYaku.SanshokuDoujun, [.. ThreeTriplets, RiichiYaku.Shousangen, RiichiYaku.Ittsu, RiichiYaku.Honroutou, RiichiYaku.Honitsu, RiichiYaku.Chinitsu]);
        Never(RiichiYaku.Ittsu, [.. ThreeTriplets, RiichiYaku.Shousangen, RiichiYaku.Chanta, RiichiYaku.Junchan, RiichiYaku.Honroutou]);
        Never(RiichiYaku.Chanta, RiichiYaku.Junchan, RiichiYaku.Toitoi, RiichiYaku.Honroutou, RiichiYaku.Chinitsu);
        Never(RiichiYaku.Junchan, [.. ValueSets, RiichiYaku.Shousangen, RiichiYaku.Toitoi, RiichiYaku.Honroutou, RiichiYaku.Honitsu]);
        Never(RiichiYaku.SanshokuDoukou, RiichiYaku.Shousangen, RiichiYaku.Honitsu, RiichiYaku.Chinitsu);
        Never(RiichiYaku.Chinitsu, [.. ValueSets, RiichiYaku.Shousangen, RiichiYaku.Honitsu, RiichiYaku.Honroutou]);

        // Yakuman: the thirteen orphans and the nine gates are whole hands; the rest leave little room beside each other.
        YakuInfo[] kokushi = [RiichiYaku.Kokushi, RiichiYaku.Kokushi13];
        YakuInfo[] gates = [RiichiYaku.Chuuren, RiichiYaku.JunseiChuuren];
        YakuInfo[] winds = [RiichiYaku.Shousuushii, RiichiYaku.Daisuushii];
        YakuInfo[] shapes = [RiichiYaku.Suuankou, RiichiYaku.SuuankouTanki, RiichiYaku.Daisangen, .. winds, RiichiYaku.Tsuuiisou,
            RiichiYaku.Ryuuiisou, RiichiYaku.Chinroutou, RiichiYaku.Suukantsu];
        foreach (var k in kokushi) Never(k, [.. shapes, .. gates]);
        foreach (var g in gates) Never(g, shapes);
        Never(RiichiYaku.Kokushi, RiichiYaku.Kokushi13);
        Never(RiichiYaku.Chuuren, RiichiYaku.JunseiChuuren);
        Never(RiichiYaku.Suuankou, RiichiYaku.SuuankouTanki);
        Never(RiichiYaku.Shousuushii, RiichiYaku.Daisuushii);
        Never(RiichiYaku.Tenhou, RiichiYaku.Chiihou, RiichiYaku.Suukantsu);
        Never(RiichiYaku.Chiihou, RiichiYaku.Suukantsu);
        Never(RiichiYaku.Daisangen, [.. winds, RiichiYaku.Ryuuiisou, RiichiYaku.Chinroutou]);
        foreach (var w in winds) Never(w, RiichiYaku.Ryuuiisou, RiichiYaku.Chinroutou);
        Never(RiichiYaku.Tsuuiisou, RiichiYaku.Ryuuiisou, RiichiYaku.Chinroutou);
        Never(RiichiYaku.Ryuuiisou, RiichiYaku.Chinroutou);
        return apart;
    }
}
