using MahjongSessionKeeper.Domain.Recognition;
using MahjongSessionKeeper.Domain.Rules.ZungJung.Scoring;
using MahjongSessionKeeper.Domain.Tiles;

namespace MahjongSessionKeeper.Domain.Tests;

/// <summary>A photo of the winning hand often shows other tiles on the table too: only the hand counts.</summary>
public class StrayTileTests
{
    private const double W = 40, H = 55, Gap = 30;

    /// <summary>A row of tiles as in <see cref="MeldDetectionTests"/>: * is sideways, | a gap between groups.</summary>
    private static List<Detection> Row(string layout, double y = 400, double x = 0, double scale = 1)
    {
        var detections = new List<Detection>();
        foreach (var token in layout.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (token == "|") { x += Gap * scale; continue; }
            var sideways = token.EndsWith('*');
            foreach (var tile in Tile.ParseMany(token.TrimEnd('*')))
            {
                var (w, h) = sideways ? (H * scale, W * scale) : (W * scale, H * scale);
                detections.Add(new Detection(tile.ToString(), 0.9, x, y + (H * scale - h), w, h));
                x += w + 1;
            }
        }
        return detections;
    }

    private const string Hand = "1m 2m 3m 4p 5p 6p 7s 8s 9s 2z 2z 2z 5m 5m";

    /// <summary>Discards in the middle of the table: further away (smaller), scattered, some turned.</summary>
    private static readonly Detection[] Discards =
    [
        new("3s", 0.8, 120, 90, 28, 38),
        new("9m", 0.7, 180, 60, 38, 28),
        new("1z", 0.8, 260, 140, 28, 38),
        new("6p", 0.6, 330, 70, 28, 38),
        new("6p", 0.9, 420, 120, 38, 28),
    ];

    private static (IReadOnlyList<DetectedTile> Tiles, IReadOnlyList<int> Strays) Arrange(List<Detection> detections)
    {
        var tiles = HandAssembler.Arrange(detections, out var strays);
        return (tiles, strays);
    }

    [Fact]
    public void Scattered_discards_are_left_out()
    {
        var detections = Row(Hand);
        var first = detections.Count;
        detections.AddRange(Discards);

        var (tiles, strays) = Arrange(detections);

        Assert.Equal(Tile.ParseMany("123m456p789s222z55m"), tiles.Select(t => t.Tile!.Value));
        Assert.Equal(Enumerable.Range(first, Discards.Length), strays);
        Assert.All(tiles, t => Assert.Equal(0, t.Row));
    }

    [Fact]
    public void A_row_of_discards_across_the_table_is_left_out()
    {
        // Six discards laid in a neat row, the same size as the hand, two tiles' height above it.
        var discards = Row("1p 9p 3z 4z 7m 7m", y: 400 - 3 * H, x: 60);
        var detections = Row(Hand);
        var first = detections.Count;
        detections.AddRange(discards);

        var (tiles, strays) = Arrange(detections);

        Assert.Equal(14, tiles.Count);
        Assert.Equal(Enumerable.Range(first, 6), strays);
    }

    [Fact]
    public void A_stray_tile_in_line_with_the_hand_but_well_away_is_left_out()
    {
        var detections = Row(Hand);
        var right = detections[^1];
        detections.Add(new Detection("8p", 0.9, right.X + right.Width + 5 * W, right.Y, W, H));

        var (tiles, strays) = Arrange(detections);

        Assert.Equal(14, tiles.Count);
        Assert.Equal([14], strays);
    }

    [Fact]
    public void Melds_set_apart_and_a_missed_tile_stay_in_the_hand()
    {
        // A gap where the model missed a tile, then a pung set apart with its claimed tile sideways.
        var detections = Row("1m 2m 3m 4p | | 6p 7s 8s 9s 5m 5m | 2z* 2z 2z");
        detections.AddRange(Discards);

        var (tiles, strays) = Arrange(detections);
        var melds = HandAssembler.FindMelds(detections, tiles);

        Assert.Equal(13, tiles.Count);
        Assert.Equal(Discards.Length, strays.Count);
        Assert.Equal(Meld.Pung(Tile.Parse("2z")), Assert.Single(melds).Meld);
    }

    [Fact]
    public void Melds_laid_just_above_the_hand_stay_in_it()
    {
        var detections = Row("1m 2m 3m 4p 5p 6p 5m 5m");
        detections.AddRange(Row("2z* 2z 2z | 7s 8s* 9s", y: 400 - H - 8));
        detections.AddRange(Discards);

        var (tiles, strays) = Arrange(detections);

        Assert.Equal(14, tiles.Count);
        Assert.Equal(Discards.Length, strays.Count);
        Assert.Equal(2, HandAssembler.FindMelds(detections, tiles).Count);
    }

    [Fact]
    public void Between_two_lines_as_long_the_bigger_tiles_are_the_hand()
    {
        // The photo is of the hand, so its tiles are nearer the camera than another line of the same length.
        var detections = Row("1m 2m 3m 4m 5m 6m", y: 100, scale: 0.6);
        detections.AddRange(Row("1p 2p 3p 4p 5p 6p", y: 400));

        var (tiles, strays) = Arrange(detections);

        Assert.All(tiles, t => Assert.Equal(Suit.Dots, t.Tile!.Value.Suit));
        Assert.Equal(Enumerable.Range(0, 6), strays);
    }

    [Fact]
    public void A_real_photo_keeps_all_its_tiles_when_discards_are_added()
    {
        // The angled real photo: its tiles differ in size and shape, but they are one hand.
        Detection[] real =
        [
            new("5s", 0.8128, 248.5, 393.6, 110.5, 94.8),
            new("5s", 0.7268, 358.4, 393.4, 113.2, 97.9),
            new("3p", 0.742, 474.6, 396.2, 102.7, 96.5),
            new("4p", 0.9051, 576.6, 367.7, 108.0, 125.3),
            new("0p", 0.8655, 682.5, 360.4, 110.6, 133.9),
            new("8m", 0.8869, 794.0, 394.1, 103.0, 96.6),
            new("8m", 0.9002, 897.1, 392.4, 105.7, 100.2),
            new("5m", 0.6905, 1000.2, 387.2, 114.8, 110.3),
            new("5m", 0.7162, 1108.6, 380.6, 113.9, 116.1),
            new("4m", 0.7914, 1211.8, 388.4, 115.5, 105.8),
            new("3m", 0.7409, 1311.7, 401.0, 130.9, 98.0),
            new("2m", 0.8155, 1411.9, 397.2, 138.3, 104.2),
        ];
        List<Detection> detections = [.. real, .. Discards.Select(d => d with { X = d.X * 3, Y = d.Y, Width = d.Width * 1.6, Height = d.Height * 1.6 })];

        var (tiles, strays) = Arrange(detections);

        Assert.Equal(12, tiles.Count);
        Assert.Equal(Enumerable.Range(12, Discards.Length), strays);
    }

    /// <summary>
    /// The model's boxes for a real photo of a table (1600×1200): the winning hand in a row at the front, and
    /// discards, the walls and a stray tile in the middle.
    /// </summary>
    private static readonly Detection[] RealTable =
    [
        new("8m", 0.873, 856.6, 813.9, 86.0, 79.8),
        new("4p", 0.863, 593.7, 786.4, 88.6, 107.6),
        new("8m", 0.86, 772.9, 815.2, 83.8, 76.9),
        new("0p", 0.852, 679.8, 788.0, 90.9, 107.7),
        new("3m", 0.846, 1200.8, 810.9, 102.9, 89.1),
        new("4m", 0.834, 1117.1, 811.2, 91.9, 83.9),
        new("3p", 0.81, 510.0, 811.3, 84.2, 82.3),
        new("5m", 0.798, 942.0, 799.2, 90.9, 98.4),
        new("5m", 0.788, 1032.0, 796.1, 90.6, 100.7),
        new("2m", 0.783, 1283.8, 819.9, 104.7, 80.4),
        new("5p", 0.738, 958.7, 469.0, 63.6, 36.5),
        new("8p", 0.692, 1143.5, 403.2, 76.5, 36.7),
        new("5s", 0.674, 325.2, 813.5, 85.8, 76.9),
        new("5s", 0.632, 497.2, 378.0, 71.5, 28.4),
        new("5s", 0.578, 419.3, 817.1, 88.7, 74.6),
        new("1p", 0.571, 440.6, 339.8, 71.0, 38.4),
        new("4z", 0.556, 0.0, 510.1, 69.4, 45.6),
        new("1p", 0.545, 984.9, 390.7, 79.0, 27.7),
        new("9s", 0.462, 1117.2, 354.0, 76.8, 33.4),
        new("8s", 0.434, 946.9, 449.6, 71.4, 40.7),
        new("8s", 0.431, 935.7, 432.8, 57.4, 35.5),
        new("4s", 0.426, 858.8, 251.3, 43.7, 26.5),
        new("8s", 0.344, 406.7, 785.7, 45.0, 28.1),
        new("8s", 0.34, 574.0, 354.9, 72.7, 24.4),
        new("8m", 0.336, 1147.2, 439.4, 82.3, 37.8),
        new("8s", 0.324, 436.4, 783.8, 50.8, 32.6),
        new("6s", 0.314, 695.7, 430.0, 53.2, 31.7),
        new("2z", 0.309, 1059.6, 380.0, 71.0, 24.5),
        new("6s", 0.292, 749.7, 431.7, 57.1, 31.4),
        new("3z", 0.271, 644.9, 394.4, 52.4, 28.6),
        new("4z", 0.271, 991.3, 413.9, 75.2, 26.5),
        new("0m", 0.265, 25.2, 471.1, 96.8, 42.4),
        new("8p", 0.257, 463.7, 306.3, 64.0, 33.1),
        new("3s", 0.257, 640.7, 505.8, 62.9, 35.6),
        new("4z", 0.226, 532.1, 290.9, 61.9, 31.6),
        new("4s", 0.217, 183.5, 312.9, 75.8, 37.2),
        new("8s", 0.211, 991.4, 437.0, 57.7, 29.3),
        new("2z", 0.199, 1069.8, 395.2, 74.3, 32.9),
        new("2z", 0.194, 1051.8, 356.5, 70.4, 26.8),
        new("7z", 0.187, 592.7, 322.8, 64.6, 25.5),
        new("2p", 0.185, 518.7, 323.2, 69.1, 29.8),
        new("6s", 0.182, 877.4, 435.2, 55.2, 31.5),
        new("6p", 0.175, 767.2, 504.8, 56.6, 38.6),
        new("9s", 0.166, 1124.4, 374.5, 75.5, 27.8),
        new("8s", 0.165, 345.0, 785.1, 55.7, 26.1),
        new("7s", 0.155, 1462.2, 430.0, 93.7, 40.9),
    ];

    [Fact]
    public void A_real_table_photo_keeps_only_the_hand_row()
    {
        var tiles = HandAssembler.Arrange(RealTable, out var strays);

        Assert.Equal(Tile.ParseMany("55s345p88m55432m"), tiles.Select(t => t.Tile!.Value));
        Assert.All(tiles, t => Assert.True(RealTable[t.DetectionIndex].Y > 700)); // the front row
        Assert.Equal(17, strays.Count);
        Assert.All(strays, i => Assert.True(RealTable[i].Y < 800));
    }

    [Fact]
    public void Thin_slivers_just_above_the_hand_are_not_melds()
    {
        // Strips a tile long but a third as tall, read off the edges of tiles behind the hand: as long
        // as a tile, but nowhere near as big.
        var detections = Row(Hand);
        detections.AddRange([
            new("6s", 0.4, 0, 400 - 20, W, H / 3),
            new("6s", 0.4, W + 1, 400 - 20, W, H / 3),
            new("6s", 0.4, 2 * (W + 1), 400 - 20, W, H / 3),
        ]);

        var (tiles, strays) = Arrange(detections);

        Assert.Equal(14, tiles.Count);
        Assert.Equal(3, strays.Count);
    }

    [Fact]
    public void A_face_down_tile_on_its_own_is_not_part_of_the_hand()
    {
        // A tile back in line with the hand but not closing a kong (back, tile, tile, back): a tile of
        // the wall pushed near the hand.
        var detections = Row(Hand);
        detections.Add(new Detection(HandAssembler.FaceDown, 0.6, 14 * (W + 1) + 5, 400, W, H));

        var (tiles, strays) = Arrange(detections);

        Assert.Equal(14, tiles.Count);
        Assert.Equal([14], strays);
    }

    [Fact]
    public void Face_down_ends_close_a_concealed_kong()
    {
        var detections = Row("1m 2m 3m 4p 5p 6p 7s 8s 9s 5m 5m");
        var x = 11 * (W + 1) + Gap;
        foreach (var label in new[] { HandAssembler.FaceDown, "1z", "1z", HandAssembler.FaceDown })
        {
            detections.Add(new Detection(label, 0.8, x, 400, W, H));
            x += W + 1;
        }

        var (tiles, strays) = Arrange(detections);
        var melds = HandAssembler.FindMelds(detections, tiles);

        Assert.Empty(strays);
        Assert.Equal(Meld.Kong(Tile.Parse("1z")) with { Concealed = true }, Assert.Single(melds).Meld);
        Assert.Equal(4, melds[0].Tiles.Count);
    }

    [Fact]
    public void Letters_in_a_screenshot_are_not_shown_as_tiles_left_out()
    {
        // A screenshot of the app: the hand's tiles, a tile drawn under them, and two letters read as tiles.
        var detections = Enumerable.Range(1, 9).Select(n => new Detection($"{n}m", 0.95, 60 + 58 * n, 640, 58, 80))
            .Append(new Detection("7z", 0.95, 48, 1103, 89, 121))
            .Append(new Detection("4p", 0.95, 265, 141, 32, 34))
            .Append(new Detection("8s", 0.72, 293, 897, 36, 26))
            .ToList();

        var arranged = HandAssembler.Arrange(detections, out var strays, 1390);

        Assert.Equal(9, arranged.Count);
        Assert.Equal([9, 10, 11], strays);
        Assert.Equal([9], HandAssembler.StraysToShow(detections, arranged, strays));
    }
}
