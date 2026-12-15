namespace MahjongSessionKeeper.Domain.Rules;

/// <summary>Base type for the settings chosen when a session starts.</summary>
public abstract record RulesetSettings
{
    public abstract RulesetKind Kind { get; }

    /// <summary>When the session ends.</summary>
    public required SessionLength Length { get; init; }
}
