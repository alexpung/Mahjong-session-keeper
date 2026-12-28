namespace MahjongSessionKeeper.Domain.Rules.Japanese;

/// <summary>What happens when more than one player wins on the same discard.</summary>
public enum MultipleRon
{
    /// <summary>Only the first player in turn order after the discarder wins (atamahane).</summary>
    HeadBump,

    /// <summary>Every player who calls ron wins; the honba and the riichi sticks go to the first in turn order after the discarder (Tenhou).</summary>
    AllWin,

    /// <summary>Every winner is paid the honba and takes their own riichi stick back; other sticks go to the first in turn order (EMA).</summary>
    AllWinOwnSticksBack,

    /// <summary>Every winner is paid the honba; all the riichi sticks go to the first in turn order.</summary>
    AllWinHonbaEach,
}

/// <summary>
/// Pao: who feeds the last set of a yakuman the others could see coming (the third dragon of daisangen, the fourth wind
/// of daisuushii) is liable for it. They pay it alone on a tsumo, and half of it on someone else's discard.
/// </summary>
public enum PaoRule
{
    None,

    /// <summary>Only the yakuman they fed; others in the same hand are paid as usual.</summary>
    FedYakuman,

    /// <summary>The whole hand, with any other yakuman in it (Tenhou).</summary>
    WholeHand,
}

/// <summary>How many play riichi, and with three (sanma), what becomes of the share a North seat would pay on a tsumo.</summary>
public enum RiichiTable
{
    FourPlayers,

    /// <summary>Three players, with tsumo loss (tsumozon): nobody pays North's share, so a tsumo brings in less than a ron.</summary>
    ThreeTsumoLoss,

    /// <summary>Three players, without tsumo loss: the two who pay split North's share evenly.</summary>
    ThreeNorthSplit,
}

/// <summary>
/// Local yaku (古役, ローカル役): each is played only where the table agrees on it. What they are worth is in
/// <see cref="Scoring.RiichiYaku.Local"/>.
/// </summary>
[Flags]
public enum LocalYaku
{
    None = 0,
    TsubameGaeshi = 1 << 0,
    Kanburi = 1 << 1,
    ShiiaruRaotai = 1 << 2,
    Uumensai = 1 << 3,
    Sanrenkou = 1 << 4,
    IsshokuSanjun = 1 << 5,
    IipinMooyue = 1 << 6,
    ChuupinRaoyui = 1 << 7,
    Daisharin = 1 << 8,
    Daichikurin = 1 << 9,
    Daisuurin = 1 << 10,
    IshiNoUeNiMoSannen = 1 << 11,
    Daichisei = 1 << 12,
    Suurenkou = 1 << 13,
    IsshokuSuujun = 1 << 14,
    Hyakumangoku = 1 << 15,
    BeniKujaku = 1 << 16,

    /// <summary>The old yaku Mahjong Soul plays at its special tables (it also has <see cref="JapaneseSettings.Renhou"/>, as a yakuman).</summary>
    MahjongSoul = TsubameGaeshi | Kanburi | ShiiaruRaotai | Uumensai | Sanrenkou | IsshokuSanjun | IipinMooyue | ChuupinRaoyui
        | Daisharin | Daichikurin | Daisuurin | IshiNoUeNiMoSannen | Daichisei,

    All = MahjongSoul | Suurenkou | IsshokuSuujun | Hyakumangoku | BeniKujaku,

    /// <summary>Those that three players can't make: they need 2 to 8 Characters.</summary>
    FourPlayersOnly = Daisuurin | Hyakumangoku,
}

/// <summary>A named set of riichi rules to start from.</summary>
public enum RiichiPreset
{
    Tenhou,
    MahjongSoul,
    MLeague,
    Wrc,
    Ema,
}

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
    public const int DefaultHonbaRon = 300;
    public const int DefaultHonbaTsumo = 100;
    public const int DefaultNotenPayment = 3000;
    public const int MaxHonba = 3000;
    public const int MaxNotenPayment = 10_000;

    /// <summary>Rounds for an East-only game (tonpuusen) and an East–South game (hanchan).</summary>
    public const int EastOnly = 1;
    public const int EastSouth = 2;

    private readonly int returnScore = DefaultReturnScore;
    private readonly int umaSmall = 10;
    private readonly int umaLarge = 20;
    private readonly int redFives = 3;

    private readonly int honbaRon = DefaultHonbaRon;
    private readonly int honbaTsumo = DefaultHonbaTsumo;
    private readonly int notenPayment = DefaultNotenPayment;

    public override RulesetKind Kind => RulesetKind.Japanese;

    public RiichiTable Table { get; init; }

    public bool ThreePlayers => Table != RiichiTable.FourPlayers;

    public override int Players => ThreePlayers ? 3 : 4;

    /// <summary>What the discarder pays the winner for each honba.</summary>
    public int HonbaRon
    {
        get => honbaRon;
        init => honbaRon = Hundreds(value, MaxHonba);
    }

    /// <summary>What each player pays for each honba on a tsumo.</summary>
    public int HonbaTsumo
    {
        get => honbaTsumo;
        init => honbaTsumo = Hundreds(value, MaxHonba);
    }

    /// <summary>What the players not ready at an exhaustive draw pay in all; it divides evenly however many they are.</summary>
    public int NotenPayment
    {
        get => notenPayment;
        init
        {
            ArgumentOutOfRangeException.ThrowIfNotEqual(value % 200 == 0 || value % 300 == 0, true, nameof(value));
            notenPayment = Hundreds(value, MaxNotenPayment);
        }
    }

    private static int Hundreds(int value, int most)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(value);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(value, most);
        ArgumentOutOfRangeException.ThrowIfNotEqual(value % 100, 0, nameof(value));
        return value;
    }

    /// <summary>The score each player is measured against at the end (kaeshi). The difference from the starting
    /// score, from every player, is the oka that goes to first place.</summary>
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

    /// <summary>Uma for 2nd place over 3rd (in thousands): 3rd pays it to 2nd. Not used with three players.</summary>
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

    /// <summary>Uma for 1st place over last (in thousands): last pays it to 1st.</summary>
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

    /// <summary>Red fives in the set (0, 3 or 4; with three players 0, 2 or 4); each is a dora.</summary>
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

    /// <summary>The special waits count as double yakuman: 13-sided kokushi, suuankou tanki, junsei chuuren (and daisuushii).</summary>
    public bool DoubleYakuman { get; init; }

    /// <summary>Yakuman in one hand add up (daisangen and tsuuiisou pay double); otherwise one yakuman is the most.</summary>
    public bool StackYakuman { get; init; } = true;

    /// <summary>
    /// The score that ends the extra round (<see cref="PlayOnUntilReturnScore"/>) and that a dealer in first place
    /// needs for agari-yame then. Usually the same as the return score.
    /// </summary>
    public int TargetScore
    {
        get => targetScore ?? ReturnScore;
        init
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, MinStartingScore);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(value, MaxStartingScore);
            targetScore = value;
        }
    }

    private readonly int? targetScore;

    /// <summary>What happens when more than one player wins on the same discard.</summary>
    public MultipleRon MultipleRon { get; init; } = MultipleRon.AllWin;

    /// <summary>Renhou: a non-dealer's ron before their first draw, with no calls, scores a mangan (it doesn't add to other yaku).</summary>
    public bool Renhou { get; init; }

    /// <summary>The local yaku the table plays; none unless chosen.</summary>
    public LocalYaku LocalYaku { get; init; }

    /// <summary>The chips (shuugi) a win earns apart from its points; null when the table plays without.</summary>
    public ChipRules? Chips
    {
        get => chips;
        init => chips = value is null or { IsValid: true } ? value : throw new ArgumentOutOfRangeException(nameof(value));
    }

    private readonly ChipRules? chips;

    /// <summary>Players tied on points share the uma (and oka) of their places evenly (EMA, WRC, M-League); otherwise the seat that dealt first is ahead.</summary>
    public bool SplitTies { get; init; }

    /// <summary>
    /// Nagashi mangan: at an exhaustive draw, a player whose discards were all terminals and honours, none of them
    /// called, is paid a mangan as if by tsumo. The hand still counts as a draw for the deal and the riichi sticks.
    /// </summary>
    public bool NagashiMangan { get; init; } = true;

    /// <summary>
    /// Nagashi mangan counts as a mangan tsumo win (the honba and the riichi sticks go to the player, and the deal
    /// moves on as after a win), rather than as a draw paid a mangan (Tenhou).
    /// </summary>
    public bool NagashiAsWin { get; init; }

    /// <summary>Abortive draws (nine terminals, four winds, four riichi, four kans) are played.</summary>
    public bool AbortiveDraws { get; init; } = true;

    /// <summary>With <see cref="AbortiveDraws"/>: when three players win on one discard, nobody does and the hand is an abortive draw (Tenhou).</summary>
    public bool TripleRonDraw { get; init; }

    /// <summary>Three wins on one discard are an abortive draw under these rules, all taken together.</summary>
    public bool ThreeRonsAbort => !ThreePlayers && AbortiveDraws && TripleRonDraw && MultipleRon != MultipleRon.HeadBump;

    public PaoRule Pao { get; init; } = PaoRule.FedYakuman;

    /// <summary>Pao also covers suukantsu, for the fourth kan.</summary>
    public bool PaoFourKans { get; init; }

    /// <summary>The liable player pays all the honba; otherwise it is paid as for any win, with a share of 100 each on tsumo unless they pay the whole hand.</summary>
    public bool PaoPaysHonba { get; init; } = true;

    /// <summary>A pair of a wind that is both the seat and the round wind is worth 4 fu rather than 2.</summary>
    public bool DoubleWindPairFourFu { get; init; }

    /// <summary>At the last hand, a dealer who wins or is ready while in first place may end the game (agari-yame).</summary>
    public bool DealerMayEndInLead { get; init; } = true;

    /// <summary>
    /// When nobody has reached <see cref="ReturnScore"/> after the last round, play goes on into the next
    /// wind until someone does (at most one extra round). A dealer who keeps the deal there plays on all the same, unless
    /// they are in first place and <see cref="DealerMayEndInLead"/>.
    /// </summary>
    public bool PlayOnUntilReturnScore { get; init; }

    /// <summary>Riichi sticks still on the table when the game ends go to the player in first place
    /// (otherwise they are left out of the scores).</summary>
    public bool LeftoverSticksToFirst { get; init; } = true;

    public override bool TiesShared => SplitTies;

    /// <summary>On a discard win the discarder pays the whole hand.</summary>
    public override bool PaymentDependsOnDiscarder => true;

    /// <summary>Riichi payments depend on the dealer, the honba and the pot: use <see cref="Sessions.GameSession.RecordRiichiWin"/>.</summary>
    public override int[] Payout(int handValue, int winner, int? discarder) =>
        throw new NotSupportedException("Riichi payments depend on the han and fu.");

    /// <summary>Uma by final place, in thousands: +large, +small, −small, −large; with three players +large, 0, −large.</summary>
    public IReadOnlyList<int> Uma => ThreePlayers ? [UmaLarge, 0, -UmaLarge] : [UmaLarge, UmaSmall, -UmaSmall, -UmaLarge];

    /// <summary>The oka in points: what everyone put in above the starting score, paid to first place.</summary>
    public int Oka => (ReturnScore - StartingScore) * Players;

    /// <summary>A hanchan (East and South rounds), 25,000 start, 30,000 return, uma 10–20.</summary>
    public static JapaneseSettings Default { get; } = new()
    {
        Length = new RoundLimit(EastSouth),
        StartingScore = DefaultStartingScore,
        AllowNegativeScores = false,
    };

    /// <summary>
    /// What usually changes with three players: 35,000 start, 40,000 return, uma 20, a red 5 Dots and a red 5 Bamboo
    /// (there is no 5 Characters), and 2,000 in all from those not ready at a draw.
    /// </summary>
    public static JapaneseSettings DefaultFor(RiichiTable table) => table == RiichiTable.FourPlayers ? Default : ForThree(Default) with { Table = table };

    private static JapaneseSettings ForThree(JapaneseSettings four) => four with
    {
        Table = RiichiTable.ThreeTsumoLoss, StartingScore = 35_000, ReturnScore = 40_000, TargetScore = 40_000, UmaSmall = 0, UmaLarge = 20,
        RedFives = 2, NotenPayment = 2000, TripleRonDraw = false,
    };

    /// <summary>The rulesets with a three-player game of their own.</summary>
    public static IReadOnlyList<RiichiPreset> PresetsFor(RiichiTable table) =>
        table == RiichiTable.FourPlayers ? Enum.GetValues<RiichiPreset>() : [RiichiPreset.Tenhou, RiichiPreset.MahjongSoul];

    /// <summary>
    /// A ruleset's three-player game; both have tsumo loss. Tenhou: tenhou.net/man, and 200 a honba on a ron. Mahjong Soul:
    /// mahjong-portal.com's summary of its tables.
    /// </summary>
    public static JapaneseSettings ForThreePlayers(RiichiPreset preset) => preset switch
    {
        RiichiPreset.Tenhou => ForThree(For(preset)) with { HonbaRon = 200 },
        RiichiPreset.MahjongSoul => ForThree(For(preset)) with { ReturnScore = 35_000, UmaLarge = 15 },
        _ => throw new ArgumentOutOfRangeException(nameof(preset)),
    };

    /// <summary>
    /// The settings of a well-known ruleset, hanchan length. Sources: the EMA Riichi Rules 2025, the WRC Rules 2025, tenhou.net/man
    /// and m-league.jp/about; Mahjong Soul publishes no full rules, so the usual summaries.
    /// </summary>
    public static JapaneseSettings For(RiichiPreset preset) => preset switch
    {
        RiichiPreset.Tenhou => Default with
        {
            UmaSmall = 10, UmaLarge = 20, RedFives = 3, KiriageMangan = false, KazoeYakuman = true, DoubleYakuman = false, StackYakuman = true,
            DoubleWindPairFourFu = true, MultipleRon = MultipleRon.AllWin, AbortiveDraws = true, AllowNegativeScores = false,
            DealerMayEndInLead = true, PlayOnUntilReturnScore = true, LeftoverSticksToFirst = true, Renhou = false, SplitTies = false,
            NagashiMangan = true, TripleRonDraw = true, Pao = PaoRule.WholeHand, PaoFourKans = false, PaoPaysHonba = true,
        },
        RiichiPreset.MahjongSoul => Default with
        {
            ReturnScore = 25_000, TargetScore = 30_000, UmaSmall = 5, UmaLarge = 15, RedFives = 3, KiriageMangan = false, KazoeYakuman = true,
            DoubleYakuman = true, StackYakuman = true, DoubleWindPairFourFu = true, MultipleRon = MultipleRon.AllWin, AbortiveDraws = true,
            AllowNegativeScores = false, DealerMayEndInLead = true, PlayOnUntilReturnScore = true, LeftoverSticksToFirst = true,
            Renhou = false, SplitTies = false, NagashiMangan = true,
            TripleRonDraw = false, Pao = PaoRule.FedYakuman, PaoFourKans = false, PaoPaysHonba = true,
        },
        RiichiPreset.MLeague => Default with
        {
            UmaSmall = 10, UmaLarge = 30, RedFives = 3, KiriageMangan = true, KazoeYakuman = false, DoubleYakuman = false, StackYakuman = true,
            DoubleWindPairFourFu = false, MultipleRon = MultipleRon.HeadBump, AbortiveDraws = false, AllowNegativeScores = true,
            DealerMayEndInLead = false, PlayOnUntilReturnScore = false, LeftoverSticksToFirst = true, Renhou = false, SplitTies = true,
            NagashiMangan = false, Pao = PaoRule.FedYakuman, PaoFourKans = true, PaoPaysHonba = true,
        },
        RiichiPreset.Wrc => Default with
        {
            StartingScore = 30_000, ReturnScore = 30_000, UmaSmall = 5, UmaLarge = 15, RedFives = 0, KiriageMangan = true, KazoeYakuman = true,
            DoubleYakuman = false, StackYakuman = true, DoubleWindPairFourFu = false, MultipleRon = MultipleRon.HeadBump, AbortiveDraws = false,
            AllowNegativeScores = true, DealerMayEndInLead = false, PlayOnUntilReturnScore = false, LeftoverSticksToFirst = false,
            Renhou = true, SplitTies = true, NagashiMangan = false, Pao = PaoRule.FedYakuman, PaoFourKans = true, PaoPaysHonba = false,
        },
        RiichiPreset.Ema => Default with
        {
            StartingScore = 30_000, ReturnScore = 30_000, UmaSmall = 5, UmaLarge = 15, RedFives = 0, KiriageMangan = true, KazoeYakuman = false,
            DoubleYakuman = false, StackYakuman = false, DoubleWindPairFourFu = false, MultipleRon = MultipleRon.AllWinOwnSticksBack,
            AbortiveDraws = false, AllowNegativeScores = true, DealerMayEndInLead = false, PlayOnUntilReturnScore = false,
            LeftoverSticksToFirst = true, Renhou = true, SplitTies = true, NagashiMangan = false, Pao = PaoRule.FedYakuman, PaoFourKans = false, PaoPaysHonba = false,
        },
        _ => throw new ArgumentOutOfRangeException(nameof(preset)),
    };
}
