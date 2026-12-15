namespace MahjongSessionKeeper.Domain.Tiles;

public enum Suit
{
    Characters, // m (man)
    Dots,       // p (pin)
    Bamboo,     // s (sou)
    Wind,       // 1z–4z: East, South, West, North
    Dragon,     // 5z–7z: White, Green, Red
}

/// <summary>
/// One of the 34 tile kinds. Index 0–8 characters 1–9, 9–17 dots, 18–26 bamboo,
/// 27–30 winds (E S W N), 31–33 dragons (White, Green, Red).
/// Uses the common "1m / 5p / 7z" notation; red fives ("0m") read as ordinary fives.
/// </summary>
public readonly record struct Tile : IComparable<Tile>
{
    public const int KindCount = 34;

    public Tile(int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, KindCount);
        Index = index;
    }

    public int Index { get; }

    public Suit Suit => Index switch
    {
        < 9 => Suit.Characters,
        < 18 => Suit.Dots,
        < 27 => Suit.Bamboo,
        < 31 => Suit.Wind,
        _ => Suit.Dragon,
    };

    /// <summary>1–9 for number tiles; 1–4 for winds (E S W N); 1–3 for dragons (White Green Red).</summary>
    public int Rank => Suit switch
    {
        Suit.Wind => Index - 27 + 1,
        Suit.Dragon => Index - 31 + 1,
        _ => Index % 9 + 1,
    };

    public bool IsHonor => Index >= 27;
    public bool IsNumber => !IsHonor;
    public bool IsTerminal => IsNumber && Rank is 1 or 9;
    public bool IsTerminalOrHonor => IsHonor || IsTerminal;

    public static Tile Number(Suit suit, int rank)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(rank, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(rank, 9);
        return suit switch
        {
            Suit.Characters => new(rank - 1),
            Suit.Dots => new(9 + rank - 1),
            Suit.Bamboo => new(18 + rank - 1),
            _ => throw new ArgumentException("Not a number suit.", nameof(suit)),
        };
    }

    public static Tile Wind(int rank) => new(27 + rank - 1);
    public static Tile Dragon(int rank) => new(31 + rank - 1);

    public static IEnumerable<Tile> All => Enumerable.Range(0, KindCount).Select(i => new Tile(i));

    /// <summary>Parses "5m", "0p" (red five), "7z".</summary>
    public static Tile Parse(string s)
    {
        if (TryParse(s, out var tile)) return tile;
        throw new FormatException($"'{s}' is not a tile.");
    }

    public static bool TryParse(string? s, out Tile tile)
    {
        tile = default;
        if (s is not { Length: 2 } || !char.IsAsciiDigit(s[0])) return false;
        var n = s[0] - '0';
        switch (s[1])
        {
            case 'm' or 'p' or 's':
                if (n == 0) n = 5; // red five
                if (n is < 1 or > 9) return false;
                tile = Number(s[1] switch { 'm' => Suit.Characters, 'p' => Suit.Dots, _ => Suit.Bamboo }, n);
                return true;
            case 'z':
                if (n is < 1 or > 7) return false;
                tile = new Tile(27 + n - 1);
                return true;
            default:
                return false;
        }
    }

    /// <summary>Parses a compact hand string such as "123m456p789s11z" or "1m 2m 3m".</summary>
    public static List<Tile> ParseMany(string s)
    {
        var tiles = new List<Tile>();
        var digits = new List<char>();
        foreach (var c in s)
        {
            if (char.IsAsciiDigit(c)) digits.Add(c);
            else if (c is 'm' or 'p' or 's' or 'z')
            {
                if (digits.Count == 0) throw new FormatException($"Suit '{c}' has no numbers before it.");
                tiles.AddRange(digits.Select(d => Parse($"{d}{c}")));
                digits.Clear();
            }
            else if (!char.IsWhiteSpace(c)) throw new FormatException($"Unexpected '{c}'.");
        }
        if (digits.Count > 0) throw new FormatException("Numbers at the end have no suit.");
        return tiles;
    }

    public int CompareTo(Tile other) => Index.CompareTo(other.Index);

    /// <summary>Notation such as "5m", "9s", "7z".</summary>
    public override string ToString() => IsHonor ? $"{Index - 26}z" : $"{Rank}{"mps"[(int)Suit]}";

    /// <summary>English name, e.g. "5 Dots", "East Wind", "Red Dragon".</summary>
    public string Name => Suit switch
    {
        Suit.Characters => $"{Rank} Characters",
        Suit.Dots => $"{Rank} Dots",
        Suit.Bamboo => $"{Rank} Bamboo",
        Suit.Wind => $"{(Rank switch { 1 => "East", 2 => "South", 3 => "West", _ => "North" })} Wind",
        _ => $"{(Rank switch { 1 => "White", 2 => "Green", _ => "Red" })} Dragon",
    };
}
