using System.Collections.Immutable;
using MahjongSessionKeeper.Domain.Rules.Japanese;
using MahjongSessionKeeper.Domain.Rules.ZungJung.Scoring;
using MahjongSessionKeeper.Domain.Tiles;

namespace MahjongSessionKeeper.Domain.Sessions;

/// <summary>The outcome of one hand.</summary>
public abstract record HandRecord
{
    private protected HandRecord(DateTimeOffset finishedAt) => FinishedAt = finishedAt;

    public DateTimeOffset FinishedAt { get; }

    /// <summary>Point change for each seat.</summary>
    public abstract ImmutableArray<int> Deltas { get; }
}

/// <summary>A hand somebody won.</summary>
/// <param name="Discarder">Seat that dealt the winning tile, or null when self-drawn or not recorded.</param>
/// <param name="SelfDrawn">True when the winner drew the winning tile.</param>
/// <param name="Patterns">Scoring patterns, for display (may be empty when the value was entered by hand).</param>
/// <param name="Details">The winning hand and how it scored, when known (for the big-screen display).</param>
/// <param name="HanFu">Riichi: the han and fu (or yakuman) the hand scored. <paramref name="HandValue"/> is then the
/// points the hand itself paid, without honba or riichi sticks.</param>
/// <param name="Riichi">Riichi: the seats that declared riichi this hand (default when none did or for other rules).</param>
/// <param name="SameDiscard">Riichi: another player also won on the discard of the hand before (double or triple ron);
/// this record belongs to that hand.</param>
public sealed record WinRecord(
    int Winner,
    bool SelfDrawn,
    int? Discarder,
    int HandValue,
    ImmutableArray<int> PaymentDeltas,
    ImmutableArray<string> Patterns,
    DateTimeOffset At,
    WinDetails? Details = null,
    RiichiValue? HanFu = null,
    ImmutableArray<bool> Riichi = default,
    bool SameDiscard = false) : HandRecord(At)
{
    public override ImmutableArray<int> Deltas => PaymentDeltas;

    /// <summary>Riichi: who was liable for a yakuman in the hand, besides whoever dealt in.</summary>
    public PaoLiability? Pao { get; init; }

    /// <summary>
    /// Riichi with chips: how many each player who pays gives the winner. Who that is, and the chips for going below zero,
    /// are worked out in <see cref="GameSession.ChipsOf"/>.
    /// </summary>
    public int Chips { get; init; }

    /// <summary>The seats that declared riichi this hand, a flag each.</summary>
    public ImmutableArray<bool> RiichiSeats => Riichi.IsDefaultOrEmpty ? HandRecords.None(PaymentDeltas.Length) : Riichi;
}

/// <summary>
/// A hand nobody won. In riichi, an exhaustive draw records who was ready (tenpai) and pays the noten
/// penalty; an abortive draw (four winds, nine terminals and the like) pays nothing.
/// </summary>
public sealed record DrawRecord(DateTimeOffset At) : HandRecord(At)
{
    /// <summary>Riichi: the seats that were ready at an exhaustive draw.</summary>
    public ImmutableArray<bool> Tenpai { get; init; } = HandRecords.NoSeats;

    /// <summary>Riichi: the seats that declared riichi this hand.</summary>
    public ImmutableArray<bool> Riichi { get; init; } = HandRecords.NoSeats;

    /// <summary>Riichi: seats paid a nagashi mangan at this exhaustive draw.</summary>
    public ImmutableArray<bool> Nagashi { get; init; } = HandRecords.NoSeats;

    /// <summary>Riichi: an abortive draw, where the dealer keeps the deal and nobody pays.</summary>
    public bool Abortive { get; init; }

    /// <summary>Noten payments and riichi sticks; all zero for other rules.</summary>
    public ImmutableArray<int> DrawDeltas { get; init; } = [0, 0, 0, 0];

    public override ImmutableArray<int> Deltas => DrawDeltas;
}

internal static class HandRecords
{
    public static readonly ImmutableArray<bool> NoSeats = None(GameSession.MaxPlayers);

    public static ImmutableArray<bool> None(int players) => [.. new bool[players]];
}

/// <summary>The tiles of a winning hand and the patterns it scored.</summary>
/// <param name="ConcealedTiles">Tiles not in a declared meld, including the winning tile.</param>
/// <param name="Melds">Declared melds: exposed sets and concealed kongs.</param>
/// <param name="Note">Explains a limit or Chicken Hand, if one applied.</param>
/// <param name="DoraIndicators">Riichi: the dora indicators (default for other rules).</param>
/// <param name="UraIndicators">Riichi: the ura-dora indicators, after riichi.</param>
/// <param name="RedFiveTiles">Riichi: the red fives in the hand, one entry per red tile (as its plain five, so 5p twice
/// for two red 5p). The winning tile is one of them when <paramref name="RedWinningTile"/>.</param>
/// <param name="RedWinningTile">The tile they won on is a red five.</param>
public sealed record WinDetails(
    ImmutableArray<Tile> ConcealedTiles,
    ImmutableArray<Meld> Melds,
    Tile WinningTile,
    ImmutableArray<ScoredPattern> Patterns,
    string? Note,
    ImmutableArray<Tile> DoraIndicators = default,
    ImmutableArray<Tile> UraIndicators = default,
    ImmutableArray<Tile> RedFiveTiles = default,
    bool RedWinningTile = false)
{
    /// <summary>Riichi with three players: the Norths set aside as dora.</summary>
    public int NorthDora { get; init; }

    public static WinDetails From(WinningHand hand, HandScore score) =>
        new([.. hand.ConcealedTiles], [.. hand.Melds], hand.WinningTile, [.. score.Patterns], score.Note);

    public static WinDetails From(Rules.Japanese.Scoring.RiichiHand hand, Rules.Japanese.Scoring.RiichiScore score) =>
        new([.. hand.ConcealedTiles], [.. hand.Melds], hand.WinningTile, [.. score.Yaku], score.Note, [.. hand.Dora], [.. hand.Ura]) { NorthDora = hand.NorthDora };

    public ImmutableArray<Tile> Dora => DoraIndicators.IsDefault ? [] : DoraIndicators;
    public ImmutableArray<Tile> Ura => UraIndicators.IsDefault ? [] : UraIndicators;
    public ImmutableArray<Tile> RedFives => RedFiveTiles.IsDefault ? [] : RedFiveTiles;

    /// <summary>The concealed tiles without (one copy of) the winning tile, sorted for display.</summary>
    public IEnumerable<Tile> RestOfHand
    {
        get
        {
            var rest = ConcealedTiles.ToList();
            rest.Remove(WinningTile);
            return rest.Order();
        }
    }
}
