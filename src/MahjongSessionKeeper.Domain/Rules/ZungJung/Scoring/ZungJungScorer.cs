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

        var candidates = Candidates(hand);
        if (candidates.Count == 0)
            throw new ArgumentException("These tiles don't make a winning hand.", nameof(hand));

        return Best(candidates, settings).Score;
    }

    /// <summary>
    /// How the reading that <see cref="Score"/> counts groups the concealed tiles: sets of three and
    /// the pair, or seven pairs. Null for Thirteen Terminals, or when the tiles don't make a winning hand.
    /// </summary>
    public static HandReading? BestReading(WinningHand hand, ZungJungSettings settings)
    {
        ArgumentNullException.ThrowIfNull(hand);
        ArgumentNullException.ThrowIfNull(settings);
        if (hand.Validate().Count > 0) return null;
        var candidates = Candidates(hand);
        return candidates.Count == 0 ? null : Best(candidates, settings).Candidate.Reading;
    }

    /// <summary>One way to read the hand: the patterns it scores and how it groups the concealed tiles.</summary>
    private sealed record Candidate(List<ScoredPattern> Patterns, HandReading? Reading);

    private static List<Candidate> Candidates(WinningHand hand)
    {
        var candidates = new List<Candidate>();

        foreach (var arrangement in Arrangements(hand))
            candidates.Add(new(RegularPatterns(hand, arrangement), Reading(hand, arrangement)));

        if (hand.Melds.Count == 0)
        {
            var counts = Counts(hand.ConcealedTiles);
            if (IsSevenPairs(counts)) candidates.Add(new(SevenPairsPatterns(hand), PairsReading(hand)));
            if (IsThirteenTerminals(counts)) candidates.Add(new(ThirteenTerminalsPatterns(hand), null));
        }

        return candidates;
    }

    /// <summary>The reading worth most; the first of those worth the same.</summary>
    private static (Candidate Candidate, HandScore Score) Best(List<Candidate> candidates, ZungJungSettings settings) =>
        candidates.Select(c => (Candidate: c, Score: ApplyLimit(c.Patterns, settings))).MaxBy(x => x.Score.Value ?? -1);

    private static HandReading Reading(WinningHand hand, Arrangement a)
    {
        var sets = a.Sets.Skip(hand.Melds.Count).ToList(); // the declared melds come first
        var groups = sets.Select(s => (IReadOnlyList<Tile>)(s.IsTriplet ? [s.First, s.First, s.First] : [.. s.Tiles]))
            .Append([a.Pair, a.Pair]).ToList();

        // A triplet the winning discard completed is the one marked exposed. Otherwise the first group
        // the winning tile can be in, except that a concealed triplet can't have taken a discard.
        var winning = sets.FindIndex(s => !s.Concealed);
        if (winning < 0)
        {
            winning = groups.FindIndex(g => g.Contains(hand.WinningTile) &&
                                            (hand.SelfDrawn || g.Count == 2 || g[0] != g[1]));
        }
        return new HandReading(groups, Math.Max(winning, 0));
    }

    private static HandReading PairsReading(WinningHand hand)
    {
        var groups = hand.ConcealedTiles.Order().Chunk(2).Select(g => (IReadOnlyList<Tile>)g).ToList();
        return new HandReading(groups, Math.Max(groups.FindIndex(g => g.Contains(hand.WinningTile)), 0));
    }

    /// <summary>True when the tiles form four sets and a pair, Seven Pairs or Thirteen Terminals.</summary>
    /// <summary>
    /// The tiles that complete a hand one tile short (13 tiles, less 3 for each declared meld): the tiles it
    /// waits on. A tile already held four times (melds included) can't be the one.
    /// </summary>
    public static IReadOnlyList<Tile> WinningTiles(IReadOnlyList<Tile> concealed, IReadOnlyList<Meld> melds, bool selfDrawn, Wind seatWind)
    {
        ArgumentNullException.ThrowIfNull(concealed);
        ArgumentNullException.ThrowIfNull(melds);
        if (concealed.Count != 13 - 3 * melds.Count) return [];
        var held = concealed.Concat(melds.SelectMany(m => m.Tiles)).ToList();
        return Tile.All
            .Where(t => held.Count(h => h == t) < 4)
            .Where(t => IsComplete(new WinningHand([.. concealed, t], melds, t, selfDrawn, seatWind)))
            .ToList();
    }

    public static bool IsComplete(WinningHand hand) =>
        hand.Validate().Count == 0 &&
        (Arrangements(hand).Any() ||
         hand.Melds.Count == 0 && (IsSevenPairs(Counts(hand.ConcealedTiles)) || IsThirteenTerminals(Counts(hand.ConcealedTiles))));

    /// <summary>A pattern as the catalog (<see cref="ZungJungPatterns"/>) has it, so names and points live in one place.</summary>
    private static ScoredPattern P(string number) => ZungJungPatterns.Get(number).Scored();

    // ---- Limit and Chicken Hand ----

    internal static HandScore ApplyLimit(List<ScoredPattern> patterns, ZungJungSettings settings)
    {
        if (patterns.Count == 0)
        {
            return settings.ChickenHandValue is { } v
                ? new HandScore(v, [new ScoredPattern("", ZungJungPatterns.ChickenHand, v)], "No scoring patterns: Chicken Hand.")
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
        if (chows.Count == 4) list.Add(P("1.1"));
        if (hand.Melds.All(m => m.Concealed)) list.Add(P("1.2"));
        if (tiles.All(t => t.IsNumber && t.Rank is >= 2 and <= 8)) list.Add(P("1.3"));

        // 2.0 One-suit patterns
        AddOneSuit(list, tiles);
        if (hand.Melds.Count == 0 && IsNineGates(hand)) list.Add(P("2.2"));

        // 3.0 Honor tiles (Zung Jung does not score the prevailing wind)
        var seatWind = Tile.Wind((int)hand.SeatWind + 1);
        var valueHonors = triplets.Count(s => s.First.Suit == Suit.Dragon || s.First == seatWind);
        if (valueHonors > 0) list.Add(ZungJungPatterns.Get("3.1").Scored(valueHonors));

        var dragonSets = triplets.Count(s => s.First.Suit == Suit.Dragon);
        if (dragonSets == 3) list.Add(P("3.2.2"));
        else if (dragonSets == 2 && a.Pair.Suit == Suit.Dragon) list.Add(P("3.2.1"));

        var windSets = triplets.Count(s => s.First.Suit == Suit.Wind);
        var windPair = a.Pair.Suit == Suit.Wind;
        if (windSets == 4) list.Add(P("3.3.4"));
        else if (windSets == 3 && windPair) list.Add(P("3.3.3"));
        else if (windSets == 3) list.Add(P("3.3.2"));
        else if (windSets == 2 && windPair) list.Add(P("3.3.1"));

        if (tiles.All(t => t.IsHonor)) list.Add(P("3.4"));

        // 4.0 Triplets and kong
        if (triplets.Count == 4) list.Add(P("4.1"));

        var concealedTriplets = triplets.Count(s => s.Concealed);
        if (concealedTriplets == 4) list.Add(P("4.2.3"));
        else if (concealedTriplets == 3) list.Add(P("4.2.2"));
        else if (concealedTriplets == 2) list.Add(P("4.2.1"));

        var kongs = sets.Count(s => s.Kind == MeldKind.Kong);
        if (kongs == 4) list.Add(P("4.3.4"));
        else if (kongs == 3) list.Add(P("4.3.3"));
        else if (kongs == 2) list.Add(P("4.3.2"));
        else if (kongs == 1) list.Add(P("4.3.1"));

        // 5.0 Identical sets
        var identical = chows.GroupBy(c => c.First).Select(g => g.Count()).OrderByDescending(n => n).ToList();
        if (identical.FirstOrDefault() == 4) list.Add(P("5.1.4"));
        else if (identical.FirstOrDefault() == 3) list.Add(P("5.1.3"));
        else if (identical.Count(n => n == 2) == 2) list.Add(P("5.1.2"));
        else if (identical.FirstOrDefault() == 2) list.Add(P("5.1.1"));

        // 6.0 Similar sets (same numbers in all three suits)
        if (chows.GroupBy(c => c.First.Rank).Any(g => g.Select(c => c.First.Suit).Distinct().Count() == 3))
            list.Add(P("6.1"));

        var numberTriplets = triplets.Where(s => s.First.IsNumber).ToList();
        if (numberTriplets.GroupBy(s => s.First.Rank).Any(g => g.Select(s => s.First.Suit).Distinct().Count() == 3))
            list.Add(P("6.2.2"));
        else if (a.Pair.IsNumber && numberTriplets
                     .Where(s => s.First.Rank == a.Pair.Rank && s.First.Suit != a.Pair.Suit)
                     .Select(s => s.First.Suit).Distinct().Count() == 2)
            list.Add(P("6.2.1"));

        // 7.0 Consecutive sets
        if (chows.GroupBy(c => c.First.Suit).Any(g => new[] { 1, 4, 7 }.All(r => g.Any(c => c.First.Rank == r))))
            list.Add(P("7.1"));

        var longestRun = numberTriplets.GroupBy(s => s.First.Suit)
            .Select(g => LongestRun(g.Select(s => s.First.Rank).Distinct()))
            .DefaultIfEmpty(0).Max();
        if (longestRun >= 4) list.Add(P("7.2.2"));
        else if (longestRun == 3) list.Add(P("7.2.1"));

        // 8.0 Terminals
        var groups = sets.Select(s => s.Tiles.ToList()).Append([a.Pair]).ToList();
        if (tiles.All(t => t.IsTerminal)) list.Add(P("8.1.4"));
        else if (tiles.All(t => t.IsTerminalOrHonor) && tiles.Any(t => t.IsTerminal)) list.Add(P("8.1.3"));
        else if (groups.All(g => g.Any(t => t.IsTerminal))) list.Add(P("8.1.2"));
        else if (groups.All(g => g.Any(t => t.IsTerminalOrHonor)) && tiles.Any(t => t.IsTerminal) && tiles.Any(t => t.IsHonor))
            list.Add(P("8.1.1"));

        AddBonuses(list, hand);
        return list;
    }

    private static List<ScoredPattern> SevenPairsPatterns(WinningHand hand)
    {
        // Irregular hands are not Concealed Hand, and can't count patterns needing sets (Zung Jung 10.0).
        var tiles = hand.ConcealedTiles;
        var list = new List<ScoredPattern> { P("10.2") };
        if (tiles.All(t => t.IsNumber && t.Rank is >= 2 and <= 8)) list.Add(P("1.3"));
        AddOneSuit(list, tiles);
        if (tiles.All(t => t.IsHonor)) list.Add(P("3.4"));
        if (tiles.All(t => t.IsTerminal)) list.Add(P("8.1.4"));
        else if (tiles.All(t => t.IsTerminalOrHonor) && tiles.Any(t => t.IsTerminal)) list.Add(P("8.1.3"));
        AddBonuses(list, hand);
        return list;
    }

    private static List<ScoredPattern> ThirteenTerminalsPatterns(WinningHand hand)
    {
        var list = new List<ScoredPattern> { P("10.1") };
        AddBonuses(list, hand);
        return list;
    }

    private static void AddOneSuit(List<ScoredPattern> list, IReadOnlyCollection<Tile> tiles)
    {
        var suits = tiles.Where(t => t.IsNumber).Select(t => t.Suit).Distinct().Count();
        var honors = tiles.Any(t => t.IsHonor);
        if (suits == 1 && !honors) list.Add(P("2.1.2"));
        else if (suits == 1 && honors) list.Add(P("2.1.1"));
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
        if (b.HasFlag(WinBonus.FinalDraw)) list.Add(P("9.1.1"));
        if (b.HasFlag(WinBonus.FinalDiscard)) list.Add(P("9.1.2"));
        if (b.HasFlag(WinBonus.WinOnKong)) list.Add(P("9.2"));
        if (b.HasFlag(WinBonus.RobbingKong)) list.Add(P("9.3"));
        if (b.HasFlag(WinBonus.BlessingOfHeaven)) list.Add(P("9.4.1"));
        else if (b.HasFlag(WinBonus.BlessingOfEarth)) list.Add(P("9.4.2"));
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
