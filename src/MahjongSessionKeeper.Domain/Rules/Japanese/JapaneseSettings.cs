namespace MahjongSessionKeeper.Domain.Rules.Japanese;

/// <summary>
/// Session settings for Japanese (riichi) mahjong. The defaults follow common league rules: 25,000 points
/// each, 30,000 returned, uma 10–20, open tanyao, red fives, no kiriage mangan, kazoe yakuman, the game
/// ends when a player goes below zero.
/// </summary>
public sealed record JapaneseSettings : RulesetSettings
{
    public const int DefaultStartingScore = 25_000;
    public const int DefaultReturnScore = 30_000;
    public const int MaxUma = 100;
    public const int RiichiStick = 1000;
    public const int HonbaRon = 300;
    public const int HonbaTsumo = 100;
    public const int NotenPayment = 3000;

    /// <summary>Rounds for an East-only game (tonpuusen) and an East–South game (hanchan).</summary>
    public const int EastOnly = 1;
    public const int EastSouth = 2;

    private readonly int returnScore = DefaultReturnScore;
    private readonly int umaSmall = 10;
    private readonly int umaLarge = 20;
    private readonly int redFives = 3;

    public override RulesetKind Kind => RulesetKind.Japanese;

    /// <summary>The score each player is measured against at the end (kaeshi). The difference from the starting
    /// score, from all four players, is the oka that goes to first place.</summary>
    public int ReturnScore
    {
        get => returnScore;
        init
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, MinStartingScore);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(value, MaxStartingScore);
            returnScore = value;
        }
    }

    /// <summary>Uma for 2nd place over 3rd (in thousands): 3rd pays it to 2nd.</summary>
    public int UmaSmall
    {
        get => umaSmall;
        init
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(value, MaxUma);
            umaSmall = value;
        }
    }

    /// <summary>Uma for 1st place over 4th (in thousands): 4th pays it to 1st.</summary>
    public int UmaLarge
    {
        get => umaLarge;
        init
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(value, MaxUma);
            umaLarge = value;
        }
    }

    /// <summary>Red fives in the set (0, 3 or 4); each is a dora.</summary>
    public int RedFives
    {
        get => redFives;
        init
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(value, 4);
            redFives = value;
        }
    }

    /// <summary>Tanyao counts with an open hand (kuitan).</summary>
    public bool OpenTanyao { get; init; } = true;

    /// <summary>4 han 30 fu and 3 han 60 fu are rounded up to mangan.</summary>
    public bool KiriageMangan { get; init; }

    /// <summary>13 han or more from ordinary yaku is a yakuman (kazoe); otherwise it stays sanbaiman.</summary>
    public bool KazoeYakuman { get; init; } = true;

    /// <summary>Yakuman add up (two yakuman in one hand pay double), and the four special waits count double.</summary>
    public bool DoubleYakuman { get; init; } = true;

    /// <summary>A pair of a wind that is both the seat and the round wind is worth 4 fu rather than 2.</summary>
    public bool DoubleWindPairFourFu { get; init; }

    /// <summary>At the last hand, a dealer who wins or is ready while in first place may end the game (agari-yame).</summary>
    public bool DealerMayEndInLead { get; init; } = true;

    /// <summary>
    /// When nobody has reached <see cref="ReturnScore"/> after the last round, play goes on into the next
    /// wind until someone does (at most one extra round).
    /// </summary>
    public bool PlayOnUntilReturnScore { get; init; }

    /// <summary>Riichi sticks still on the table when the game ends go to the player in first place
    /// (otherwise they are left out of the scores).</summary>
    public bool LeftoverSticksToFirst { get; init; } = true;

    /// <summary>On a discard win the discarder pays the whole hand.</summary>
    public override bool PaymentDependsOnDiscarder => true;

    /// <summary>Riichi payments depend on the dealer, the honba and the pot: use <see cref="Sessions.GameSession.RecordRiichiWin"/>.</summary>
    public override int[] Payout(int handValue, int winner, int? discarder) =>
        throw new NotSupportedException("Riichi payments depend on the han and fu.");

    /// <summary>Uma by final place, in thousands: +large, +small, −small, −large.</summary>
    public IReadOnlyList<int> Uma => [UmaLarge, UmaSmall, -UmaSmall, -UmaLarge];

    /// <summary>The oka in points: what all four put in above the starting score, paid to first place.</summary>
    public int Oka => (ReturnScore - StartingScore) * 4;

    /// <summary>A hanchan (East and South rounds), 25,000 start, 30,000 return, uma 10–20.</summary>
    public static JapaneseSettings Default { get; } = new()
    {
        Length = new RoundLimit(EastSouth),
        StartingScore = DefaultStartingScore,
        AllowNegativeScores = false,
    };
}
