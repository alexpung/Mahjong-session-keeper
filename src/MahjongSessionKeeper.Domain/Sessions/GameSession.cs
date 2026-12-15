using MahjongSessionKeeper.Domain.Rules;

namespace MahjongSessionKeeper.Domain.Sessions;

/// <summary>A session in progress: the ruleset and settings chosen at the start.</summary>
public sealed record GameSession(Guid Id, RulesetSettings Settings, DateTimeOffset StartedAt)
{
    public RulesetKind Ruleset => Settings.Kind;

    public static GameSession Start(RulesetSettings settings, DateTimeOffset now) =>
        new(Guid.NewGuid(), settings ?? throw new ArgumentNullException(nameof(settings)), now);
}
