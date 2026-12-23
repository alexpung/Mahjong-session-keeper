namespace MahjongSessionKeeper.Domain.Rules.Custom;

/// <summary>
/// Rules the app doesn't score, such as American Mahjong, in the organizer's own words. No hand is recorded under them:
/// the table keeps score its own way, and only the final scores are entered.
/// </summary>
public sealed record CustomSettings : RulesetSettings
{
    public const int MaxNameLength = 60;
    public const int MaxDescriptionLength = 4000;

    public override RulesetKind Kind => RulesetKind.Custom;

    public string Name { get; init; } = "";

    /// <summary>The rules for the players to read, one a line; empty when they are given some other way.</summary>
    public string Description { get; init; } = "";

    public override bool PaymentDependsOnDiscarder => false;

    public override int[] Payout(int handValue, int winner, int? discarder) => throw new NotSupportedException();
}
