using MahjongSessionKeeper.Domain.Sessions;
using MahjongSessionKeeper.Domain.Tiles;

namespace MahjongSessionKeeper.Domain.Rules.ZungJung.Scoring;

public enum MeldKind
{
    Chow,
    Pung,
    Kong,
}

/// <summary>A set declared during play: an exposed chow, pung or kong, or a concealed kong.</summary>
/// <param name="First">Lowest tile of a chow, or the tile of a pung or kong.</param>
/// <param name="Concealed">Only kongs can be concealed.</param>
public sealed record Meld(MeldKind Kind, Tile First, bool Concealed = false)
{
    public static Meld Chow(Tile first) => new(MeldKind.Chow, first);
    public static Meld Pung(Tile tile) => new(MeldKind.Pung, tile);
    public static Meld Kong(Tile tile, bool concealed = false) => new(MeldKind.Kong, tile, concealed);

    public IEnumerable<Tile> Tiles => Kind switch
    {
        MeldKind.Chow => [First, new Tile(First.Index + 1), new Tile(First.Index + 2)],
        MeldKind.Pung => [First, First, First],
        _ => [First, First, First, First],
    };
}

/// <summary>Things about how the hand was won that the tiles alone don't show (Zung Jung 9.0).</summary>
[Flags]
public enum WinBonus
{
    None = 0,
    FinalDraw = 1,        // 9.1.1 self-drawn on the last wall tile
    FinalDiscard = 2,     // 9.1.2 won on the last discard
    WinOnKong = 4,        // 9.2   self-drawn on a kong replacement tile
    RobbingKong = 8,      // 9.3   won on a tile another player added to an exposed pung
    BlessingOfHeaven = 16, // 9.4.1 dealer wins on the initial deal
    BlessingOfEarth = 32,  // 9.4.2 non-dealer wins on the dealer's first discard
}

/// <summary>Everything needed to score a winning hand.</summary>
/// <param name="ConcealedTiles">Tiles not in a declared meld, including the winning tile.</param>
/// <param name="Melds">Declared melds (exposed sets and concealed kongs).</param>
/// <param name="WinningTile">The tile the hand won on; must be among <paramref name="ConcealedTiles"/>.</param>
/// <param name="SelfDrawn">True when won by self-draw, false when won on a discard.</param>
/// <param name="SeatWind">The winner's seat wind (for Value Honor).</param>
public sealed record WinningHand(
    IReadOnlyList<Tile> ConcealedTiles,
    IReadOnlyList<Meld> Melds,
    Tile WinningTile,
    bool SelfDrawn,
    Wind SeatWind,
    WinBonus Bonuses = WinBonus.None)
{
    public IEnumerable<Tile> AllTiles => ConcealedTiles.Concat(Melds.SelectMany(m => m.Tiles));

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

        if (SelfDrawn && Bonuses.HasFlag(WinBonus.FinalDiscard)) errors.Add("Final Discard needs a win on a discard.");
        if (SelfDrawn && Bonuses.HasFlag(WinBonus.RobbingKong)) errors.Add("Robbing a Kong needs a win on a discard.");
        if (!SelfDrawn && Bonuses.HasFlag(WinBonus.FinalDraw)) errors.Add("Final Draw needs a self-drawn win.");
        if (!SelfDrawn && Bonuses.HasFlag(WinBonus.WinOnKong)) errors.Add("Win on Kong needs a self-drawn win.");
        if (!SelfDrawn && Bonuses.HasFlag(WinBonus.BlessingOfHeaven)) errors.Add("Blessing of Heaven needs a self-drawn win.");
        if (SelfDrawn && Bonuses.HasFlag(WinBonus.BlessingOfEarth)) errors.Add("Blessing of Earth needs a win on a discard.");
        if (Bonuses.HasFlag(WinBonus.BlessingOfHeaven) && SeatWind != Wind.East) errors.Add("Only the dealer can have Blessing of Heaven.");
        if (Bonuses.HasFlag(WinBonus.BlessingOfEarth) && SeatWind == Wind.East) errors.Add("The dealer can't have Blessing of Earth.");
        return errors;
    }
}
