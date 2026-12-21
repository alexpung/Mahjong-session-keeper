namespace MahjongSessionKeeper.Domain.Rules.Japanese;

/// <summary>The limit hands, from mangan up.</summary>
public enum RiichiLimit
{
    None,
    Mangan,
    Haneman,
    Baiman,
    Sanbaiman,
    Yakuman,
}

/// <summary>What a riichi hand is worth: its han and fu, or how many yakuman.</summary>
/// <param name="Yakuman">How many yakuman (0 for an ordinary hand); a kazoe yakuman counts as 1.</param>
public sealed record RiichiValue(int Han, int Fu, int Yakuman = 0)
{
    public const int MaxHan = 99;
    public const int MaxFu = 130;
    public const int MaxYakuman = 6;

    /// <summary>Problems with the numbers; empty when they are fine.</summary>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (Yakuman is < 0 or > MaxYakuman) errors.Add($"A hand can be at most {MaxYakuman} yakuman.");
        if (Yakuman == 0)
        {
            if (Han is < 1 or > MaxHan) errors.Add("A winning hand has at least 1 han.");
            if (Fu is < 20 or > MaxFu || (Fu != 25 && Fu % 10 != 0)) errors.Add("Fu is 20, 25, or a multiple of 10 up to 130.");
        }
        return errors;
    }
}

/// <summary>Turns han and fu into points and payments (the standard table).</summary>
public static class RiichiPoints
{
    public const int PlayerCount = 4;

    /// <summary>Basic points: fu × 2^(han + 2), with the limits from mangan (2,000) up.</summary>
    public static int BasePoints(RiichiValue value, JapaneseSettings settings)
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(settings);
        if (value.Yakuman > 0) return 8000 * value.Yakuman;
        return Limit(value, settings) switch
        {
            RiichiLimit.Yakuman => 8000,
            RiichiLimit.Sanbaiman => 6000,
            RiichiLimit.Baiman => 4000,
            RiichiLimit.Haneman => 3000,
            RiichiLimit.Mangan => 2000,
            _ => value.Fu * (1 << (value.Han + 2)),
        };
    }

    /// <summary>The limit the hand reaches, if any.</summary>
    public static RiichiLimit Limit(RiichiValue value, JapaneseSettings settings)
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(settings);
        if (value.Yakuman > 0) return RiichiLimit.Yakuman;
        var han = value.Han;
        if (han >= 13) return settings.KazoeYakuman ? RiichiLimit.Yakuman : RiichiLimit.Sanbaiman;
        if (han >= 11) return RiichiLimit.Sanbaiman;
        if (han >= 8) return RiichiLimit.Baiman;
        if (han >= 6) return RiichiLimit.Haneman;
        if (han == 5) return RiichiLimit.Mangan;
        var basic = value.Fu * (1 << (han + 2));
        if (basic >= 2000) return RiichiLimit.Mangan;
        if (settings.KiriageMangan && basic >= 1920) return RiichiLimit.Mangan;
        return RiichiLimit.None;
    }

    private static int Up(int points) => (points + 99) / 100 * 100;

    /// <summary>
    /// What each seat pays for the hand alone (no honba, no riichi sticks): positive for the winner.
    /// </summary>
    /// <param name="discarder">Seat that dealt the winning tile, or null for tsumo.</param>
    public static int[] HandPayments(int basePoints, int winner, int? discarder, int dealer)
    {
        var deltas = new int[PlayerCount];
        var winnerIsDealer = winner == dealer;
        if (discarder is { } d)
        {
            var points = Up(basePoints * (winnerIsDealer ? 6 : 4));
            deltas[d] -= points;
            deltas[winner] += points;
            return deltas;
        }
        for (var seat = 0; seat < PlayerCount; seat++)
        {
            if (seat == winner) continue;
            var pays = Up(basePoints * (winnerIsDealer || seat == dealer ? 2 : 1));
            deltas[seat] -= pays;
            deltas[winner] += pays;
        }
        return deltas;
    }

    /// <summary>
    /// The full change for each seat when a hand is won: the hand, the honba (300 a stack, from the discarder or
    /// 100 from each on tsumo), the riichi sticks declared this hand (−1,000 each) and the pot to the winner.
    /// </summary>
    /// <param name="riichi">Seats that declared riichi this hand.</param>
    /// <param name="pot">Riichi sticks left on the table from earlier hands.</param>
    public static int[] WinDeltas(int basePoints, int winner, int? discarder, int dealer, int honba,
        IReadOnlyList<bool> riichi, int pot)
    {
        var deltas = HandPayments(basePoints, winner, discarder, dealer);
        for (var seat = 0; seat < PlayerCount; seat++)
        {
            if (seat == winner) continue;
            var bonus = discarder is null ? JapaneseSettings.HonbaTsumo * honba : seat == discarder ? JapaneseSettings.HonbaRon * honba : 0;
            deltas[seat] -= bonus;
            deltas[winner] += bonus;
        }
        var sticks = pot;
        for (var seat = 0; seat < PlayerCount; seat++)
        {
            if (!riichi[seat]) continue;
            deltas[seat] -= JapaneseSettings.RiichiStick;
            sticks++;
        }
        deltas[winner] += sticks * JapaneseSettings.RiichiStick;
        return deltas;
    }

    /// <summary>
    /// The change for each seat at an exhaustive draw: 3,000 from the players not ready to those ready, and
    /// −1,000 for each riichi declared this hand (the sticks stay on the table).
    /// </summary>
    /// <param name="nagashi">Seats paid a nagashi mangan (as a mangan tsumo); then nobody pays for being not ready.</param>
    /// <param name="dealer">The dealer, for the nagashi payments.</param>
    public static int[] DrawDeltas(IReadOnlyList<bool> tenpai, IReadOnlyList<bool> riichi, bool exhaustive,
        IReadOnlyList<bool>? nagashi = null, int dealer = 0)
    {
        var deltas = new int[PlayerCount];
        var ready = tenpai.Count(t => t);
        if (exhaustive && nagashi is not null && nagashi.Any(n => n))
        {
            for (var seat = 0; seat < PlayerCount; seat++)
            {
                if (!nagashi[seat]) continue;
                var paid = HandPayments(2000, seat, null, dealer);
                for (var i = 0; i < PlayerCount; i++) deltas[i] += paid[i];
            }
        }
        else if (exhaustive && ready is > 0 and < PlayerCount)
        {
            for (var seat = 0; seat < PlayerCount; seat++)
                deltas[seat] += tenpai[seat] ? JapaneseSettings.NotenPayment / ready : -JapaneseSettings.NotenPayment / (PlayerCount - ready);
        }
        for (var seat = 0; seat < PlayerCount; seat++)
            if (riichi[seat]) deltas[seat] -= JapaneseSettings.RiichiStick;
        return deltas;
    }
}
