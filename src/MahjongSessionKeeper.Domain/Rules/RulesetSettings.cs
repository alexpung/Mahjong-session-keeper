namespace MahjongSessionKeeper.Domain.Rules;

/// <summary>Base type for the settings chosen when a session starts.</summary>
public abstract record RulesetSettings
{
    public const int MinStartingScore = 0;
    public const int MaxStartingScore = 1_000_000;

    private readonly int startingScore;

    public abstract RulesetKind Kind { get; }

    /// <summary>How many play at the table.</summary>
    public virtual int Players => 4;

    /// <summary>When the session ends.</summary>
    public required SessionLength Length { get; init; }

    /// <summary>Chips each player starts with.</summary>
    public required int StartingScore
    {
        get => startingScore;
        init
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, MinStartingScore);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(value, MaxStartingScore);
            startingScore = value;
        }
    }

    /// <summary>
    /// True: play continues when a player's score drops below zero.
    /// False: the session ends as soon as anyone goes below zero.
    /// </summary>
    public bool AllowNegativeScores { get; init; } = true;

    /// <summary>
    /// Point change for each seat when a hand is won; the changes add up to zero.
    /// </summary>
    /// <param name="discarder">Seat that dealt the winning tile, or null for a self-drawn win.</param>
    public abstract int[] Payout(int handValue, int winner, int? discarder);

    /// <summary>Players with the same score at the end share a place; otherwise the seat that dealt first is ahead.</summary>
    public abstract bool TiesShared { get; }

    /// <summary>True when who discarded the winning tile changes the payments, so it must be recorded.</summary>
    public abstract bool PaymentDependsOnDiscarder { get; }
}
