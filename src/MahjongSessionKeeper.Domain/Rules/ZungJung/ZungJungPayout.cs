namespace MahjongSessionKeeper.Domain.Rules.ZungJung;

/// <summary>Works out who pays whom when a Zung Jung hand is won.</summary>
public static class ZungJungPayout
{
    public const int PlayerCount = 4;

    /// <summary>
    /// Returns the point change for each seat (0–3); the changes add up to zero.
    /// </summary>
    /// <param name="handValue">Points the winning hand is worth.</param>
    /// <param name="winner">Seat of the winner.</param>
    /// <param name="discarder">Seat that dealt the winning tile, or null for a self-drawn win.</param>
    public static int[] Calculate(ZungJungSettings settings, int handValue, int winner, int? discarder)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentOutOfRangeException.ThrowIfNegative(handValue);
        CheckSeat(winner, nameof(winner));
        if (discarder is { } d)
        {
            CheckSeat(d, nameof(discarder));
            if (d == winner)
                throw new ArgumentException("The winner cannot also be the discarder.", nameof(discarder));
        }

        var deltas = new int[PlayerCount];
        for (var seat = 0; seat < PlayerCount; seat++)
        {
            if (seat == winner) continue;
            deltas[seat] = -AmountPaid(settings, handValue, seat, discarder);
            deltas[winner] -= deltas[seat];
        }
        return deltas;
    }

    private static int AmountPaid(ZungJungSettings settings, int handValue, int payer, int? discarder)
    {
        // Self-drawn wins, and discard wins under "everyone pays the same": everyone pays the hand value.
        if (discarder is null || settings.DiscardPayout == DiscardPayout.EveryonePaysSame)
            return handValue;

        var capped = Math.Min(handValue, settings.DiscardCap);
        var excess = handValue - capped;

        // The discarder pays its own share plus the excess for both other losers.
        return payer == discarder ? capped + excess * (PlayerCount - 1) : capped;
    }

    private static void CheckSeat(int seat, string name)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(seat, name);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(seat, PlayerCount, name);
    }
}
