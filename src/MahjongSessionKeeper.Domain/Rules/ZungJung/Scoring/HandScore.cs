namespace MahjongSessionKeeper.Domain.Rules.ZungJung.Scoring;

/// <summary>A pattern the hand scored, e.g. "3.1 Value Honor ×2" for 20 points.</summary>
/// <param name="Number">Section number in the Zung Jung rules, e.g. "3.1".</param>
public sealed record ScoredPattern(string Number, string Name, int Value, int Count = 1)
{
    public override string ToString() =>
        $"{Name}{(Count > 1 ? $" ×{Count}" : "")}: {Value}";
}

/// <summary>The value of a winning hand and how it was reached.</summary>
/// <param name="Value">Points the hand is worth; null when it is a Chicken Hand that the settings don't allow.</param>
/// <param name="Patterns">The patterns counted (after the limit rule).</param>
/// <param name="Note">Explains a limit or Chicken Hand, if one applied.</param>
public sealed record HandScore(int? Value, IReadOnlyList<ScoredPattern> Patterns, string? Note)
{
    public bool IsAllowed => Value is not null;
}

/// <summary>A winning hand together with its score.</summary>
public sealed record ScoredHand(WinningHand Hand, HandScore Score);
