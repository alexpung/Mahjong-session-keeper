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
}
