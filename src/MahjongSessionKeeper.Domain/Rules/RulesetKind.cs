namespace MahjongSessionKeeper.Domain.Rules;

/// <summary>The rule families a session can be played under.</summary>
public enum RulesetKind
{
    ZungJung,
    Japanese,
    /// <summary>Rules the app doesn't score, described by a tournament's organizer.</summary>
    Custom,
}
