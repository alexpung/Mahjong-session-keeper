namespace MahjongSessionKeeper.Domain.Rules;

/// <summary>Display information about a ruleset.</summary>
/// <param name="IsAvailable">False while the ruleset is not implemented yet.</param>
public sealed record RulesetInfo(RulesetKind Kind, string Name, bool IsAvailable);

/// <summary>Catalogue of rulesets, in the order the UI lists them.</summary>
public static class Rulesets
{
    public static IReadOnlyList<RulesetInfo> All { get; } =
    [
        new(RulesetKind.ZungJung, "Zung Jung", IsAvailable: true),
        new(RulesetKind.Japanese, "Japanese (Riichi)", IsAvailable: false),
    ];

    public static RulesetInfo Get(RulesetKind kind) => All.Single(r => r.Kind == kind);
}
