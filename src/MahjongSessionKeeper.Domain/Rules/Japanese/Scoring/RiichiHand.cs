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
    /// <summary>Won on the discard another player declared riichi with (tsubame gaeshi, a local yaku).</summary>
    RiichiDiscard = 64,
    /// <summary>Won on the tile another player discarded after a kong (kanburi, a local yaku).</summary>
    KongDiscard = 128,
}

/// <summary>Everything needed to score a riichi hand.</summary>
/// <param name="ConcealedTiles">Tiles not in a declared meld, including the winning tile.</param>
/// <param name="Melds">Declared melds: chi, pon, open kongs and concealed kongs.</param>
/// <param name="WinningTile">The tile the hand won on; must be among <paramref name="ConcealedTiles"/>.</param>
/// <param name="SelfDrawn">True for tsumo, false for ron.</param>
/// <param name="DoraIndicators">The dora indicators shown (kong dora included).</param>
/// <param name="UraIndicators">The ura-dora indicators; they count only after riichi.</param>
/// <param name="RedFives">How many red fives the hand holds.</param>
/// <param name="ThreePlayers">Three-player riichi: no 2–8 Characters, no chi.</param>
/// <param name="NorthDora">Three players: the Norths set aside, each a dora. They aren't part of the hand.</param>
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
    int RedFives = 0,
    bool ThreePlayers = false,
    int NorthDora = 0)
{
    public const int MaxIndicators = 5;

    public IReadOnlyList<Tile> Dora => DoraIndicators ?? [];
    public IReadOnlyList<Tile> Ura => UraIndicators ?? [];

    public IEnumerable<Tile> AllTiles => ConcealedTiles.Concat(Melds.SelectMany(m => m.Tiles));

    /// <summary>No chi, pon or open kong (a concealed kong keeps the hand closed).</summary>
    public bool IsClosed => Melds.All(m => m.Concealed);

    public bool IsDealer => SeatWind == Wind.East;

    /// <summary>2–8 Characters are left out of the set when three play.</summary>
    public static bool IsInThreePlayerSet(Tile tile) => tile.Suit != Suit.Characters || tile.IsTerminal;

    /// <summary>The tile an indicator points to: the next in its suit, winds and dragons in their own cycles.</summary>
    /// <param name="threePlayers">With three players the 1 Characters points to the 9.</param>
    public static Tile DoraFrom(Tile indicator, bool threePlayers = false) => indicator.Suit switch
    {
        Suit.Characters when threePlayers && indicator.Rank == 1 => Tile.Number(Suit.Characters, 9),
        Suit.Wind => Tile.Wind(indicator.Rank % 4 + 1),
        Suit.Dragon => Tile.Dragon(indicator.Rank % 3 + 1),
        _ => Tile.Number(indicator.Suit, indicator.Rank % 9 + 1),
    };

    /// <summary>How many dora an indicator makes of this hand; a North set aside counts too.</summary>
    public int CountPointedTo(Tile indicator)
    {
        var pointed = DoraFrom(indicator, ThreePlayers);
        return AllTiles.Count(t => t == pointed) + (pointed == Tile.Wind(4) ? NorthDora : 0);
    }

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

        if (ThreePlayers)
        {
            if (AllTiles.Concat(Dora).Concat(Ura).Any(t => !IsInThreePlayerSet(t))) errors.Add("Three-player riichi has no 2 to 8 Characters.");
            if (Melds.Any(m => m.Kind == MeldKind.Chow)) errors.Add("A chow can't be called with three players.");
        }
        if (NorthDora < 0 || (NorthDora > 0 && (!ThreePlayers || NorthDora + AllTiles.Count(t => t == Tile.Wind(4)) > 4)))
            errors.Add("There are only 4 Norths, counting those set aside.");

        var over = AllTiles.GroupBy(t => t).Where(g => g.Count() > 4).Select(g => g.Key.ToString()).ToList();
        if (over.Count > 0) errors.Add($"There are only 4 of each tile; too many {string.Join(", ", over)}.");

        if (!ConcealedTiles.Contains(WinningTile))
            errors.Add("Choose the winning tile from the tiles in hand.");

        if (Riichi != RiichiCall.None && !IsClosed) errors.Add("Riichi needs a closed hand.");
        if (Bonuses.HasFlag(RiichiBonus.Ippatsu) && Riichi == RiichiCall.None) errors.Add("Ippatsu needs riichi.");
        if (Bonuses.HasFlag(RiichiBonus.AfterKong) && !SelfDrawn) errors.Add("Rinshan needs a self-drawn win.");
        if (Bonuses.HasFlag(RiichiBonus.AfterKong) && NorthDora == 0 && !Melds.Any(m => m.Kind == MeldKind.Kong))
            errors.Add(ThreePlayers ? "Rinshan needs a kong in the hand or a North set aside." : "Rinshan needs a kong in the hand.");
        if (Bonuses.HasFlag(RiichiBonus.RobbingKong) && SelfDrawn) errors.Add("Robbing a kong needs a win on a discard.");
        if ((Bonuses & (RiichiBonus.RiichiDiscard | RiichiBonus.KongDiscard)) != 0 && (SelfDrawn || Bonuses.HasFlag(RiichiBonus.RobbingKong)))
            errors.Add("Tsubame gaeshi and kanburi need a win on a discard.");
        if (Bonuses.HasFlag(RiichiBonus.FirstDraw) && (!SelfDrawn || Melds.Count > 0 || Riichi != RiichiCall.None))
            errors.Add("Tenhou and chiihou need a self-drawn win on the first draw, with no calls.");
        if (Bonuses.HasFlag(RiichiBonus.Renhou) && (SelfDrawn || IsDealer || Melds.Count > 0 || Riichi != RiichiCall.None))
            errors.Add("Renhou needs a non-dealer's win on a discard before their first draw, with no calls.");
        if ((Bonuses & (RiichiBonus.FirstDraw | RiichiBonus.Renhou)) != 0 && NorthDora > 0)
            errors.Add("Setting a North aside counts as a call: no tenhou, chiihou or renhou.");
        if (Dora.Count > MaxIndicators || Ura.Count > MaxIndicators) errors.Add($"There are at most {MaxIndicators} dora indicators.");
        if (Ura.Count > 0 && Riichi == RiichiCall.None) errors.Add("Ura dora count only after riichi.");
        if (RedFives < 0 || RedFives > AllTiles.Count(t => t.IsNumber && t.Rank == 5))
            errors.Add("The hand doesn't hold that many fives.");
        return errors;
    }
}
