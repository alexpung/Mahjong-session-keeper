using System.Collections.Immutable;

namespace MahjongSessionKeeper.Domain.Sessions;

/// <summary>The outcome of one hand.</summary>
public abstract record HandRecord
{
    private protected HandRecord(DateTimeOffset finishedAt) => FinishedAt = finishedAt;

    public DateTimeOffset FinishedAt { get; }

    /// <summary>Point change for each seat.</summary>
    public abstract ImmutableArray<int> Deltas { get; }
}

/// <summary>A hand somebody won.</summary>
/// <param name="Discarder">Seat that dealt the winning tile, or null when self-drawn or not recorded.</param>
/// <param name="SelfDrawn">True when the winner drew the winning tile.</param>
/// <param name="Patterns">Scoring patterns, for display (may be empty when the value was entered by hand).</param>
public sealed record WinRecord(
    int Winner,
    bool SelfDrawn,
    int? Discarder,
    int HandValue,
    ImmutableArray<int> PaymentDeltas,
    ImmutableArray<string> Patterns,
    DateTimeOffset At) : HandRecord(At)
{
    public override ImmutableArray<int> Deltas => PaymentDeltas;
}

/// <summary>A hand nobody won (wall exhausted).</summary>
public sealed record DrawRecord(DateTimeOffset At) : HandRecord(At)
{
    public override ImmutableArray<int> Deltas { get; } = [0, 0, 0, 0];
}
