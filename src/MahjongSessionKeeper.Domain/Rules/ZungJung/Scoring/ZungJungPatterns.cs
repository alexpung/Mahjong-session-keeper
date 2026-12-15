namespace MahjongSessionKeeper.Domain.Rules.ZungJung.Scoring;

/// <summary>A Zung Jung pattern and its points.</summary>
/// <param name="Number">Section number in the rules, e.g. "3.2.1".</param>
/// <param name="Value">Points; for <see cref="PerSet"/> patterns, points per set.</param>
/// <param name="PerSet">Counts once per set (Value Honor), up to four times.</param>
public sealed record PatternInfo(string Number, string Name, int Value, bool PerSet = false)
{
    /// <summary>
    /// Patterns in one series exclude each other: only the highest counts (Zung Jung's rule), so a hand has
    /// at most one from each. The series is the first two parts of the number ("3.2" for 3.2.1); the two
    /// irregular hands (10.1, 10.2) are one series too.
    /// </summary>
    public string Series => Number.StartsWith("10.", StringComparison.Ordinal)
        ? "10"
        : string.Join('.', Number.Split('.').Take(2));

    public bool IsBonus => Number.StartsWith("9.", StringComparison.Ordinal);

    public ScoredPattern Scored(int count = 1) => new(Number, Name, PerSet ? Value * count : Value, count);
}

/// <summary>
/// The Zung Jung v3.3 patterns (zj-mahjong.info), for the scorer and for scoring a hand from patterns
/// picked by hand, without its tiles.
/// </summary>
public static class ZungJungPatterns
{
    public const int MaxPerSet = 4;
    public const string ChickenHand = "Chicken Hand";

    public static IReadOnlyList<PatternInfo> All { get; } =
    [
        new("1.1", "All Sequences", 5),
        new("1.2", "Concealed Hand", 5),
        new("1.3", "No Terminals", 5),
        new("2.1.1", "Mixed One-Suit", 40),
        new("2.1.2", "Pure One-Suit", 80),
        new("2.2", "Nine Gates", 480),
        new("3.1", "Value Honor", 10, PerSet: true),
        new("3.2.1", "Small Three Dragons", 40),
        new("3.2.2", "Big Three Dragons", 130),
        new("3.3.1", "Small Three Winds", 30),
        new("3.3.2", "Big Three Winds", 120),
        new("3.3.3", "Small Four Winds", 320),
        new("3.3.4", "Big Four Winds", 400),
        new("3.4", "All Honors", 320),
        new("4.1", "All Triplets", 30),
        new("4.2.1", "Two Concealed Triplets", 5),
        new("4.2.2", "Three Concealed Triplets", 30),
        new("4.2.3", "Four Concealed Triplets", 125),
        new("4.3.1", "One Kong", 5),
        new("4.3.2", "Two Kong", 20),
        new("4.3.3", "Three Kong", 120),
        new("4.3.4", "Four Kong", 480),
        new("5.1.1", "Two Identical Sequences", 10),
        new("5.1.2", "Two Identical Sequences Twice", 60),
        new("5.1.3", "Three Identical Sequences", 120),
        new("5.1.4", "Four Identical Sequences", 480),
        new("6.1", "Three Similar Sequences", 35),
        new("6.2.1", "Small Three Similar Triplets", 30),
        new("6.2.2", "Three Similar Triplets", 120),
        new("7.1", "Nine-Tile Straight", 40),
        new("7.2.1", "Three Consecutive Triplets", 100),
        new("7.2.2", "Four Consecutive Triplets", 200),
        new("8.1.1", "Mixed Lesser Terminals", 40),
        new("8.1.2", "Pure Lesser Terminals", 50),
        new("8.1.3", "Mixed Greater Terminals", 100),
        new("8.1.4", "Pure Greater Terminals", 400),
        new("9.1.1", "Final Draw", 10),
        new("9.1.2", "Final Discard", 10),
        new("9.2", "Win on Kong", 10),
        new("9.3", "Robbing a Kong", 10),
        new("9.4.1", "Blessing of Heaven", 155),
        new("9.4.2", "Blessing of Earth", 155),
        new("10.1", "Thirteen Terminals", 160),
        new("10.2", "Seven Pairs", 30),
    ];

    private static readonly Dictionary<string, PatternInfo> ByNumber = All.ToDictionary(p => p.Number);
    private static readonly Dictionary<string, PatternInfo> ByName = All.ToDictionary(p => p.Name, StringComparer.OrdinalIgnoreCase);

    // Irregular hands have no sets, so only these go with them (Zung Jung 10.0).
    private static readonly HashSet<string> WithSevenPairs = ["1.3", "2.1.1", "2.1.2", "3.4", "8.1.3", "8.1.4"];

    public static PatternInfo Get(string number) => ByNumber[number];

    public static PatternInfo? Find(string name) => ByName.GetValueOrDefault(name);

    /// <summary>
    /// Whether the pattern can go with how the hand was won: a self-drawn win can't be Final Discard,
    /// Robbing a Kong or Blessing of Earth, and a win on a discard can't be Final Draw, Win on Kong or
    /// Blessing of Heaven.
    /// </summary>
    public static bool FitsWin(PatternInfo pattern, bool selfDrawn) => pattern.Number switch
    {
        "9.1.2" or "9.3" or "9.4.2" => !selfDrawn,
        "9.1.1" or "9.2" or "9.4.1" => selfDrawn,
        _ => true,
    };

    /// <summary>Whether two patterns can be in one hand: not the same series, and nothing needing sets with an irregular hand.</summary>
    public static bool Compatible(PatternInfo a, PatternInfo b)
    {
        if (a.Series == b.Series) return false;
        return FitsIrregular(a, b) && FitsIrregular(b, a);

        static bool FitsIrregular(PatternInfo irregular, PatternInfo other) => irregular.Number switch
        {
            "10.1" => other.IsBonus,
            "10.2" => other.IsBonus || WithSevenPairs.Contains(other.Number),
            _ => true,
        };
    }

    /// <summary>
    /// Scores a hand from the patterns the scorekeeper picked, with the scorer's limit and Chicken Hand rules.
    /// </summary>
    /// <param name="picks">Each pattern once, with how many sets for Value Honor (1 otherwise).</param>
    /// <exception cref="ArgumentException">The picks can't be one hand: see the message.</exception>
    public static HandScore Score(IReadOnlyCollection<(PatternInfo Pattern, int Count)> picks, bool selfDrawn, ZungJungSettings settings)
    {
        ArgumentNullException.ThrowIfNull(picks);
        ArgumentNullException.ThrowIfNull(settings);
        var list = picks.ToList();
        for (var i = 0; i < list.Count; i++)
        {
            var (p, count) = list[i];
            if (!ByNumber.TryGetValue(p.Number, out var known) || known != p) throw new ArgumentException($"{p.Name} isn't a Zung Jung pattern.", nameof(picks));
            if (count < 1 || count > (p.PerSet ? MaxPerSet : 1)) throw new ArgumentException($"{p.Name} can't count {count} times.", nameof(picks));
            if (!FitsWin(p, selfDrawn)) throw new ArgumentException($"{p.Name} doesn't go with a {(selfDrawn ? "self-drawn win" : "win on a discard")}.", nameof(picks));
            for (var j = 0; j < i; j++)
                if (!Compatible(list[j].Pattern, p)) throw new ArgumentException($"{list[j].Pattern.Name} and {p.Name} can't both count.", nameof(picks));
        }
        return ZungJungScorer.ApplyLimit([.. list.OrderBy(x => x.Pattern.Number, NumberOrder.Instance).Select(x => x.Pattern.Scored(x.Count))], settings);
    }

    /// <summary>
    /// The score behind the pattern names a win was recorded with ("Value Honor ×2"), for showing a hand
    /// whose tiles weren't kept. Null when a name isn't a Zung Jung pattern.
    /// </summary>
    public static HandScore? FromNames(IEnumerable<string> names, ZungJungSettings settings)
    {
        var picks = new List<ScoredPattern>();
        foreach (var name in names)
        {
            var (bare, count) = SplitCount(name);
            if (string.Equals(bare, ChickenHand, StringComparison.OrdinalIgnoreCase)) continue;
            if (Find(bare) is not { } p) return null;
            picks.Add(p.Scored(count));
        }
        return ZungJungScorer.ApplyLimit(picks, settings);
    }

    /// <summary>The name a pattern is recorded with: "Value Honor ×2" when it counts more than once.</summary>
    public static string RecordedName(ScoredPattern p) => p.Count > 1 ? $"{p.Name} ×{p.Count}" : p.Name;

    private static (string Name, int Count) SplitCount(string name)
    {
        var at = name.LastIndexOf(" ×", StringComparison.Ordinal);
        return at > 0 && int.TryParse(name.AsSpan(at + 2), out var n) && n > 0 ? (name[..at], n) : (name, 1);
    }

    /// <summary>Orders section numbers as numbers: 9.4 before 10.1.</summary>
    private sealed class NumberOrder : IComparer<string>
    {
        public static readonly NumberOrder Instance = new();

        public int Compare(string? x, string? y)
        {
            var a = (x ?? "").Split('.');
            var b = (y ?? "").Split('.');
            for (var i = 0; i < Math.Max(a.Length, b.Length); i++)
            {
                var c = (i < a.Length ? int.Parse(a[i]) : -1).CompareTo(i < b.Length ? int.Parse(b[i]) : -1);
                if (c != 0) return c;
            }
            return 0;
        }
    }
}
