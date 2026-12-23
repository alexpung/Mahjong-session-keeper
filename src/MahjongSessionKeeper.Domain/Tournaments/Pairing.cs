using MahjongSessionKeeper.Domain.Sessions;

namespace MahjongSessionKeeper.Domain.Tournaments;

/// <summary>Puts players at tables: who plays whom, and who sits where.</summary>
public static class Pairing
{
    private const int Seats = GameSession.PlayerCount;

    /// <summary>
    /// Tables for a round robin: players who have met before are kept apart as far as possible. With 16 players, or
    /// four times a prime from 5 up, a known schedule gives 5 (or that prime's number of) rounds in which nobody
    /// meets twice; otherwise, and once players leave, the best of many random draws is taken.
    /// </summary>
    /// <param name="players">A multiple of four players.</param>
    /// <param name="round">Zero-based.</param>
    /// <param name="order">The players in the order the schedule is built on: the same every round.</param>
    public static List<int[]> RoundRobin(IReadOnlyList<int> players, int round, IReadOnlyList<int> order,
        IReadOnlyDictionary<(int, int), int> met, Random random)
    {
        if (order.Count == players.Count && Scheduled(order, round) is { } schedule && Cost(schedule, met) == 0) return schedule;
        return Drawn(players, met, random);
    }

    /// <summary>Tables of players spread by strength: with two tables 1, 4, 5, 8 and 2, 3, 6, 7.</summary>
    /// <param name="ranked">A multiple of four players, best first.</param>
    public static List<int[]> Seeded(IReadOnlyList<int> ranked)
    {
        var tables = Enumerable.Range(0, ranked.Count / Seats).Select(_ => new int[Seats]).ToList();
        for (var i = 0; i < ranked.Count; i++)
        {
            var row = i / tables.Count;
            var at = i % tables.Count;
            tables[row % 2 == 0 ? at : tables.Count - 1 - at][row] = ranked[i];
        }
        return tables;
    }

    /// <summary>Orders a table's players by seat, so that everyone starts in each wind about equally often.</summary>
    /// <param name="sat">How often a player has started in a seat.</param>
    public static int[] SeatOrder(IReadOnlyList<int> table, Func<int, int, int> sat, Random random)
    {
        var best = table.ToArray();
        var bestCost = int.MaxValue;
        var players = table.ToArray();
        random.Shuffle(players);
        foreach (var order in Permutations(players))
        {
            var cost = 0;
            for (var seat = 0; seat < Seats; seat++)
            {
                var times = sat(order[seat], seat);
                cost += times * times + times;
            }
            if (cost >= bestCost) continue;
            bestCost = cost;
            best = order;
        }
        return best;
    }

    /// <summary>The key two players' meetings are counted under.</summary>
    public static (int, int) Pair(int a, int b) => a < b ? (a, b) : (b, a);

    private static IEnumerable<int[]> Permutations(int[] p)
    {
        if (p.Length <= 1)
        {
            yield return p;
            yield break;
        }
        for (var i = 0; i < p.Length; i++)
            foreach (var rest in Permutations([.. p.Where((_, at) => at != i)]))
                yield return [p[i], .. rest];
    }

    /// <summary>A round of a schedule in which nobody meets twice, or null when there is none for this many players or rounds.</summary>
    private static List<int[]>? Scheduled(IReadOnlyList<int> order, int round)
    {
        var q = order.Count / Seats;
        if (q == 4 && round < 5)
        {
            // The lines of a 4 × 4 grid over the field of four elements: five directions, four parallel lines in each.
            int At(int x, int y) => order[4 * x + y];
            return [.. Enumerable.Range(0, 4).Select(line => round == 4
                ? Enumerable.Range(0, 4).Select(y => At(line, y)).ToArray()
                : Enumerable.Range(0, 4).Select(x => At(x, Times(round, x) ^ line)).ToArray())];
        }
        if (q < 5 || !IsPrime(q) || round >= q) return null;
        // Four groups of q; each round shifts the groups against each other by a different step.
        return [.. Enumerable.Range(0, q).Select(i => Enumerable.Range(0, Seats).Select(g => order[g * q + (i + g * round) % q]).ToArray())];
    }

    /// <summary>Multiplication in the field of four elements (0, 1, a, a+1 as 0 to 3).</summary>
    private static int Times(int a, int b) => a == 0 || b == 0 ? 0 : (a - 1 + b - 1) % 3 + 1;

    private static bool IsPrime(int n) => n > 1 && Enumerable.Range(2, (int)Math.Sqrt(n)).All(d => d >= n || n % d != 0);

    /// <summary>How much the players at these tables have met before: 0 when none have.</summary>
    internal static int Cost(List<int[]> tables, IReadOnlyDictionary<(int, int), int> met)
    {
        var cost = 0;
        foreach (var t in tables)
            for (var i = 0; i < Seats; i++)
                for (var j = i + 1; j < Seats; j++)
                    cost += Weight(met.GetValueOrDefault(Pair(t[i], t[j])));
        return cost;
    }

    /// <summary>Meeting a third time is worse than two pairs meeting a second time.</summary>
    private static int Weight(int times) => times * times + times;

    /// <summary>Random draws, each improved by swapping players between tables while that keeps more of them apart.</summary>
    private static List<int[]> Drawn(IReadOnlyList<int> players, IReadOnlyDictionary<(int, int), int> met, Random random)
    {
        var n = players.Count;
        var weight = new int[n, n];
        for (var i = 0; i < n; i++)
            for (var j = 0; j < n; j++)
                if (i != j) weight[i, j] = Weight(met.GetValueOrDefault(Pair(players[i], players[j])));

        int With(int[] at, int player, int table, int except)
        {
            var sum = 0;
            for (var k = table * Seats; k < (table + 1) * Seats; k++)
                if (k != except) sum += weight[player, at[k]];
            return sum;
        }

        int[]? best = null;
        var bestCost = int.MaxValue;
        for (var draw = 0; draw < 12 && bestCost > 0; draw++)
        {
            var at = Enumerable.Range(0, n).ToArray();
            random.Shuffle(at);
            var cost = 0;
            for (var k = 0; k < n; k++) cost += With(at, at[k], k / Seats, k);
            cost /= 2;
            for (var step = 0; step < 400 * n && cost > 0 && n > Seats; step++)
            {
                int a = random.Next(n), b = random.Next(n);
                int ta = a / Seats, tb = b / Seats;
                if (ta == tb) continue;
                var change = With(at, at[b], ta, a) + With(at, at[a], tb, b) - With(at, at[a], ta, a) - With(at, at[b], tb, b);
                // A swap that changes nothing is taken too: it leads out of dead ends.
                if (change > 0) continue;
                (at[a], at[b]) = (at[b], at[a]);
                cost += change;
            }
            if (cost >= bestCost) continue;
            bestCost = cost;
            best = at;
        }
        return [.. best!.Select(i => players[i]).Chunk(Seats)];
    }
}
