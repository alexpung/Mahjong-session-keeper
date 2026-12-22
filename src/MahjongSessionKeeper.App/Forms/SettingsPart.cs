namespace MahjongSessionKeeper.App.Forms;

/// <summary>Which of a ruleset's settings an editor shows, for forms that spread them over pages.</summary>
[Flags]
public enum SettingsPart
{
    /// <summary>The preset, if the ruleset has any, and how long a game lasts.</summary>
    Game = 1,
    Points = 2,
    Scoring = 4,
    All = Game | Points | Scoring,
}
