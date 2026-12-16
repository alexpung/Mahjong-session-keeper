namespace MahjongSessionKeeper.Domain.Rules;

/// <summary>How long a session lasts.</summary>
public abstract record SessionLength
{
    private protected SessionLength() { }
}

/// <summary>
/// The session ends after a number of rounds. In a round every player deals once,
/// so a round is <see cref="HandsPerRound"/> hands.
/// </summary>
public sealed record RoundLimit : SessionLength
{
    public const int MinRounds = 1;
    public const int MaxRounds = 16;
    public const int HandsPerRound = 4;

    /// <summary>The usual length: one round of each wind (East, South, West, North).</summary>
    public const int DefaultRounds = 4;

    /// <summary>
    /// The lengths offered when a session is set up: 1 to 4 rounds, or 8, 12 or 16 rounds for a long session.
    /// A running session can be changed to any number from 1 to <see cref="MaxRounds"/>.
    /// </summary>
    public static IReadOnlyList<int> SetupChoices { get; } = [1, 2, 3, 4, 8, 12, 16];

    public RoundLimit(int rounds)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(rounds, MinRounds);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(rounds, MaxRounds);
        Rounds = rounds;
    }

    public int Rounds { get; }

    public int TotalHands => Rounds * HandsPerRound;

    /// <summary>Human-readable name, e.g. "2 rounds (8 hands)".</summary>
    public static string Describe(int rounds)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(rounds, MinRounds);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(rounds, MaxRounds);
        return $"{rounds} round{(rounds == 1 ? "" : "s")} ({rounds * HandsPerRound} hands)";
    }

    public override string ToString() => Describe(Rounds);
}

/// <summary>The session ends once a time limit has passed.</summary>
public sealed record TimeLimit : SessionLength
{
    public const int MinMinutes = 10;
    public const int MaxMinutes = 600;

    public TimeLimit(int minutes)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(minutes, MinMinutes);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(minutes, MaxMinutes);
        Minutes = minutes;
    }

    public int Minutes { get; }

    public TimeSpan Duration => TimeSpan.FromMinutes(Minutes);

    public override string ToString() => Minutes % 60 == 0
        ? $"{Minutes / 60} hour{(Minutes == 60 ? "" : "s")}"
        : $"{Minutes} minutes";
}
