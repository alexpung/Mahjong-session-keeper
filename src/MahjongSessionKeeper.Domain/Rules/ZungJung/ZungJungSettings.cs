namespace MahjongSessionKeeper.Domain.Rules.ZungJung;

/// <summary>How the three losers pay when the winner takes a discard.</summary>
public enum DiscardPayout
{
    /// <summary>Each of the three other players pays the full hand value.</summary>
    EveryonePaysSame,

    /// <summary>
    /// Each player pays at most <see cref="ZungJungSettings.DiscardCap"/> points;
    /// the discarder also pays the part above the cap for the other two.
    /// </summary>
    DiscarderPaysExcess,
}

/// <summary>What a Chicken Hand (a winning hand with no scoring pattern) is worth.</summary>
public enum ChickenHandRule
{
    OnePoint,
    ZeroPoints,
    NotAllowed,
}

/// <summary>Session settings for Zung Jung.</summary>
public sealed record ZungJungSettings : RulesetSettings
{
    public const int DefaultDiscardCap = 25;
    public const int MinDiscardCap = 1;
    public const int MaxDiscardCap = 1000;

    private readonly int discardCap = DefaultDiscardCap;

    public override RulesetKind Kind => RulesetKind.ZungJung;

    public DiscardPayout DiscardPayout { get; init; } = DiscardPayout.DiscarderPaysExcess;

    /// <summary>Most a non-discarder pays on a discard win. Used only with <see cref="DiscardPayout.DiscarderPaysExcess"/>.</summary>
    public int DiscardCap
    {
        get => discardCap;
        init
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, MinDiscardCap);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(value, MaxDiscardCap);
            discardCap = value;
        }
    }

    public ChickenHandRule ChickenHand { get; init; } = ChickenHandRule.OnePoint;

    /// <summary>Points a Chicken Hand scores, or null when it may not be declared.</summary>
    public int? ChickenHandValue => ChickenHand switch
    {
        ChickenHandRule.OnePoint => 1,
        ChickenHandRule.ZeroPoints => 0,
        _ => null,
    };

    public const int DefaultStartingScore = 1000;

    /// <summary>Players with the same score share a place; otherwise the seat that dealt first is ahead.</summary>
    public bool SplitTies { get; init; } = true;

    public override bool TiesShared => SplitTies;

    public override bool PaymentDependsOnDiscarder => DiscardPayout == DiscardPayout.DiscarderPaysExcess;

    public override int[] Payout(int handValue, int winner, int? discarder) =>
        ZungJungPayout.Calculate(this, handValue, winner, discarder);

    /// <summary>
    /// The standard Zung Jung settings: cap of 25, Chicken Hand 1 point, 4 rounds,
    /// 1000 starting chips, play continues on negative scores.
    /// </summary>
    public static ZungJungSettings Default { get; } = new()
    {
        Length = new RoundLimit(RoundLimit.DefaultRounds),
        StartingScore = DefaultStartingScore,
    };
}
