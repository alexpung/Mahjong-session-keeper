using MahjongSessionKeeper.Domain.Recognition;
using MahjongSessionKeeper.Domain.Tiles;

namespace MahjongSessionKeeper.Domain.Tests;

/// <summary>Riichi: dora indicators laid apart from the hand are read as such, and left out of the hand.</summary>
public class DoraIndicatorTests
{
    private const double W = 40, H = 55;

    private static List<Detection> Row(string tiles, double x, double y) =>
        [.. Tile.ParseMany(tiles).Select((t, k) => new Detection(t.ToString(), 0.9, x + k * (W + 1), y, W, H))];

    private static string Labels(IReadOnlyList<Detection> d, IEnumerable<int> indices) => string.Concat(indices.Select(i => d[i].Label));

    /// <summary>
    /// Alex's IMG_8828 (1600×1200 as the app reads it): a hand row, and two tiles set above it (flower tiles,
    /// read as 1s and 5m), taken as if they were the dora and ura-dora indicators.
    /// </summary>
    private static readonly Detection[] Photo8828 =
    [
        new("8p", 0.972, 1346, 589, 151, 116),
        new("3p", 0.963, 688, 572, 114, 154),
        new("6m", 0.960, 465, 579, 116, 160),
        new("0p", 0.958, 1127, 559, 115, 154),
        new("8p", 0.957, 1235, 553, 116, 156),
        new("4p", 0.954, 906, 565, 114, 154),
        new("5m", 0.953, 835, 262, 116, 169),
        new("0p", 0.953, 1017, 562, 114, 152),
        new("3p", 0.952, 575, 574, 114, 156),
        new("4m", 0.951, 237, 592, 117, 157),
        new("4p", 0.947, 800, 569, 109, 152),
        new("0m", 0.936, 350, 587, 118, 158),
        new("1s", 0.635, 728, 273, 118, 166),
    ];

    [Fact]
    public void Two_tiles_apart_are_dora_left_and_ura_right()
    {
        var (dora, ura) = HandAssembler.FindIndicators(Photo8828, 1200);
        Assert.Equal("1s", Labels(Photo8828, dora));
        Assert.Equal("5m", Labels(Photo8828, ura));

        // ...and the hand is read without them.
        var hand = HandAssembler.Arrange(Photo8828, out _, 1200, [.. dora, .. ura]);
        Assert.Equal(11, hand.Count);
        Assert.DoesNotContain(hand, t => dora.Contains(t.DetectionIndex) || ura.Contains(t.DetectionIndex));
    }

    /// <summary>
    /// IMG_8828's hand with mocked indicators in place of its two tiles, at the photo's tile size (about 117×166),
    /// laid as Alex lays them: rows of one to three tiles, the dora above the ura-dora, touching.
    /// </summary>
    [Theory]
    [InlineData("3m", "7z", 1)]          // 2 tiles: left dora, right ura (one row)
    [InlineData("3m9p", "7z1s", 2)]      // 4 tiles: two rows of two
    [InlineData("3m9p4z", "7z1s5s", 3)]  // 6 tiles: two rows of three
    public void Mocked_indicators_beside_a_real_hand(string dora, string ura, int perRow)
    {
        List<Detection> photo = [.. Photo8828.Where(d => d.Y > 400)]; // the hand row only
        var top = Tile.ParseMany(dora);
        var bottom = Tile.ParseMany(ura);
        double x = 700, y = 250, w = 117, h = 166;
        if (perRow == 1)
        {
            photo.Add(new(top[0].ToString(), 0.9, x, y, w, h));
            photo.Add(new(bottom[0].ToString(), 0.9, x + w + 2, y + 3, w, h));
        }
        else
        {
            // the top row a little higher up the photo than the bottom one, and tiles boxed a little unevenly
            for (var k = 0; k < perRow; k++)
            {
                photo.Add(new(top[k].ToString(), 0.9, x + k * (w + 2), y - 170 + k, w, h - 2));
                photo.Add(new(bottom[k].ToString(), 0.9, x + k * (w + 2) + 3, y, w + 1, h));
            }
        }

        var (doraFound, uraFound) = HandAssembler.FindIndicators(photo, 1200);
        Assert.Equal(dora, Labels(photo, doraFound));
        Assert.Equal(ura, Labels(photo, uraFound));
        var hand = HandAssembler.Arrange(photo, out var strays, 1200, [.. doraFound, .. uraFound]);
        Assert.Equal("4m0m6m3p3p4p4p0p0p8p8p", string.Concat(hand.Select(t => photo[t.DetectionIndex].Label)));
        Assert.Empty(strays);
    }

    [Fact]
    public void Two_rows_are_dora_on_top_and_ura_below()
    {
        List<Detection> d = [.. Row("123m456p789s11z", 0, 400), .. Row("19m", 200, 200), .. Row("5p7z", 200, 256)];
        var (dora, ura) = HandAssembler.FindIndicators(d, 600);
        Assert.Equal("1m9m", Labels(d, dora));
        Assert.Equal("5p7z", Labels(d, ura));
    }

    [Fact]
    public void A_hand_alone_has_no_indicators() =>
        Assert.Empty(HandAssembler.FindIndicators(Row("123m456p789s11z22z", 0, 400), 600).Dora);

    [Fact]
    public void Two_tiles_touching_the_hand_are_not_indicators()
    {
        List<Detection> d = [.. Row("123m456p789s11z", 0, 400), .. Row("19m", 0, 456)];
        Assert.Empty(HandAssembler.FindIndicators(d, 600).Dora);
    }

    [Fact]
    public void Two_such_groups_are_too_unclear_to_use()
    {
        List<Detection> d = [.. Row("123m456p789s11z", 0, 400), .. Row("19m", 100, 200), .. Row("5p7z", 400, 200)];
        Assert.Empty(HandAssembler.FindIndicators(d, 600).Dora);
    }

    [Fact]
    public void Three_tiles_apart_are_not_indicators()
    {
        List<Detection> d = [.. Row("123m456p789s11z", 0, 400), .. Row("19m1p", 200, 200)];
        Assert.Empty(HandAssembler.FindIndicators(d, 600).Dora);
    }

    /// <summary>IMG_8860, turned upright by the detector (1600×900).</summary>
    private static readonly Detection[] Photo8860 =
    [
        new("9s", 0.681, 0, -2, 61, 88),
        new("1p", 0.958, 52, 551, 111, 135),
        new("1p", 0.944, 153, 548, 106, 140),
        new("6p", 0.945, 252, 544, 105, 137),
        new("7p", 0.968, 347, 534, 105, 140),
        new("7p", 0.951, 443, 529, 99, 139),
        new("8p", 0.962, 536, 528, 99, 136),
        new("8p", 0.933, 627, 526, 102, 138),
        new("9p", 0.935, 652, 101, 81, 94),
        new("3m", 0.965, 655, 190, 84, 129),
        new("9p", 0.948, 720, 514, 97, 136),
        new("7z", 0.946, 732, 100, 79, 92),
        new("4z", 0.942, 735, 186, 85, 119),
        new("3m", 0.953, 809, 506, 99, 136),
        new("4m", 0.953, 895, 488, 110, 138),
        new("5m", 0.963, 1067, 466, 109, 132),
        new("6z", 0.931, 1239, 473, 115, 130),
        new("6z", 0.941, 1345, 500, 130, 94),
        new("6z", 0.915, 1457, 470, 109, 119),
    ];

    /// <summary>IMG_8861, turned upright by the detector (1600×900).</summary>
    private static readonly Detection[] Photo8861 =
    [
        new("1p", 0.954, 73, 487, 117, 136),
        new("1p", 0.943, 174, 488, 108, 142),
        new("6p", 0.957, 271, 487, 104, 140),
        new("7p", 0.96, 367, 486, 104, 137),
        new("7p", 0.957, 461, 486, 102, 139),
        new("8p", 0.962, 555, 489, 97, 137),
        new("8p", 0.951, 647, 490, 97, 139),
        new("9p", 0.963, 738, 484, 95, 137),
        new("3m", 0.947, 747, 226, 83, 124),
        new("4z", 0.929, 827, 225, 85, 119),
        new("3m", 0.977, 830, 485, 92, 134),
        new("4m", 0.963, 918, 474, 105, 134),
        new("5m", 0.983, 1086, 455, 105, 126),
        new("6z", 0.932, 1250, 471, 116, 125),
        new("6z", 0.942, 1360, 502, 130, 97),
        new("6z", 0.902, 1469, 477, 109, 122),
    ];

    /// <summary>IMG_8862, turned upright by the detector (1600×900).</summary>
    private static readonly Detection[] Photo8862 =
    [
        new("1p", 0.931, 36, 596, 106, 119),
        new("1p", 0.966, 125, 596, 103, 131),
        new("6p", 0.957, 220, 595, 96, 128),
        new("7p", 0.939, 308, 591, 99, 129),
        new("7p", 0.962, 396, 590, 93, 135),
        new("8p", 0.961, 482, 592, 93, 128),
        new("8p", 0.952, 570, 592, 91, 130),
        new("9p", 0.968, 654, 584, 90, 131),
        new("3m", 0.949, 741, 578, 87, 128),
        new("4m", 0.959, 822, 569, 98, 130),
        new("3m", 0.948, 901, 252, 77, 112),
        new("4z", 0.922, 975, 251, 79, 101),
        new("5m", 0.962, 986, 554, 95, 124),
        new("6z", 0.933, 1148, 568, 98, 119),
        new("6z", 0.952, 1241, 598, 120, 86),
        new("6z", 0.911, 1348, 568, 98, 114),
    ];

    /// <summary>
    /// Alex's photos of one hand shot with the phone held sideways: ten tiles, the winning 5m set apart, a pung of
    /// Green Dragons, and the indicators beyond the hand (two rows of two, or two side by side).
    /// </summary>
    [Theory]
    [InlineData(8860, "9p7z", "3m4z")]
    [InlineData(8861, "3m", "4z")]
    [InlineData(8862, "3m", "4z")]
    public void Hand_and_indicators_of_a_photo_shot_sideways(int photo, string doraShown, string uraShown)
    {
        var d = photo switch { 8860 => Photo8860, 8861 => Photo8861, _ => Photo8862 };
        var (dora, ura) = HandAssembler.FindIndicators(d, 900);
        Assert.Equal(doraShown, Labels(d, dora));
        Assert.Equal(uraShown, Labels(d, ura));

        var hand = HandAssembler.Arrange(d, out _, 900, [.. dora, .. ura]);
        Assert.Equal("1p1p6p7p7p8p8p9p3m4m5m6z6z6z", string.Concat(hand.Select(t => d[t.DetectionIndex].Label)));
        var melds = HandAssembler.FindMelds(d, hand);
        var pung = Assert.Single(melds);
        Assert.Equal(MahjongSessionKeeper.Domain.Rules.ZungJung.Scoring.MeldKind.Pung, pung.Meld.Kind);
        var won = HandAssembler.SetApartTile(d, hand, melds);
        Assert.Equal("5m", d[hand[won!.Value].DetectionIndex].Label);
    }

    /// <summary>IMG_8861 and IMG_8860 (an open hand, no riichi) with only some of their indicators on the table.</summary>
    [Theory]
    [InlineData(8861, "3m")]
    [InlineData(8861, "4z")]
    [InlineData(8860, "9p")]
    public void One_tile_beyond_a_whole_hand_is_the_dora(int photo, string shown)
    {
        List<Detection> d = [.. (photo == 8860 ? Photo8860 : Photo8861).Where(t => t.Y > 400 || t.Label == shown)];
        var (dora, ura) = HandAssembler.FindIndicators(d, 900);
        Assert.Equal(shown, Labels(d, dora));
        Assert.Empty(ura);
        var hand = HandAssembler.Arrange(d, out _, 900, dora);
        Assert.Equal(14, hand.Count);
    }

    [Theory]
    [InlineData("3m9p4z")]
    [InlineData("3m9p4z1s")]
    [InlineData("3m9p4z1s2z")]
    public void A_row_beyond_a_whole_hand_is_all_dora(string row)
    {
        List<Detection> d = [.. Row("123m456p789s11z222z", 0, 400), .. Row(row, 200, 200)];
        var (dora, ura) = HandAssembler.FindIndicators(d, 600);
        Assert.Equal(row, Labels(d, dora));
        Assert.Empty(ura);
    }

    [Fact]
    public void One_tile_that_completes_a_ready_hand_is_the_winning_tile()
    {
        List<Detection> d = [.. Row("123m456p789s1z222z", 0, 400), .. Row("1z", 200, 250)];
        Assert.Empty(HandAssembler.FindIndicators(d, 600).Dora);
        d[^1] = d[^1] with { Label = "3z" }; // completes nothing: the dora, the winning tile left on the table
        Assert.Equal("3z", Labels(d, HandAssembler.FindIndicators(d, 600).Dora));
    }

    [Fact]
    public void One_tile_beyond_a_short_hand_is_not_taken_for_the_dora()
    {
        List<Detection> d = [.. Row("123m456p789s22z", 0, 400), .. Row("1z", 200, 200)];
        Assert.Empty(HandAssembler.FindIndicators(d, 600).Dora);
    }

    [Fact]
    public void A_tile_in_line_with_the_hand_is_not_the_dora()
    {
        List<Detection> d = [.. Row("123m456p789s11z222z", 0, 400), .. Row("3z", 700, 400)];
        Assert.Empty(HandAssembler.FindIndicators(d, 600).Dora);
    }

    [Fact]
    public void A_tile_cut_off_by_the_photos_edge_is_not_the_dora()
    {
        List<Detection> d = [.. Row("123m456p789s11z222z", 0, 400), .. Row("3z", 200, 200), .. Row("9s", 500, 0)];
        Assert.Equal("3z", Labels(d, HandAssembler.FindIndicators(d, 600).Dora));
    }
}
