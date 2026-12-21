using MahjongSessionKeeper.Domain.Sessions;
using MahjongSessionKeeper.Domain.Tiles;

namespace MahjongSessionKeeper.App.Services;

/// <summary>
/// Hands out a recorded hand's red fives to its tiles as they are drawn: the first fives of each suit drawn (after
/// the winning tile, when that was red) are the red ones.
/// </summary>
public sealed class RedFivePool
{
    private readonly List<Tile> left;

    public RedFivePool(WinDetails details)
    {
        left = [.. details.RedFives];
        if (details.RedWinningTile) left.Remove(details.WinningTile);
    }

    /// <summary>True when this tile is drawn red; each red five is given out once.</summary>
    public bool Take(Tile? tile) => tile is { } t && left.Remove(t);
}
