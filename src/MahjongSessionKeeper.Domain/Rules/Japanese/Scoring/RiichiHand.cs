using MahjongSessionKeeper.Domain.Rules.ZungJung.Scoring;
using MahjongSessionKeeper.Domain.Sessions;
using MahjongSessionKeeper.Domain.Tiles;

namespace MahjongSessionKeeper.Domain.Rules.Japanese.Scoring;

/// <summary>Whether the winner had declared riichi.</summary>
public enum RiichiCall
{
    None,
    Riichi,
    /// <summary>Riichi declared on the first uninterrupted turn (daburu riichi).</summary>
    DoubleRiichi,
}

/// <summary>Things about how a riichi hand was won that the tiles alone don't show.</summary>
[Flags]
public enum RiichiBonus
{
    None = 0,
    /// <summary>Won within one go-around of declaring riichi, with no call in between.</summary>
    Ippatsu = 1,
    /// <summary>Self-drawn on the last tile of the wall (haitei), or won on the last discard (houtei).</summary>
    LastTile = 2,
    /// <summary>Self-drawn on a kong replacement tile (rinshan kaihou).</summary>
    AfterKong = 4,
    /// <summary>Won on a tile another player added to a pung (chankan).</summary>
    RobbingKong = 8,
    /// <summary>Dealer self-draws on the initial deal (tenhou), or a non-dealer on their first, uninterrupted draw (chiihou).</summary>
    FirstDraw = 16,
    /// <summary>A non-dealer won on a discard before their first draw, with no calls (renhou).</summary>
    Renhou = 32,
}

/// <summary>Everything needed to score a riichi hand.</summary>
/// <param name="ConcealedTiles">Tiles not in a declared meld, including the winning tile.</param>
/// <param name="Melds">Declared melds: chi, pon, open kongs and concealed kongs.</param>
/// <param name="WinningTile">The tile the hand won on; must be among <paramref name="ConcealedTiles"/>.</param>
/// <param name="SelfDrawn">True for tsumo, false for ron.</param>
/// <param name="DoraIndicators">The dora indicators shown (kong dora included).</param>
/// <param name="UraIndicators">The ura-dora indicators; they count only after riichi.</param>
/// <param name="RedFives">How many red fives the hand holds.</param>
public sealed record RiichiHand(
    IReadOnlyList<Tile> ConcealedTiles,
    IReadOnlyList<Meld> Melds,
    Tile WinningTile,
    bool SelfDrawn,
    Wind SeatWind,
    Wind RoundWind,
    RiichiCall Riichi = RiichiCall.None,
    RiichiBonus Bonuses = RiichiBonus.None,
    IReadOnlyList<Tile>? DoraIndicators = null,
    IReadOnlyList<Tile>? UraIndicators = null,
    int RedFives = 0)
{
    public const int MaxIndicators = 5;

    public IReadOnlyList<Tile> Dora => DoraIndicators ?? [];
    public IReadOnlyList<Tile> Ura => UraIndicators ?? [];

    public IEnumerable<Tile> AllTiles => ConcealedTiles.Concat(Melds.SelectMany(m => m.Tiles));

    /// <summary>No chi, pon or open kong (a concealed kong keeps the hand closed).</summary>
    public bool IsClosed => Melds.All(m => m.Concealed);

    public bool IsDealer => SeatWind == Wind.East;

    /// <summary>The tile an indicator points to: the next in its suit, winds and dragons in their own cycles.</summary>
    public static Tile DoraFrom(Tile indicator) => indicator.Suit switch
    {
        Suit.Wind => Tile.Wind(indicator.Rank % 4 + 1),
        Suit.Dragon => Tile.Dragon(indicator.Rank % 3 + 1),
        _ => Tile.Number(indicator.Suit, indicator.Rank % 9 + 1),
    };

    /// <summary>Problems that make the hand impossible to score; empty when it is a complete hand.</summary>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        var expected = 14 - 3 * Melds.Count;
        if (ConcealedTiles.Count != expected)
            errors.Add(Melds.Count == 0
                ? $"A winning hand has 14 tiles (plus one for each kong); this one has {ConcealedTiles.Count}."
                : $"With {Melds.Count} declared meld{(Melds.Count == 1 ? "" : "s")} there should be {expected} other tiles, not {ConcealedTiles.Count}.");

        foreach (var m in Melds)
        {
            if (m.Kind == MeldKind.Chow && (m.First.IsHonor || m.First.Rank > 7))
                errors.Add($"A chow cannot start at {m.First}.");
            if (m.Concealed && m.Kind != MeldKind.Kong)
                errors.Add("Only a kong can be declared concealed.");
        }

        var over = AllTiles.GroupBy(t => t).Where(g => g.Count() > 4).Select(g => g.Key.ToString()).ToList();
        if (over.Count > 0) errors.Add($"There are only 4 of each tile; too many {string.Join(", ", over)}.");

        if (!ConcealedTiles.Contains(WinningTile))
            errors.Add("Choose the winning tile from the tiles in hand.");

        if (Riichi != RiichiCall.None && !IsClosed) errors.Add("Riichi needs a closed hand.");
        if (Bonuses.HasFlag(RiichiBonus.Ippatsu) && Riichi == RiichiCall.None) errors.Add("Ippatsu needs riichi.");
        if (Bonuses.HasFlag(RiichiBonus.AfterKong) && !SelfDrawn) errors.Add("Rinshan needs a self-drawn win.");
        if (Bonuses.HasFlag(RiichiBonus.AfterKong) && !Melds.Any(m => m.Kind == MeldKind.Kong))
            errors.Add("Rinshan needs a kong in the hand.");
        if (Bonuses.HasFlag(RiichiBonus.RobbingKong) && SelfDrawn) errors.Add("Robbing a kong needs a win on a discard.");
        if (Bonuses.HasFlag(RiichiBonus.FirstDraw) && (!SelfDrawn || Melds.Count > 0 || Riichi != RiichiCall.None))
            errors.Add("Tenhou and chiihou need a self-drawn win on the first draw, with no calls.");
        if (Bonuses.HasFlag(RiichiBonus.Renhou) && (SelfDrawn || IsDealer || Melds.Count > 0 || Riichi != RiichiCall.None))
            errors.Add("Renhou needs a non-dealer's win on a discard before their first draw, with no calls.");
        if (Dora.Count > MaxIndicators || Ura.Count > MaxIndicators) errors.Add($"There are at most {MaxIndicators} dora indicators.");
        if (Ura.Count > 0 && Riichi == RiichiCall.None) errors.Add("Ura dora count only after riichi.");
        if (RedFives < 0 || RedFives > AllTiles.Count(t => t.IsNumber && t.Rank == 5))
            errors.Add("The hand doesn't hold that many fives.");
        return errors;
    }
}
