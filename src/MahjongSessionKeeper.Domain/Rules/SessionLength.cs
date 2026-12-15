namespace MahjongSessionKeeper.Domain.Rules;

/// <summary>How long a session lasts.</summary>
public abstract record SessionLength
{
    private protected SessionLength() { }
}

/// <summary>The session ends after a number of prevailing-wind rounds (East, South, West, North).</summary>
public sealed record RoundLimit : SessionLength
{
    public const int MinRounds = 1;
    public const int MaxRounds = 4;

    public RoundLimit(int windRounds)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(windRounds, MinRounds);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(windRounds, MaxRounds);
        WindRounds = windRounds;
    }

    public int WindRounds { get; }

    /// <summary>Human-readable name, e.g. "East and South rounds".</summary>
    public static string Describe(int windRounds) => windRounds switch
    {
        1 => "East round only",
        2 => "East and South rounds",
        3 => "East, South and West rounds",
        4 => "Full game (all four winds)",
        _ => throw new ArgumentOutOfRangeException(nameof(windRounds)),
    };

    public override string ToString() => Describe(WindRounds);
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
