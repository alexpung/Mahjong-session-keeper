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
        new(RulesetKind.Japanese, "Japanese (Riichi)", IsAvailable: true),
    ];

    /// <summary>Only for tournaments, where a judge enters the scores.</summary>
    public static RulesetInfo Custom { get; } = new(RulesetKind.Custom, "Other rules", IsAvailable: true);

    public static RulesetInfo Get(RulesetKind kind) => kind == RulesetKind.Custom ? Custom : All.Single(r => r.Kind == kind);
}
