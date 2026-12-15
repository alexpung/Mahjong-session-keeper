using MahjongSessionKeeper.Domain.Recognition;
using MahjongSessionKeeper.Domain.Rules.ZungJung;
using MahjongSessionKeeper.Domain.Rules.ZungJung.Scoring;
using MahjongSessionKeeper.Domain.Sessions;
using MahjongSessionKeeper.Domain.Tiles;

namespace MahjongSessionKeeper.Domain.Tests;

/// <summary>
/// The model's boxes for real photos of winning hands (1600×1200), each with a heap of other tiles on the
/// table: the hand must come out whole, with its exposed melds, and nothing from the heap.
/// </summary>
public class RealPhotoTests
{
    private static (IReadOnlyList<DetectedTile> Tiles, IReadOnlyList<int> Strays, IReadOnlyList<MeldGroup> Melds) Read(Detection[] photo)
    {
        var tiles = HandAssembler.Arrange(photo, out var strays);
        return (tiles, strays, HandAssembler.FindMelds(photo, tiles));
    }

    private static List<Tile> Concealed(IReadOnlyList<DetectedTile> tiles, IReadOnlyList<MeldGroup> melds)
    {
        var inMelds = melds.SelectMany(m => m.Tiles).ToHashSet();
        return tiles.Where((_, i) => !inMelds.Contains(i)).Select(t => t.Tile!.Value).Order().ToList();
    }

    [Fact]
    public void Hand_with_a_red_dragon_pung_turned_and_a_heap_behind()
    {
        // 888p 23334s 67m, winning on 8m, with an exposed Red Dragon pung (its first tile sideways).
        // The model misses the 7m in this photo; the rest must be there.
        var (tiles, strays, melds) = Read(Sample1);

        Assert.Equal(Meld.Pung(Tile.Parse("7z")), Assert.Single(melds).Meld);
        Assert.Equal(Tile.ParseMany("888p23334s68m").Order(), Concealed(tiles, melds));
        Assert.Equal(24, strays.Count);
    }

    [Fact]
    public void Hand_with_two_pungs_stacked_beside_it()
    {
        // 23334s 67m, winning on 8m, with exposed pungs of 8p and 7p laid one above the other at the side.
        var (tiles, strays, melds) = Read(Sample2);

        Assert.Equal([Meld.Pung(Tile.Parse("8p")), Meld.Pung(Tile.Parse("7p"))], melds.Select(m => m.Meld).OrderByDescending(m => m.First));
        Assert.Equal(Tile.ParseMany("23334s678m").Order(), Concealed(tiles, melds));
        Assert.DoesNotContain(tiles, t => t.Tile == Tile.Parse("7z")); // the Red Dragons in the heap
        Assert.Equal(16, strays.Count);

        var hand = new WinningHand(Concealed(tiles, melds), melds.Select(m => m.Meld).ToList(), Tile.Parse("8m"), SelfDrawn: false, Wind.East);
        Assert.NotNull(ZungJungScorer.Score(hand, ZungJungSettings.Default).Value);
    }

    [Fact]
    public void Hand_with_a_kong_laid_with_face_down_ends_and_a_pung_of_two_turned_tiles()
    {
        // 23334s 12p, winning on 3p, with a concealed East kong (face down, East, East, face down)
        // and an exposed South pung with two of its tiles sideways.
        var (tiles, _, melds) = Read(Sample3);

        Assert.Contains(melds, m => m.Meld == Meld.Pung(Tile.Parse("2z")));
        Assert.Contains(melds, m => m.Meld == Meld.Kong(Tile.Parse("1z")) with { Concealed = true });
        Assert.Equal(Tile.ParseMany("23334s123p").Order(), Concealed(tiles, melds));

        var hand = new WinningHand(Concealed(tiles, melds), melds.Select(m => m.Meld).ToList(), Tile.Parse("3p"), SelfDrawn: false, Wind.East);
        Assert.NotNull(ZungJungScorer.Score(hand, ZungJungSettings.Default).Value);
    }

    [Fact]
    public void Shot_in_portrait_the_same_hand_still_has_its_pungs()
    {
        // Sample 2 again, shrunk into a portrait frame as a phone held upright sees it: tiles about half the size.
        var (_, _, melds) = Read(Sample2Portrait);

        Assert.Equal(2, melds.Count);
        Assert.All(melds, m => Assert.Equal(MeldKind.Pung, m.Meld.Kind));
    }

    private static readonly Detection[] Sample1 =
    [
        new("6m", 0.886, 895.6, 627.3, 91.1, 94.6),
        new("4s", 0.882, 721.2, 640.0, 92.2, 98.0),
        new("7z", 0.877, 1277.2, 621.2, 95.2, 90.8),
        new("8m", 0.871, 1018.8, 623.7, 96.5, 93.2),
        new("8p", 0.871, 167.8, 671.7, 102.4, 101.7),
        new("8p", 0.869, 263.9, 663.2, 98.1, 103.3),
        new("7z", 0.863, 1363.0, 629.2, 99.0, 92.0),
        new("3s", 0.859, 449.0, 655.8, 98.4, 104.0),
        new("7z", 0.858, 1162.5, 637.6, 123.2, 70.9),
        new("3s", 0.852, 543.2, 660.3, 93.1, 102.1),
        new("3s", 0.85, 629.9, 647.2, 96.5, 100.1),
        new("8p", 0.842, 71.8, 668.7, 107.3, 103.4),
        new("2s", 0.84, 361.0, 664.4, 92.1, 100.6),
        new("4z", 0.777, 1246.0, 131.2, 68.5, 54.7),
        new("2s", 0.769, 298.8, 105.4, 93.0, 51.5),
        new("1m", 0.749, 1252.8, 178.6, 100.3, 74.3),
        new("1p", 0.688, 1460.2, 37.7, 75.6, 51.4),
        new("1z", 0.676, 1124.3, 208.5, 95.8, 48.1),
        new("3p", 0.647, 333.2, 224.7, 110.3, 56.1),
        new("3z", 0.644, 315.1, 165.5, 76.8, 60.2),
        new("8m", 0.643, 908.1, 149.7, 78.8, 50.6),
        new("3z", 0.626, 673.8, 129.1, 86.8, 67.5),
        new("9m", 0.618, 914.9, 184.1, 93.9, 52.8),
        new("1p", 0.56, 790.2, 64.5, 79.1, 57.6),
        new("1z", 0.528, 1396.2, 59.2, 90.5, 56.1),
        new("4s", 0.522, 749.8, 102.1, 83.2, 57.9),
        new("2s", 0.505, 1132.1, 81.7, 81.1, 43.8),
        new("8p", 0.465, 1218.9, 91.5, 80.6, 46.7),
        new("9s", 0.405, 210.3, 89.6, 90.3, 54.7),
        new("1z", 0.401, 666.5, 74.2, 79.8, 58.4),
        new("3p", 0.387, 441.5, 154.2, 96.0, 83.0),
        new("9s", 0.375, 1012.3, 39.9, 90.7, 53.7),
        new("6p", 0.359, 1142.3, 117.3, 87.1, 46.2),
        new("8m", 0.339, 990.3, 153.0, 76.1, 62.0),
        new("7s", 0.329, 901.2, 104.5, 69.0, 56.6),
        new("4s", 0.307, 1069.3, 165.4, 83.1, 49.9),
        new("2z", 0.3, 384.7, 139.1, 81.3, 63.3),
        new("9s", 0.284, 627.3, 105.3, 80.0, 66.4),
        new("3s", 0.28, 830.8, 107.2, 74.8, 57.5),
        new("4z", 0.256, 686.7, 22.2, 64.5, 49.8),
        new("8m", 0.228, 1153.9, 156.3, 77.2, 56.8),
        new("1s", 0.215, 514.5, 0.0, 78.2, 51.9),
        new("9s", 0.214, 1538.9, 49.9, 61.3, 44.4),
        new("4s", 0.207, 608.4, 48.2, 76.6, 50.6),
        new("7z", 0.206, 1481.2, 109.2, 103.4, 59.1),
        new("2z", 0.178, 1428.8, 4.1, 69.6, 45.8),
        new("3p", 0.162, 391.4, 77.1, 89.7, 59.6),
    ];

    private static readonly Detection[] Sample2 =
    [
        new("4s", 0.896, 522.3, 596.6, 101.3, 110.2),
        new("8p", 0.859, 1296.0, 442.1, 100.6, 102.2),
        new("8m", 0.859, 876.9, 581.5, 101.2, 106.2),
        new("3s", 0.847, 221.0, 608.7, 109.8, 114.8),
        new("7p", 0.843, 1102.3, 622.7, 114.7, 113.9),
        new("8p", 0.841, 1182.4, 473.0, 126.0, 75.7),
        new("8p", 0.841, 1088.3, 458.9, 99.1, 101.4),
        new("2s", 0.834, 124.3, 609.9, 106.7, 113.2),
        new("3s", 0.833, 420.3, 600.1, 105.4, 113.9),
        new("6m", 0.829, 712.7, 589.3, 98.2, 108.3),
        new("3s", 0.814, 318.8, 601.0, 109.7, 115.9),
        new("3z", 0.8, 275.1, 44.0, 82.4, 59.4),
        new("7p", 0.784, 1318.0, 594.4, 116.0, 115.5),
        new("7p", 0.782, 1197.6, 622.1, 139.4, 86.3),
        new("4z", 0.776, 1323.4, 18.1, 78.2, 65.9),
        new("1z", 0.695, 1176.0, 103.1, 102.2, 53.8),
        new("6p", 0.65, 1203.7, 0.0, 98.6, 45.0),
        new("1m", 0.636, 1325.2, 78.6, 107.6, 83.7),
        new("8m", 0.6, 1215.5, 43.3, 82.6, 63.0),
        new("3z", 0.576, 696.2, 0.0, 88.9, 50.4),
        new("9m", 0.573, 962.7, 73.5, 104.8, 68.4),
        new("8m", 0.564, 940.9, 30.2, 97.4, 59.0),
        new("2m", 0.536, 1051.3, 34.9, 74.4, 61.5),
        new("7z", 0.529, 663.2, 83.8, 78.7, 69.1),
        new("3p", 0.524, 288.8, 104.7, 122.8, 65.2),
        new("4s", 0.521, 1127.6, 54.9, 92.0, 52.1),
        new("3p", 0.455, 415.5, 36.2, 99.0, 79.9),
        new("6z", 0.393, 1120.9, 5.7, 85.7, 49.1),
        new("2m", 0.366, 206.6, 93.6, 86.4, 69.8),
        new("7m", 0.317, 620.6, 593.2, 94.7, 106.9),
        new("5p", 0.259, 464.7, 0.5, 90.3, 43.9),
        new("7z", 0.239, 554.9, 98.0, 101.9, 52.6),
        new("4p", 0.233, 787.8, 0.0, 72.1, 33.7),
        new("7s", 0.23, 936.5, 0.0, 67.7, 34.4),
        new("3z", 0.224, 354.4, 13.5, 79.3, 63.6),
        new("7z", 0.219, 745.3, 83.1, 76.9, 68.3),
        new("2p", 0.203, 1007.1, 0.0, 65.6, 32.3),
        new("9p", 0.182, 635.7, 0.0, 71.1, 44.5),
    ];

    private static readonly Detection[] Sample3 =
    [
        new("4s", 0.865, 410.5, 530.3, 78.1, 79.3),
        new("1p", 0.86, 519.5, 522.9, 75.9, 76.1),
        new("3s", 0.857, 169.8, 539.7, 88.8, 84.5),
        new("3s", 0.856, 248.4, 536.5, 84.0, 82.5),
        new("1z", 0.843, 950.9, 516.9, 75.2, 75.5),
        new("2p", 0.835, 596.1, 515.0, 70.9, 78.4),
        new("1z", 0.831, 1024.3, 515.7, 74.8, 74.1),
        new("2s", 0.83, 91.6, 541.8, 85.0, 84.5),
        new("2z", 0.798, 1458.9, 505.3, 84.3, 75.0),
        new("3s", 0.796, 327.8, 533.8, 83.2, 80.4),
        new("2z", 0.796, 1366.0, 519.4, 103.7, 61.0),
        new("4s", 0.775, 198.2, 51.3, 80.8, 47.4),
        new("3p", 0.766, 705.8, 505.4, 107.5, 88.7),
        new("8p", 0.765, 866.1, 177.5, 78.3, 61.7),
        new("8p", 0.743, 968.3, 204.1, 88.5, 48.5),
        new("9s", 0.743, 121.4, 41.7, 78.5, 46.0),
        new("8p", 0.716, 1065.8, 172.8, 79.6, 70.9),
        new("4z", 0.704, 1079.4, 87.8, 66.4, 49.3),
        new("8m", 0.682, 809.6, 120.1, 82.7, 64.2),
        new("8m", 0.677, 769.3, 96.1, 79.4, 57.5),
        new("1z", 0.674, 1000.8, 147.1, 74.8, 54.1),
        new("3s", 0.637, 705.7, 68.0, 64.5, 56.0),
        new("2z", 0.589, 1267.0, 518.3, 102.7, 59.3),
        new("7z", 0.504, 526.7, 134.4, 62.7, 55.4),
        new("4s", 0.461, 948.7, 117.6, 82.3, 52.2),
        new("7z", 0.446, 445.6, 171.5, 81.5, 41.4),
        new("2s", 0.414, 967.0, 2.7, 70.2, 36.3),
        new("7p", 0.398, 1019.9, 243.6, 86.2, 50.9),
        new("5m", 0.394, 668.7, 170.5, 70.1, 59.0),
        new("1p", 0.365, 693.6, 29.6, 65.8, 47.7),
        new("8p", 0.363, 1555.3, 340.5, 44.4, 48.8),
        new("6z", 0.344, 488.4, 0.0, 53.2, 39.2),
        new("2m", 0.339, 737.4, 176.1, 65.5, 55.8),
        new("6p", 0.329, 972.5, 32.3, 75.8, 39.7),
        new("3z", 0.323, 227.2, 124.3, 77.7, 69.4),
        new("1m", 0.299, 911.6, 27.8, 60.7, 43.0),
        new("1s", 0.255, 1053.9, 49.7, 77.2, 45.9),
        new("6m", 0.242, 600.4, 168.6, 64.3, 57.6),
        new("1m", 0.21, 1082.7, 133.6, 83.5, 60.1),
        new("4s", 0.201, 642.6, 52.9, 66.6, 63.0),
        new("2m", 0.184, 149.1, 148.1, 84.6, 63.4),
        new("1p", 0.172, 143.2, 0.0, 56.1, 32.5),
        new("9s", 0.161, 878.1, 0.0, 62.5, 31.0),
    ];

    private static readonly Detection[] Sample2Portrait =
    [
        new("8p", 0.896, 611.4, 718.6, 55.2, 58.1),
        new("7p", 0.866, 743.4, 799.0, 60.9, 62.3),
        new("4s", 0.866, 294.5, 797.8, 56.1, 62.9),
        new("8p", 0.858, 664.3, 726.9, 71.0, 44.4),
        new("6m", 0.857, 401.7, 794.4, 52.9, 61.1),
        new("2s", 0.853, 69.8, 804.7, 58.6, 64.5),
        new("8m", 0.848, 493.0, 789.4, 57.1, 61.9),
        new("7p", 0.84, 619.2, 813.2, 63.8, 63.0),
        new("3s", 0.838, 241.1, 799.7, 55.4, 63.0),
        new("3s", 0.835, 184.6, 801.6, 60.9, 64.2),
        new("8p", 0.834, 728.0, 710.5, 56.9, 56.6),
        new("7p", 0.82, 675.4, 811.5, 73.9, 49.8),
        new("3s", 0.747, 126.3, 803.4, 61.2, 65.6),
        new("3p", 0.596, 164.7, 524.7, 63.5, 31.9),
        new("1p", 0.576, 309.0, 461.1, 49.5, 32.4),
        new("7z", 0.553, 370.5, 511.7, 44.7, 33.0),
        new("3p", 0.422, 240.7, 475.9, 46.9, 44.4),
        new("7z", 0.407, 419.2, 510.1, 40.6, 37.1),
        new("1z", 0.391, 663.0, 519.0, 54.8, 31.4),
        new("1p", 0.39, 678.7, 459.4, 58.6, 26.5),
        new("2z", 0.354, 393.5, 458.6, 50.6, 31.9),
        new("4z", 0.339, 745.7, 469.7, 43.1, 36.1),
        new("2m", 0.308, 113.2, 513.3, 49.8, 39.2),
        new("7m", 0.27, 350.1, 796.4, 53.3, 58.7),
        new("7z", 0.261, 750.4, 507.8, 52.4, 39.5),
        new("1m", 0.213, 315.4, 517.0, 53.2, 28.9),
        new("7s", 0.182, 528.5, 459.0, 41.4, 23.6),
        new("2s", 0.173, 488.6, 460.6, 41.9, 21.5),
    ];

    [Fact]
    public void Hand_with_two_exposed_kongs_shot_sideways()
    {
        // 223344s 66p with exposed kongs of 9p and 2p. The photo was taken with the row running down a
        // portrait picture; these are the boxes after the detector turned it the right way up.
        var (tiles, strays, melds) = Read(Sample4);

        Assert.Equal([Meld.Kong(Tile.Parse("9p")), Meld.Kong(Tile.Parse("2p"))], melds.Select(m => m.Meld).OrderByDescending(m => m.First));
        Assert.Equal(Tile.ParseMany("223344s66p").Order(), Concealed(tiles, melds));
        Assert.Equal(20, strays.Count);
    }

    private static readonly Detection[] Sample4 =
    [
        new("4s", 0.892, 437.0, 531.5, 79.1, 81.2),
        new("6p", 0.861, 588.6, 533.8, 80.3, 82.1),
        new("3s", 0.857, 359.9, 531.6, 80.4, 82.1),
        new("9p", 0.856, 1046.1, 496.0, 79.6, 76.1),
        new("4s", 0.852, 511.8, 531.4, 80.6, 79.8),
        new("2s", 0.85, 202.5, 526.0, 85.1, 84.0),
        new("3s", 0.85, 279.7, 528.9, 82.0, 84.3),
        new("9p", 0.849, 972.7, 497.7, 78.8, 75.0),
        new("6p", 0.84, 664.7, 532.8, 77.9, 82.4),
        new("9p", 0.833, 799.1, 504.6, 78.4, 80.1),
        new("2s", 0.808, 118.9, 528.5, 92.3, 84.1),
        new("4z", 0.808, 893.8, 83.2, 62.4, 49.8),
        new("9p", 0.799, 879.9, 518.2, 96.1, 61.4),
        new("2p", 0.793, 1252.3, 481.2, 86.9, 83.9),
        new("2p", 0.788, 1183.2, 491.5, 86.1, 77.6),
        new("3s", 0.755, 520.1, 183.6, 94.0, 64.3),
        new("4z", 0.741, 1112.4, 24.7, 58.4, 49.5),
        new("1p", 0.694, 631.5, 63.3, 62.6, 54.6),
        new("1p", 0.689, 148.1, 11.8, 80.2, 53.6),
        new("2p", 0.669, 1314.6, 460.0, 96.9, 54.5),
        new("1z", 0.636, 613.8, 154.7, 88.5, 46.0),
        new("1m", 0.595, 1105.5, 73.6, 85.8, 57.3),
        new("4p", 0.588, 1081.4, 100.1, 84.2, 53.4),
        new("8p", 0.564, 836.5, 38.7, 73.8, 40.3),
        new("1z", 0.545, 581.6, 14.0, 60.2, 51.9),
        new("7z", 0.525, 41.7, 226.4, 99.7, 53.3),
        new("7z", 0.525, 643.6, 13.8, 59.3, 51.4),
        new("7z", 0.508, 530.3, 129.2, 69.4, 59.9),
        new("2p", 0.478, 1328.6, 514.5, 111.8, 60.5),
        new("2z", 0.448, 595.2, 114.5, 80.6, 50.4),
        new("9m", 0.443, 452.8, 0.2, 72.6, 48.6),
        new("7s", 0.435, 909.3, 38.7, 58.0, 48.5),
        new("1z", 0.414, 330.9, 4.7, 77.6, 55.4),
        new("3p", 0.392, 498.9, 77.8, 85.1, 57.1),
        new("8m", 0.31, 702.6, 16.9, 70.3, 36.5),
        new("4p", 0.302, 65.2, 34.8, 88.0, 57.9),
        new("3s", 0.297, 414.8, 144.7, 80.4, 50.8),
        new("8m", 0.254, 706.5, 35.9, 74.0, 47.5),
        new("8p", 0.215, 1561.8, 279.0, 37.6, 42.6),
        new("8s", 0.209, 14.0, 131.2, 95.1, 59.0),
        new("7p", 0.199, 576.3, 72.6, 62.6, 52.5),
        new("8p", 0.183, 843.0, 4.6, 71.7, 37.0),
        new("4p", 0.178, 1319.2, 467.3, 116.8, 107.0),
        new("2z", 0.177, 684.2, 108.4, 75.9, 41.8),
        new("3z", 0.173, 425.7, 67.7, 71.9, 53.6),
        new("1z", 0.168, 30.4, 183.3, 100.7, 60.3),
        new("7s", 0.16, 835.2, 130.1, 87.5, 60.9),
        new("2z", 0.151, 771.1, 114.6, 79.2, 54.9),
    ];
}
