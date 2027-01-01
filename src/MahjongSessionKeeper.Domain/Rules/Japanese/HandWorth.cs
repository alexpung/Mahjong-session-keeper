namespace MahjongSessionKeeper.Domain.Rules.Japanese;

/// <summary>What one riichi hand brings in by itself, without honba or riichi sticks, for a dealer or a non-dealer.</summary>
/// <param name="Points">All the winner gets.</param>
/// <param name="FromDealer">What the dealer pays on a non-dealer's tsumo; null otherwise.</param>
/// <param name="FromEach">What each (other) non-dealer pays on a tsumo; null on a ron, where the discarder pays it all.</param>
public sealed record HandWorth(int Points, int? FromDealer, int? FromEach)
{
    public static HandWorth Of(int basePoints, bool dealer, bool selfDrawn, JapaneseSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        // The dealer sits at 0. With three players seat 2 is still a non-dealer.
        var winner = dealer ? 0 : 1;
        var paid = RiichiPoints.HandPayments(basePoints, winner, selfDrawn ? null : 2, dealer: 0, settings);
        return new HandWorth(paid[winner], selfDrawn && !dealer ? -paid[0] : null, selfDrawn ? -paid[2] : null);
    }
}
