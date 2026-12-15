using MahjongSessionKeeper.Domain.Sessions;
using MahjongSessionKeeper.Domain.Tiles;

namespace MahjongSessionKeeper.Domain.Rules.ZungJung.Scoring;

/// <summary>
/// Scores a winning hand under Zung Jung v3.3 (zj-mahjong.info).
/// Patterns from different series add up; within a series only the highest counts, except
/// Value Honor (3.1), which counts per set. When the hand can be read in several ways, the
/// reading worth most is used. The limit is 320, except that a hand containing a pattern listed
/// at 320 or more scores only its single highest pattern.
/// </summary>
public static class ZungJungScorer
{
    public const int Limit = 320;

    public static HandScore Score(WinningHand hand, ZungJungSettings settings)
    {
        ArgumentNullException.ThrowIfNull(hand);
        ArgumentNullException.ThrowIfNull(settings);
        var errors = hand.Validate();
        if (errors.Count > 0) throw new ArgumentException(string.Join(" ", errors), nameof(hand));

        var candidates = new List<List<ScoredPattern>>();

        foreach (var arrangement in Arrangements(hand))
            candidates.Add(RegularPatterns(hand, arrangement));

        if (hand.Melds.Count == 0)
        {
            var counts = Counts(hand.ConcealedTiles);
            if (IsSevenPairs(counts)) candidates.Add(SevenPairsPatterns(hand));
            if (IsThirteenTerminals(counts)) candidates.Add(ThirteenTerminalsPatterns(hand));
        }

        if (candidates.Count == 0)
            throw new ArgumentException("These tiles don't make a winning hand.", nameof(hand));

        return candidates.Select(c => ApplyLimit(c, settings)).MaxBy(s => s.Value ?? -1)!;
    }

    /// <summary>True when the tiles form four sets and a pair, Seven Pairs or Thirteen Terminals.</summary>
    public static bool IsComplete(WinningHand hand) =>
        hand.Validate().Count == 0 &&
        (Arrangements(hand).Any() ||
         hand.Melds.Count == 0 && (IsSevenPairs(Counts(hand.ConcealedTiles)) || IsThirteenTerminals(Counts(hand.ConcealedTiles))));

    // ---- Limit and Chicken Hand ----

    private static HandScore ApplyLimit(List<ScoredPattern> patterns, ZungJungSettings settings)
    {
        if (patterns.Count == 0)
        {
            return settings.ChickenHandValue is { } v
                ? new HandScore(v, [new ScoredPattern("", "Chicken Hand", v)], "No scoring patterns: Chicken Hand.")
                : new HandScore(null, [], "No scoring patterns: a Chicken Hand, which these settings don't allow.");
        }

        var top = patterns.MaxBy(p => p.Value)!;
        if (top.Value >= Limit)
            return new HandScore(top.Value, [top], $"{top.Name} is a limit pattern, so it is the only pattern counted.");

        var sum = patterns.Sum(p => p.Value);
        return sum > Limit
            ? new HandScore(Limit, patterns, $"Total {sum} is capped at the {Limit}-point limit.")
            : new HandScore(sum, patterns, null);
    }

    // ---- Hand shapes ----

    private sealed record Set(MeldKind Kind, Tile First, bool Concealed)
    {
        public bool IsTriplet => Kind is MeldKind.Pung or MeldKind.Kong;
        public IEnumerable<Tile> Tiles => Kind == MeldKind.Chow
            ? [First, new Tile(First.Index + 1), new Tile(First.Index + 2)]
            : [First];
    }

    private sealed record Arrangement(IReadOnlyList<Set> Sets, Tile Pair);

    private static int[] Counts(IEnumerable<Tile> tiles)
    {
        var counts = new int[Tile.KindCount];
        foreach (var t in tiles) counts[t.Index]++;
        return counts;
    }

    /// <summary>
    /// Every way to read the hand as four sets and a pair. On a discard win, a triplet that the
    /// winning tile completed is exposed (Zung Jung 4.2); where the winning tile could belong to
    /// different groups, each choice is a separate reading.
    /// </summary>
    private static IEnumerable<Arrangement> Arrangements(WinningHand hand)
    {
        var declared = hand.Melds.Select(m => new Set(m.Kind, m.First, m.Concealed)).ToList();
        var counts = Counts(hand.ConcealedTiles);

        for (var p = 0; p < Tile.KindCount; p++)
        {
            if (counts[p] < 2) continue;
            counts[p] -= 2;
            foreach (var sets in SplitIntoSets(counts, 0))
            {
                var pair = new Tile(p);
                if (hand.SelfDrawn)
                {
                    yield return new Arrangement([.. declared, .. sets], pair);
                    continue;
                }

                // Which group took the winning discard?
                if (pair == hand.WinningTile || sets.Any(s => !s.IsTriplet && s.Tiles.Contains(hand.WinningTile)))
                    yield return new Arrangement([.. declared, .. sets], pair);

                for (var i = 0; i < sets.Count; i++)
                {
                    if (sets[i].IsTriplet && sets[i].First == hand.WinningTile)
                    {
                        var exposed = sets.ToList();
                        exposed[i] = exposed[i] with { Concealed = false };
                        yield return new Arrangement([.. declared, .. exposed], pair);
                        break; // identical triplets give identical readings
                    }
                }
            }
            counts[p] += 2;
        }
    }

    private static IEnumerable<List<Set>> SplitIntoSets(int[] counts, int start)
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
            foreach (var rest in SplitIntoSets(counts, i))
                yield return [new Set(MeldKind.Pung, tile, Concealed: true), .. rest];
            counts[i] += 3;
        }

        if (tile.IsNumber && tile.Rank <= 7 && counts[i + 1] > 0 && counts[i + 2] > 0)
        {
            counts[i]--; counts[i + 1]--; counts[i + 2]--;
            foreach (var rest in SplitIntoSets(counts, i))
                yield return [new Set(MeldKind.Chow, tile, Concealed: true), .. rest];
            counts[i]++; counts[i + 1]++; counts[i + 2]++;
        }
    }

    private static bool IsSevenPairs(int[] counts) =>
        counts.Sum() == 14 && counts.All(c => c is 0 or 2 or 4);

    private static bool IsThirteenTerminals(int[] counts)
    {
        var orphans = Tile.All.Where(t => t.IsTerminalOrHonor).Select(t => t.Index).ToArray();
        return counts.Sum() == 14 &&
               Enumerable.Range(0, Tile.KindCount).All(i => orphans.Contains(i) ? counts[i] is 1 or 2 : counts[i] == 0) &&
               orphans.Count(i => counts[i] == 2) == 1;
    }

    // ---- Patterns ----

    private static List<ScoredPattern> RegularPatterns(WinningHand hand, Arrangement a)
    {
        var list = new List<ScoredPattern>();
        var tiles = hand.AllTiles.ToList();
        var sets = a.Sets;
        var chows = sets.Where(s => s.Kind == MeldKind.Chow).ToList();
        var triplets = sets.Where(s => s.IsTriplet).ToList();

        // 1.0 Trivial patterns
        if (chows.Count == 4) list.Add(new("1.1", "All Sequences", 5));
        if (hand.Melds.All(m => m.Concealed)) list.Add(new("1.2", "Concealed Hand", 5));
        if (tiles.All(t => t.IsNumber && t.Rank is >= 2 and <= 8)) list.Add(new("1.3", "No Terminals", 5));

        // 2.0 One-suit patterns
        AddOneSuit(list, tiles);
        if (hand.Melds.Count == 0 && IsNineGates(hand)) list.Add(new("2.2", "Nine Gates", 480));

        // 3.0 Honor tiles (Zung Jung does not score the prevailing wind)
        var seatWind = Tile.Wind((int)hand.SeatWind + 1);
        var valueHonors = triplets.Count(s => s.First.Suit == Suit.Dragon || s.First == seatWind);
        if (valueHonors > 0) list.Add(new("3.1", "Value Honor", 10 * valueHonors, valueHonors));

        var dragonSets = triplets.Count(s => s.First.Suit == Suit.Dragon);
        if (dragonSets == 3) list.Add(new("3.2.2", "Big Three Dragons", 130));
        else if (dragonSets == 2 && a.Pair.Suit == Suit.Dragon) list.Add(new("3.2.1", "Small Three Dragons", 40));

        var windSets = triplets.Count(s => s.First.Suit == Suit.Wind);
        var windPair = a.Pair.Suit == Suit.Wind;
        if (windSets == 4) list.Add(new("3.3.4", "Big Four Winds", 400));
        else if (windSets == 3 && windPair) list.Add(new("3.3.3", "Small Four Winds", 320));
        else if (windSets == 3) list.Add(new("3.3.2", "Big Three Winds", 120));
        else if (windSets == 2 && windPair) list.Add(new("3.3.1", "Small Three Winds", 30));

        if (tiles.All(t => t.IsHonor)) list.Add(new("3.4", "All Honors", 320));

        // 4.0 Triplets and kong
        if (triplets.Count == 4) list.Add(new("4.1", "All Triplets", 30));

        var concealedTriplets = triplets.Count(s => s.Concealed);
        if (concealedTriplets == 4) list.Add(new("4.2.3", "Four Concealed Triplets", 125));
        else if (concealedTriplets == 3) list.Add(new("4.2.2", "Three Concealed Triplets", 30));
        else if (concealedTriplets == 2) list.Add(new("4.2.1", "Two Concealed Triplets", 5));

        var kongs = sets.Count(s => s.Kind == MeldKind.Kong);
        if (kongs == 4) list.Add(new("4.3.4", "Four Kong", 480));
        else if (kongs == 3) list.Add(new("4.3.3", "Three Kong", 120));
        else if (kongs == 2) list.Add(new("4.3.2", "Two Kong", 20));
        else if (kongs == 1) list.Add(new("4.3.1", "One Kong", 5));

        // 5.0 Identical sets
        var identical = chows.GroupBy(c => c.First).Select(g => g.Count()).OrderByDescending(n => n).ToList();
        if (identical.FirstOrDefault() == 4) list.Add(new("5.1.4", "Four Identical Sequences", 480));
        else if (identical.FirstOrDefault() == 3) list.Add(new("5.1.3", "Three Identical Sequences", 120));
        else if (identical.Count(n => n == 2) == 2) list.Add(new("5.1.2", "Two Identical Sequences Twice", 60));
        else if (identical.FirstOrDefault() == 2) list.Add(new("5.1.1", "Two Identical Sequences", 10));

        // 6.0 Similar sets (same numbers in all three suits)
        if (chows.GroupBy(c => c.First.Rank).Any(g => g.Select(c => c.First.Suit).Distinct().Count() == 3))
            list.Add(new("6.1", "Three Similar Sequences", 35));

        var numberTriplets = triplets.Where(s => s.First.IsNumber).ToList();
        if (numberTriplets.GroupBy(s => s.First.Rank).Any(g => g.Select(s => s.First.Suit).Distinct().Count() == 3))
            list.Add(new("6.2.2", "Three Similar Triplets", 120));
        else if (a.Pair.IsNumber && numberTriplets
                     .Where(s => s.First.Rank == a.Pair.Rank && s.First.Suit != a.Pair.Suit)
                     .Select(s => s.First.Suit).Distinct().Count() == 2)
            list.Add(new("6.2.1", "Small Three Similar Triplets", 30));

        // 7.0 Consecutive sets
        if (chows.GroupBy(c => c.First.Suit).Any(g => new[] { 1, 4, 7 }.All(r => g.Any(c => c.First.Rank == r))))
            list.Add(new("7.1", "Nine-Tile Straight", 40));

        var longestRun = numberTriplets.GroupBy(s => s.First.Suit)
            .Select(g => LongestRun(g.Select(s => s.First.Rank).Distinct()))
            .DefaultIfEmpty(0).Max();
        if (longestRun >= 4) list.Add(new("7.2.2", "Four Consecutive Triplets", 200));
        else if (longestRun == 3) list.Add(new("7.2.1", "Three Consecutive Triplets", 100));

        // 8.0 Terminals
        var groups = sets.Select(s => s.Tiles.ToList()).Append([a.Pair]).ToList();
        if (tiles.All(t => t.IsTerminal)) list.Add(new("8.1.4", "Pure Greater Terminals", 400));
        else if (tiles.All(t => t.IsTerminalOrHonor) && tiles.Any(t => t.IsTerminal)) list.Add(new("8.1.3", "Mixed Greater Terminals", 100));
        else if (groups.All(g => g.Any(t => t.IsTerminal))) list.Add(new("8.1.2", "Pure Lesser Terminals", 50));
        else if (groups.All(g => g.Any(t => t.IsTerminalOrHonor)) && tiles.Any(t => t.IsTerminal) && tiles.Any(t => t.IsHonor))
            list.Add(new("8.1.1", "Mixed Lesser Terminals", 40));

        AddBonuses(list, hand);
        return list;
    }

    private static List<ScoredPattern> SevenPairsPatterns(WinningHand hand)
    {
        // Irregular hands are not Concealed Hand, and can't count patterns needing sets (Zung Jung 10.0).
        var tiles = hand.ConcealedTiles;
        var list = new List<ScoredPattern> { new("10.2", "Seven Pairs", 30) };
        if (tiles.All(t => t.IsNumber && t.Rank is >= 2 and <= 8)) list.Add(new("1.3", "No Terminals", 5));
        AddOneSuit(list, tiles);
        if (tiles.All(t => t.IsHonor)) list.Add(new("3.4", "All Honors", 320));
        if (tiles.All(t => t.IsTerminal)) list.Add(new("8.1.4", "Pure Greater Terminals", 400));
        else if (tiles.All(t => t.IsTerminalOrHonor) && tiles.Any(t => t.IsTerminal)) list.Add(new("8.1.3", "Mixed Greater Terminals", 100));
        AddBonuses(list, hand);
        return list;
    }

    private static List<ScoredPattern> ThirteenTerminalsPatterns(WinningHand hand)
    {
        var list = new List<ScoredPattern> { new("10.1", "Thirteen Terminals", 160) };
        AddBonuses(list, hand);
        return list;
    }

    private static void AddOneSuit(List<ScoredPattern> list, IReadOnlyCollection<Tile> tiles)
    {
        var suits = tiles.Where(t => t.IsNumber).Select(t => t.Suit).Distinct().Count();
        var honors = tiles.Any(t => t.IsHonor);
        if (suits == 1 && !honors) list.Add(new("2.1.2", "Pure One-Suit", 80));
        else if (suits == 1 && honors) list.Add(new("2.1.1", "Mixed One-Suit", 40));
    }

    private static bool IsNineGates(WinningHand hand)
    {
        var tiles = hand.ConcealedTiles.ToList();
        if (tiles.Any(t => t.IsHonor) || tiles.Select(t => t.Suit).Distinct().Count() != 1) return false;
        tiles.Remove(hand.WinningTile);
        var ranks = new int[10];
        foreach (var t in tiles) ranks[t.Rank]++;
        return ranks[1] == 3 && ranks[9] == 3 && Enumerable.Range(2, 7).All(r => ranks[r] == 1);
    }

    private static void AddBonuses(List<ScoredPattern> list, WinningHand hand)
    {
        var b = hand.Bonuses;
        if (b.HasFlag(WinBonus.FinalDraw)) list.Add(new("9.1.1", "Final Draw", 10));
        if (b.HasFlag(WinBonus.FinalDiscard)) list.Add(new("9.1.2", "Final Discard", 10));
        if (b.HasFlag(WinBonus.WinOnKong)) list.Add(new("9.2", "Win on Kong", 10));
        if (b.HasFlag(WinBonus.RobbingKong)) list.Add(new("9.3", "Robbing a Kong", 10));
        if (b.HasFlag(WinBonus.BlessingOfHeaven)) list.Add(new("9.4.1", "Blessing of Heaven", 155));
        else if (b.HasFlag(WinBonus.BlessingOfEarth)) list.Add(new("9.4.2", "Blessing of Earth", 155));
    }

    private static int LongestRun(IEnumerable<int> ranks)
    {
        var sorted = ranks.Order().ToList();
        int best = 0, run = 0;
        for (var i = 0; i < sorted.Count; i++)
        {
            run = i > 0 && sorted[i] == sorted[i - 1] + 1 ? run + 1 : 1;
            best = Math.Max(best, run);
        }
        return best;
    }
}
