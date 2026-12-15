namespace MahjongSessionKeeper.App.Components;

/// <summary>The looks of the win screen on the display. Same content, different styling.</summary>
public enum WinLayout
{
    /// <summary>Gold call top left, winner beside it, hand, patterns, score bottom right.</summary>
    Classic,

    /// <summary>A slanted banner across the top, the hand on a felt strip, a scoreboard of patterns and the score in a burst.</summary>
    Banner,

    /// <summary>Fighting-game nameplates: winner on the left, the call as a badge in the middle, who dealt in on the right.</summary>
    Versus,

    /// <summary>Black with neon outlines, a high-score table of patterns and a glowing score.</summary>
    Neon,
}
