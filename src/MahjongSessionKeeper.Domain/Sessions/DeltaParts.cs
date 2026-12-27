using System.Collections.Immutable;
using MahjongSessionKeeper.Domain.Rules.Japanese;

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

    /// <summary>The whole change for each seat.</summary>
    public int[] Total => [.. Plus(Hand, Plus(Honba, Sticks))];

    /// <summary>The parts of a win still being entered: see <see cref="RiichiPoints.WinDeltas"/>.</summary>
    public static DeltaParts OfWin(int basePoints, int winner, int? discarder, HandPosition position, IReadOnlyList<bool> riichi, JapaneseSettings rules)
    {
        ImmutableArray<int> At(int honba, IReadOnlyList<bool> declared, int pot) =>
            [.. RiichiPoints.WinDeltas(basePoints, winner, discarder, position.Dealer, honba, declared, pot, rules)];
        var none = HandRecords.None(rules.Players);
        var hand = At(0, none, 0);
        return new(hand, Plus(At(position.Honba, none, 0), hand, -1), Plus(At(0, riichi, position.Pot), hand, -1));
    }

    /// <summary>What changed from <paramref name="before"/> to this.</summary>
    public DeltaParts Since(DeltaParts before)
    {
        ArgumentNullException.ThrowIfNull(before);
        return new(Plus(Hand, before.Hand, -1), Plus(Honba, before.Honba, -1), Plus(Sticks, before.Sticks, -1));
    }

    internal static DeltaParts Only(ImmutableArray<int> hand) => new(hand, [.. new int[hand.Length]], [.. new int[hand.Length]]);

    internal DeltaParts Plus(DeltaParts other) => new(Plus(Hand, other.Hand), Plus(Honba, other.Honba), Plus(Sticks, other.Sticks));

    private static ImmutableArray<int> Plus(ImmutableArray<int> a, ImmutableArray<int> b, int sign = 1) => [.. a.Zip(b, (x, y) => x + sign * y)];
}
