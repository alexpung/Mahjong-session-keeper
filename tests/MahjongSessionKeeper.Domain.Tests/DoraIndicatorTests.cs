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
