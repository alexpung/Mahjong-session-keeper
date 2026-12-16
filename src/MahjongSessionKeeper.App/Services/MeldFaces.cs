using MahjongSessionKeeper.Domain.Rules.ZungJung.Scoring;
using MahjongSessionKeeper.Domain.Tiles;

namespace MahjongSessionKeeper.App.Services;

/// <summary>How a declared meld is drawn: as it lies on the table.</summary>
public static class MeldFaces
{
    /// <summary>
    /// The meld's tiles in order, with the ones lying face down marked: a concealed kong shows its two
    /// end tiles face down, so only the middle two are seen.
    /// </summary>
    public static IReadOnlyList<(Tile Tile, bool FaceDown)> Of(Meld meld)
    {
        var tiles = meld.Tiles.ToList();
        return [.. tiles.Select((t, i) => (t, meld.Concealed && (i == 0 || i == tiles.Count - 1)))];
    }
}
