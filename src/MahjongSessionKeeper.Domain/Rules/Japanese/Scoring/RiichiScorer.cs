using MahjongSessionKeeper.Domain.Rules.ZungJung.Scoring;
using MahjongSessionKeeper.Domain.Sessions;
using MahjongSessionKeeper.Domain.Tiles;

namespace MahjongSessionKeeper.Domain.Rules.Japanese.Scoring;

/// <summary>The score of a riichi hand: its yaku and dora, han and fu, and its points.</summary>
/// <param name="Yaku">Each yaku with its han (Number "yaku"), or yakuman with how many (Number "yakuman"), then
/// the dora (Number "dora", Value the han, Count how many).</param>
/// <param name="Note">Why the hand can't win (no yaku), or how a limit applied.</param>
public sealed record RiichiScore(IReadOnlyList<ScoredPattern> Yaku, RiichiValue Value, int BasePoints, RiichiLimit Limit, string? Note)
{
    /// <summary>False when the hand has no yaku: dora alone don't make a win.</summary>
    public bool IsValid => Yaku.Any(y => y.Number is YakuKind or YakumanKind);

    public const string YakuKind = "yaku";
    public const string YakumanKind = "yakuman";
    public const string DoraKind = "dora";

    /// <summary>The yaku as recorded names, e.g. "Riichi", "Dora ×2".</summary>
    public IEnumerable<string> Names => Yaku.Select(y => y.Count > 1 ? $"{y.Name} ×{y.Count}" : y.Name);
}

/// <summary>A riichi hand together with its score.</summary>
public sealed record ScoredRiichiHand(RiichiHand Hand, RiichiScore Score);

/// <summary>
/// Scores a hand under Japanese riichi rules. Where the hand can be read more than one way (which group the
/// winning tile completed included), the reading worth most is used.
/// </summary>
public static class RiichiScorer
{
    public static RiichiScore Score(RiichiHand hand, JapaneseSettings settings)
    {
        ArgumentNullException.ThrowIfNull(hand);
        ArgumentNullException.ThrowIfNull(settings);
        var errors = hand.Validate();
        if (errors.Count > 0) throw new ArgumentException(string.Join(" ", errors), nameof(hand));

        RiichiScore? best = null;
        foreach (var reading in Readings(hand))
        {
            var score = ScoreReading(hand, reading, settings);
            if (best is null || Better(score, best)) best = score;
        }
        if (best is null) throw new ArgumentException("These tiles don't make a winning hand.", nameof(hand));

        // Renhou is a mangan on its own: it doesn't add to other yaku or dora, so it counts only when worth more.
        if (hand.Bonuses.HasFlag(RiichiBonus.Renhou) && settings.Renhou && best.BasePoints < 2000)
            best = new RiichiScore([new(RiichiScore.YakuKind, RiichiYaku.Renhou.Name, 5)], new RiichiValue(5, 30), 2000, RiichiLimit.Mangan,
                "Renhou is a mangan; it doesn't add to other yaku or dora.");
        return best;
    }

    /// <summary>How the best reading groups the concealed tiles (null for Kokushi, or when the tiles don't win).</summary>
    public static HandReading? BestReading(RiichiHand hand, JapaneseSettings settings)
    {
        ArgumentNullException.ThrowIfNull(hand);
        if (hand.Validate().Count > 0) return null;
        (RiichiScore Score, Reading Reading)? best = null;
        foreach (var reading in Readings(hand))
        {
            var score = ScoreReading(hand, reading, settings);
            if (best is null || Better(score, best.Value.Score)) best = (score, reading);
        }
        if (best is not { } b || b.Reading.Kind == Shape.Kokushi) return null;
        var r = b.Reading;
        if (r.Kind == Shape.SevenPairs)
        {
            var pairs = r.Pairs.Select(p => (IReadOnlyList<Tile>)[p, p]).ToList();
            return new HandReading(pairs, Math.Max(0, r.Pairs.IndexOf(hand.WinningTile)));
        }
        var groups = r.Sets.Where(s => !s.Declared).Select(s => (IReadOnlyList<Tile>)s.Tiles.ToList()).ToList();
        groups.Add([r.Pair, r.Pair]);
        var winning = r.WinningSet is { } w ? r.Sets.Where(s => !s.Declared).ToList().IndexOf(w) : groups.Count - 1;
        return new HandReading(groups, Math.Max(0, winning));
    }

    public static bool IsComplete(RiichiHand hand) => hand.Validate().Count == 0 && Readings(hand).Any();

    /// <summary>
    /// The tiles that complete a hand one tile short: the tiles it waits on. A tile already held four times
    /// can't be the one.
    /// </summary>
    public static IReadOnlyList<Tile> WinningTiles(IReadOnlyList<Tile> concealed, IReadOnlyList<Meld> melds, bool threePlayers = false)
    {
        ArgumentNullException.ThrowIfNull(concealed);
        ArgumentNullException.ThrowIfNull(melds);
        if (concealed.Count != 13 - 3 * melds.Count) return [];
        var held = concealed.Concat(melds.SelectMany(m => m.Tiles)).ToList();
        return Tile.All
            .Where(t => held.Count(h => h == t) < 4)
            .Where(t => IsComplete(new RiichiHand([.. concealed, t], melds, t, true, Wind.East, Wind.East, ThreePlayers: threePlayers)))
            .ToList();
    }

    private static bool Better(RiichiScore a, RiichiScore b)
    {
        if (a.IsValid != b.IsValid) return a.IsValid;
        if (a.BasePoints != b.BasePoints) return a.BasePoints > b.BasePoints;
        // A real yakuman goes before one counted from 13 han: it pays the same, but may earn chips or make someone liable.
        if (a.Value.Yakuman != b.Value.Yakuman) return a.Value.Yakuman > b.Value.Yakuman;
        if (a.Value.Han != b.Value.Han) return a.Value.Han > b.Value.Han;
        return a.Value.Fu > b.Value.Fu;
    }

    // ---- Readings ----

    private enum Shape { Regular, SevenPairs, Kokushi }

    /// <summary>A set in a reading. Concealed: drawn by the winner (a triplet completed by ron is not).</summary>
    private sealed record Set(MeldKind Kind, Tile First, bool Concealed, bool Declared)
    {
        public bool IsTriplet => Kind != MeldKind.Chow;
        public bool IsKong => Kind == MeldKind.Kong;
        public IEnumerable<Tile> Tiles => Kind == MeldKind.Chow
            ? [First, new Tile(First.Index + 1), new Tile(First.Index + 2)]
            : Enumerable.Repeat(First, Kind == MeldKind.Kong ? 4 : 3);
        public bool HasTerminalOrHonor => Tiles.Any(t => t.IsTerminalOrHonor);
    }

    private enum Wait { Ryanmen, Kanchan, Penchan, Shanpon, Tanki }

    private sealed record Reading(Shape Kind, IReadOnlyList<Set> Sets, Tile Pair, Set? WinningSet, Wait Wait, List<Tile> Pairs);

    private static int[] Counts(IEnumerable<Tile> tiles)
    {
        var counts = new int[Tile.KindCount];
        foreach (var t in tiles) counts[t.Index]++;
        return counts;
    }

    private static IEnumerable<Reading> Readings(RiichiHand hand)
    {
        var counts = Counts(hand.ConcealedTiles);
        var win = hand.WinningTile;
        if (counts[win.Index] == 0) yield break;

        if (hand.Melds.Count == 0)
        {
            if (IsKokushi(counts)) yield return new Reading(Shape.Kokushi, [], win, null, Wait.Tanki, []);
            if (counts.All(c => c is 0 or 2) && counts.Count(c => c == 2) == 7)
                yield return new Reading(Shape.SevenPairs, [], win, null, Wait.Tanki,
                    [.. Enumerable.Range(0, Tile.KindCount).Where(i => counts[i] == 2).Select(i => new Tile(i))]);
        }

        var declared = hand.Melds.Select(m => new Set(m.Kind, m.First, m.Concealed, Declared: true)).ToList();
        for (var p = 0; p < Tile.KindCount; p++)
        {
            if (counts[p] < 2) continue;
            counts[p] -= 2;
            foreach (var sets in Split(counts, 0))
            {
                var pair = new Tile(p);
                var all = declared.Concat(sets).ToList();
                if (pair == win) yield return new Reading(Shape.Regular, all, pair, null, Wait.Tanki, []);
                var seen = new HashSet<(MeldKind, Tile, Wait)>();
                foreach (var set in sets)
                {
                    if (!set.Tiles.Contains(win)) continue;
                    Wait wait;
                    if (set.IsTriplet) wait = Wait.Shanpon;
                    else if (win.Index == set.First.Index + 1) wait = Wait.Kanchan;
                    else if ((set.First.Rank == 1 && win.Rank == 3) || (set.First.Rank == 7 && win.Rank == 7)) wait = Wait.Penchan;
                    else wait = Wait.Ryanmen;
                    if (!seen.Add((set.Kind, set.First, wait))) continue;
                    // A triplet completed by a discard counts as open (minkou) for fu and concealed-triplet yaku.
                    var winning = set.IsTriplet && !hand.SelfDrawn ? set with { Concealed = false } : set;
                    var withWin = all.Select(s => ReferenceEquals(s, set) ? winning : s).ToList();
                    yield return new Reading(Shape.Regular, withWin, pair, winning, wait, []);
                }
            }
            counts[p] += 2;
        }
    }

    private static IEnumerable<List<Set>> Split(int[] counts, int start)
    {
        var i = start;
        while (i < Tile.KindCount && counts[i] == 0) i++;
        if (i == Tile.KindCount)
        {
            yield return [];
            yield break;
        }
        var tile = new Tile(i);
        if (counts[i] >= 3)
        {
            counts[i] -= 3;
            foreach (var rest in Split(counts, i)) yield return [new Set(MeldKind.Pung, tile, true, false), .. rest];
            counts[i] += 3;
        }
        if (tile.IsNumber && tile.Rank <= 7 && counts[i + 1] > 0 && counts[i + 2] > 0)
        {
            counts[i]--; counts[i + 1]--; counts[i + 2]--;
            foreach (var rest in Split(counts, i)) yield return [new Set(MeldKind.Chow, tile, true, false), .. rest];
            counts[i]++; counts[i + 1]++; counts[i + 2]++;
        }
    }

    private static readonly int[] Orphans = [.. Tile.All.Where(t => t.IsTerminalOrHonor).Select(t => t.Index)];

    private static bool IsKokushi(int[] counts) =>
        counts.Sum() == 14 &&
        Enumerable.Range(0, Tile.KindCount).All(i => Orphans.Contains(i) ? counts[i] is 1 or 2 : counts[i] == 0);

    // ---- Scoring one reading ----

    private static ScoredPattern Y(YakuInfo y, bool closed) =>
        y.IsYakuman ? new(RiichiScore.YakumanKind, y.Name, y.Yakuman) : new(RiichiScore.YakuKind, y.Name, closed ? y.ClosedHan : y.OpenHan);

    private static RiichiScore ScoreReading(RiichiHand hand, Reading r, JapaneseSettings settings)
    {
        var closed = hand.IsClosed;
        var tiles = hand.AllTiles.ToList();
        var seatWind = Tile.Wind((int)hand.SeatWind + 1);
        var roundWind = Tile.Wind((int)hand.RoundWind + 1);

        // Yakuman first: with any, nothing else counts.
        var yakuman = Yakuman(hand, r, tiles, settings);
        if (yakuman.Count > 0)
        {
            // Without stacking, one yakuman is the most a hand pays.
            if (!settings.StackYakuman) yakuman = [.. yakuman.OrderByDescending(y => y.Value).Take(1)];
            var count = yakuman.Sum(y => y.Value);
            return new RiichiScore(yakuman, new RiichiValue(0, 0, count), 8000 * count, RiichiLimit.Yakuman, null);
        }

        var yaku = new List<ScoredPattern>();
        void Add(YakuInfo y) => yaku.Add(Y(y, closed));
        bool Plays(LocalYaku local) => settings.LocalYaku.HasFlag(local);

        if (hand.Riichi == RiichiCall.DoubleRiichi) Add(RiichiYaku.DoubleRiichi);
        else if (hand.Riichi == RiichiCall.Riichi) Add(RiichiYaku.Riichi);
        if (hand.Bonuses.HasFlag(RiichiBonus.Ippatsu)) Add(RiichiYaku.Ippatsu);
        if (closed && hand.SelfDrawn) Add(RiichiYaku.MenzenTsumo);

        var allSimples = tiles.All(t => !t.IsTerminalOrHonor);
        if (allSimples && (closed || settings.OpenTanyao)) Add(RiichiYaku.Tanyao);

        if (hand.Bonuses.HasFlag(RiichiBonus.LastTile))
        {
            // The local yaku for the 1 and the 9 Dots stand in for the usual one.
            if (hand.SelfDrawn) Add(Plays(LocalYaku.IipinMooyue) && hand.WinningTile == Tile.Number(Suit.Dots, 1) ? RiichiYaku.IipinMooyue : RiichiYaku.Haitei);
            else Add(Plays(LocalYaku.ChuupinRaoyui) && hand.WinningTile == Tile.Number(Suit.Dots, 9) ? RiichiYaku.ChuupinRaoyui : RiichiYaku.Houtei);
        }
        if (hand.Bonuses.HasFlag(RiichiBonus.AfterKong)) Add(RiichiYaku.Rinshan);
        if (hand.Bonuses.HasFlag(RiichiBonus.RobbingKong)) Add(RiichiYaku.Chankan);
        if (hand.Bonuses.HasFlag(RiichiBonus.RiichiDiscard) && Plays(LocalYaku.TsubameGaeshi)) Add(RiichiYaku.TsubameGaeshi);
        if (hand.Bonuses.HasFlag(RiichiBonus.KongDiscard) && Plays(LocalYaku.Kanburi)) Add(RiichiYaku.Kanburi);

        if (Plays(LocalYaku.Uumensai) && tiles.Select(t => t.Suit).Distinct().Count() == 5) Add(RiichiYaku.Uumensai);

        int fu;
        if (r.Kind == Shape.SevenPairs)
        {
            Add(RiichiYaku.Chiitoitsu);
            if (tiles.All(t => t.IsTerminalOrHonor)) Add(RiichiYaku.Honroutou);
            AddFlush(tiles, Add);
            fu = 25;
        }
        else
        {
            var sets = r.Sets;
            var chows = sets.Where(s => !s.IsTriplet).ToList();
            var triplets = sets.Where(s => s.IsTriplet).ToList();
            var pairIsValue = r.Pair.Suit == Suit.Dragon || r.Pair == seatWind || r.Pair == roundWind;
            var pinfu = closed && chows.Count == 4 && !pairIsValue && r.Wait == Wait.Ryanmen;
            if (pinfu) Add(RiichiYaku.Pinfu);

            // Identical sequences: only closed hands have the usual two. Three alike count once, as the local yaku.
            var dup = chows.GroupBy(c => c.First).Sum(g => g.Count() / 2);
            if (closed && dup >= 2) Add(RiichiYaku.Ryanpeikou);
            else if (Plays(LocalYaku.IsshokuSanjun) && chows.GroupBy(c => c.First).Any(g => g.Count() >= 3)) Add(RiichiYaku.IsshokuSanjun);
            else if (closed && dup == 1) Add(RiichiYaku.Iipeikou);

            foreach (var t in triplets.Select(s => s.First))
            {
                if (t == seatWind) Add(RiichiYaku.SeatWind);
                if (t == roundWind) Add(RiichiYaku.RoundWind);
                if (t == Tile.Dragon(1)) Add(RiichiYaku.WhiteDragon);
                if (t == Tile.Dragon(2)) Add(RiichiYaku.GreenDragon);
                if (t == Tile.Dragon(3)) Add(RiichiYaku.RedDragon);
            }

            if (Enumerable.Range(1, 9).Any(n => chows.Select(c => c.First).Where(f => f.Rank == n).Select(f => f.Suit).Distinct().Count() == 3))
                Add(RiichiYaku.SanshokuDoujun);
            if (new[] { Suit.Characters, Suit.Dots, Suit.Bamboo }.Any(s => new[] { 1, 4, 7 }.All(n => chows.Any(c => c.First == Tile.Number(s, n)))))
                Add(RiichiYaku.Ittsu);

            var allOutside = sets.All(s => s.HasTerminalOrHonor) && r.Pair.IsTerminalOrHonor;
            if (allOutside && chows.Count > 0)
                Add(tiles.Any(t => t.IsHonor) ? RiichiYaku.Chanta : RiichiYaku.Junchan);

            if (triplets.Count == 4) Add(RiichiYaku.Toitoi);
            if (triplets.Count(s => s.Concealed) == 3) Add(RiichiYaku.Sanankou);
            if (Enumerable.Range(1, 9).Any(n => triplets.Where(s => s.First.IsNumber && s.First.Rank == n).Select(s => s.First.Suit).Distinct().Count() == 3))
                Add(RiichiYaku.SanshokuDoukou);
            if (Plays(LocalYaku.Sanrenkou) && HasRunOfTriplets(triplets, 3)) Add(RiichiYaku.Sanrenkou);
            if (Plays(LocalYaku.ShiiaruRaotai) && hand.Melds.Count == 4 && hand.Melds.All(m => !m.Concealed)) Add(RiichiYaku.ShiiaruRaotai);
            if (triplets.Count(s => s.IsKong) == 3) Add(RiichiYaku.Sankantsu);
            if (tiles.All(t => t.IsTerminalOrHonor)) Add(RiichiYaku.Honroutou);
            if (triplets.Count(s => s.First.Suit == Suit.Dragon) == 2 && r.Pair.Suit == Suit.Dragon) Add(RiichiYaku.Shousangen);
            AddFlush(tiles, Add);

            fu = Fu(hand, r, pinfu, seatWind, roundWind, settings);
        }

        if (yaku.Count == 0)
            return new RiichiScore([], new RiichiValue(0, fu), 0, RiichiLimit.None, "No yaku: the hand can't win (dora alone don't count).");

        // Dora: han, but not yaku.
        // A North set aside is one by itself, and once more for each indicator that points to it.
        var dora = hand.Dora.Sum(hand.CountPointedTo);
        var ura = hand.Riichi == RiichiCall.None ? 0 : hand.Ura.Sum(hand.CountPointedTo);
        if (dora > 0) yaku.Add(new(RiichiScore.DoraKind, RiichiYaku.Dora, dora, dora));
        if (ura > 0) yaku.Add(new(RiichiScore.DoraKind, RiichiYaku.UraDora, ura, ura));
        if (hand.RedFives > 0) yaku.Add(new(RiichiScore.DoraKind, RiichiYaku.RedFive, hand.RedFives, hand.RedFives));
        if (hand.NorthDora > 0) yaku.Add(new(RiichiScore.DoraKind, RiichiYaku.NorthDora, hand.NorthDora, hand.NorthDora));

        var han = yaku.Sum(y => y.Value);
        var value = new RiichiValue(han, fu);
        var limit = RiichiPoints.Limit(value, settings);
        var note = limit == RiichiLimit.Yakuman ? $"{han} han: counted as a yakuman (kazoe)." : null;
        return new RiichiScore(yaku, value, RiichiPoints.BasePoints(value, settings), limit, note);
    }

    /// <summary>Triplets (or kongs) of so many numbers in a row in one suit.</summary>
    private static bool HasRunOfTriplets(IReadOnlyList<Set> triplets, int length) =>
        triplets.Any(t => t.First.IsNumber && t.First.Rank + length <= 10
            && Enumerable.Range(1, length - 1).All(k => triplets.Any(o => o.First == Tile.Number(t.First.Suit, t.First.Rank + k))));

    private static void AddFlush(List<Tile> tiles, Action<YakuInfo> add)
    {
        var suits = tiles.Where(t => t.IsNumber).Select(t => t.Suit).Distinct().Count();
        if (suits != 1) return;
        add(tiles.Any(t => t.IsHonor) ? RiichiYaku.Honitsu : RiichiYaku.Chinitsu);
    }

    private static int Fu(RiichiHand hand, Reading r, bool pinfu, Tile seatWind, Tile roundWind, JapaneseSettings settings)
    {
        if (pinfu) return hand.SelfDrawn ? 20 : 30;

        var fu = 20;
        if (hand.IsClosed && !hand.SelfDrawn) fu += 10;
        if (hand.SelfDrawn) fu += 2;

        foreach (var s in r.Sets.Where(s => s.IsTriplet))
        {
            var f = 2;
            if (s.First.IsTerminalOrHonor) f *= 2;
            if (s.Concealed) f *= 2;
            if (s.IsKong) f *= 4;
            fu += f;
        }

        var pairFu = 0;
        if (r.Pair.Suit == Suit.Dragon) pairFu += 2;
        if (r.Pair == seatWind) pairFu += 2;
        if (r.Pair == roundWind) pairFu += 2;
        if (pairFu == 4 && !settings.DoubleWindPairFourFu) pairFu = 2;
        fu += pairFu;

        if (r.Wait is Wait.Kanchan or Wait.Penchan or Wait.Tanki) fu += 2;

        // An open hand with nothing but the base (open pinfu shape) is 30 fu.
        if (fu == 20) fu = 30;
        return (fu + 9) / 10 * 10;
    }

    private static List<ScoredPattern> Yakuman(RiichiHand hand, Reading r, List<Tile> tiles, JapaneseSettings settings)
    {
        var list = new List<YakuInfo>();
        var dbl = settings.DoubleYakuman;

        if (hand.Bonuses.HasFlag(RiichiBonus.FirstDraw)) list.Add(hand.IsDealer ? RiichiYaku.Tenhou : RiichiYaku.Chiihou);

        if (r.Kind == Shape.Kokushi)
        {
            // A 13-sided wait: before the winning tile, the hand held all thirteen once.
            var before = Counts(hand.ConcealedTiles);
            before[hand.WinningTile.Index]--;
            list.Add(dbl && Orphans.All(i => before[i] == 1) ? RiichiYaku.Kokushi13 : RiichiYaku.Kokushi);
        }

        bool Plays(LocalYaku local) => settings.LocalYaku.HasFlag(local);
        // Seven pairs of honours are all honours too: the local yakuman stands in for it.
        if (tiles.All(t => t.IsHonor)) list.Add(r.Kind == Shape.SevenPairs && Plays(LocalYaku.Daichisei) ? RiichiYaku.Daichisei : RiichiYaku.Tsuuiisou);
        if (hand.Melds.Count == 0 && tiles.GroupBy(t => t).All(g => g.Count() == 2 && g.Key is { IsNumber: true, IsTerminalOrHonor: false })
            && tiles.Select(t => t.Suit).Distinct().Count() == 1)
        {
            // The pairs 2 to 8 of one suit.
            var (local, wheel) = tiles[0].Suit switch
            {
                Suit.Dots => (LocalYaku.Daisharin, RiichiYaku.Daisharin),
                Suit.Bamboo => (LocalYaku.Daichikurin, RiichiYaku.Daichikurin),
                _ => (LocalYaku.Daisuurin, RiichiYaku.Daisuurin),
            };
            if (Plays(local)) list.Add(wheel);
        }
        if (Plays(LocalYaku.IshiNoUeNiMoSannen) && hand.Riichi == RiichiCall.DoubleRiichi && hand.Bonuses.HasFlag(RiichiBonus.LastTile))
            list.Add(RiichiYaku.IshiNoUeNiMoSannen);
        if (Plays(LocalYaku.Hyakumangoku) && tiles.All(t => t.Suit == Suit.Characters) && tiles.Sum(t => t.Rank) >= 100) list.Add(RiichiYaku.Hyakumangoku);
        if (tiles.All(t => t.IsTerminal)) list.Add(RiichiYaku.Chinroutou);
        int[] green = [Tile.Parse("2s").Index, Tile.Parse("3s").Index, Tile.Parse("4s").Index, Tile.Parse("6s").Index, Tile.Parse("8s").Index, Tile.Dragon(2).Index];
        if (tiles.All(t => green.Contains(t.Index))) list.Add(RiichiYaku.Ryuuiisou);

        if (r.Kind == Shape.Regular)
        {
            var triplets = r.Sets.Where(s => s.IsTriplet).ToList();
            if (triplets.Count(s => s.Concealed) == 4)
                list.Add(dbl && r.Wait == Wait.Tanki ? RiichiYaku.SuuankouTanki : RiichiYaku.Suuankou);
            if (triplets.Count(s => s.First.Suit == Suit.Dragon) == 3) list.Add(RiichiYaku.Daisangen);
            var winds = triplets.Count(s => s.First.Suit == Suit.Wind);
            if (winds == 4) list.Add(RiichiYaku.Daisuushii);
            else if (winds == 3 && r.Pair.Suit == Suit.Wind) list.Add(RiichiYaku.Shousuushii);
            if (triplets.Count(s => s.IsKong) == 4) list.Add(RiichiYaku.Suukantsu);
            if (Plays(LocalYaku.Suurenkou) && HasRunOfTriplets(triplets, 4)) list.Add(RiichiYaku.Suurenkou);
            if (Plays(LocalYaku.IsshokuSuujun) && hand.IsClosed && r.Sets.All(s => !s.IsTriplet && s.First == r.Sets[0].First)) list.Add(RiichiYaku.IsshokuSuujun);
            // Four triplets and a pair of these five leave nothing else to be.
            if (Plays(LocalYaku.BeniKujaku) && triplets.Count == 4 && tiles.All(t => t == Tile.Dragon(3) || (t.Suit == Suit.Bamboo && t.Rank is 1 or 5 or 7 or 9)))
                list.Add(RiichiYaku.BeniKujaku);

            if (hand.Melds.Count == 0 && tiles.All(t => t.IsNumber) && tiles.Select(t => t.Suit).Distinct().Count() == 1)
            {
                var counts = Counts(tiles).Where((_, i) => new Tile(i).Suit == tiles[0].Suit).ToArray();
                int[] gates = [3, 1, 1, 1, 1, 1, 1, 1, 3];
                if (Enumerable.Range(0, 9).All(i => counts[i] >= gates[i]))
                {
                    var before = counts.ToArray();
                    before[hand.WinningTile.Rank - 1]--;
                    list.Add(dbl && Enumerable.Range(0, 9).All(i => before[i] == gates[i]) ? RiichiYaku.JunseiChuuren : RiichiYaku.Chuuren);
                }
            }
        }

        if (!dbl) list = [.. list.Select(y => y with { Yakuman = 1 })];
        return [.. list.Select(y => new ScoredPattern(RiichiScore.YakumanKind, y.Name, y.Yakuman))];
    }
}
