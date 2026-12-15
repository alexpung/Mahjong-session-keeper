using System.Collections.Immutable;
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
public sealed record WinRecord(
    int Winner,
    bool SelfDrawn,
    int? Discarder,
    int HandValue,
    ImmutableArray<int> PaymentDeltas,
    ImmutableArray<string> Patterns,
    DateTimeOffset At,
    WinDetails? Details = null) : HandRecord(At)
{
    public override ImmutableArray<int> Deltas => PaymentDeltas;
}

/// <summary>A hand nobody won (wall exhausted).</summary>
public sealed record DrawRecord(DateTimeOffset At) : HandRecord(At)
{
    public override ImmutableArray<int> Deltas { get; } = [0, 0, 0, 0];
}

/// <summary>The tiles of a winning hand and the patterns it scored.</summary>
/// <param name="ConcealedTiles">Tiles not in a declared meld, including the winning tile.</param>
/// <param name="Melds">Declared melds: exposed sets and concealed kongs.</param>
/// <param name="Note">Explains a limit or Chicken Hand, if one applied.</param>
public sealed record WinDetails(
    ImmutableArray<Tile> ConcealedTiles,
    ImmutableArray<Meld> Melds,
    Tile WinningTile,
    ImmutableArray<ScoredPattern> Patterns,
    string? Note)
{
    public static WinDetails From(WinningHand hand, HandScore score) =>
        new([.. hand.ConcealedTiles], [.. hand.Melds], hand.WinningTile, [.. score.Patterns], score.Note);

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
