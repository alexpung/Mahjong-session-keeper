using MahjongSessionKeeper.Domain.Tiles;

namespace MahjongSessionKeeper.Domain.Rules.ZungJung.Scoring;

/// <summary>
/// The concealed tiles of a winning hand, grouped the way the scorer read them: each set of three
/// in order, then the pair (or, for Seven Pairs, the seven pairs). Declared melds are not included.
/// </summary>
/// <param name="Groups">The groups, each with its tiles in order.</param>
/// <param name="WinningGroup">Index of the group the winning tile completed.</param>
public sealed record HandReading(IReadOnlyList<IReadOnlyList<Tile>> Groups, int WinningGroup);
