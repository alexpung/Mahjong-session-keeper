using System.Collections.Immutable;

namespace MahjongSessionKeeper.Domain.Sessions;

/// <summary>
/// What a riichi hand's point changes are made of, for each seat; the three always add up to the change.
/// </summary>
/// <param name="Hand">The winning hand's own payments, or the payments at a draw.</param>
/// <param name="Honba">The honba paid to the winner.</param>
/// <param name="Sticks">Riichi sticks won, less the seat's own stick put out this hand.</param>
public sealed record DeltaParts(ImmutableArray<int> Hand, ImmutableArray<int> Honba, ImmutableArray<int> Sticks)
{
    /// <summary>True when something besides the hand itself moved points.</summary>
    public bool Mixed => Honba.Any(v => v != 0) || Sticks.Any(v => v != 0);

    internal static DeltaParts Only(ImmutableArray<int> hand) => new(hand, [0, 0, 0, 0], [0, 0, 0, 0]);

    internal DeltaParts Plus(DeltaParts other) => new(Sum(Hand, other.Hand), Sum(Honba, other.Honba), Sum(Sticks, other.Sticks));

    private static ImmutableArray<int> Sum(ImmutableArray<int> a, ImmutableArray<int> b) => [.. a.Zip(b, (x, y) => x + y)];
}
