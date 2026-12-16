using MahjongSessionKeeper.Domain.Recognition;
using MahjongSessionKeeper.Domain.Tiles;

namespace MahjongSessionKeeper.Domain.Tests;

public class HandAssemblerTests
{
    private static Detection D(string label, double x, double y, double w = 40, double h = 55, double conf = 0.9) =>
        new(label, conf, x, y, w, h);

    [Fact]
    public void Orders_rows_top_to_bottom_and_tiles_left_to_right()
    {
        var detections = new[]
        {
            D("3m", 100, 160), D("1m", 0, 165), D("2m", 50, 158), // bottom row, slightly uneven
            D("7z", 60, 100), D("7z", 10, 102),                      // top row, laid right above it
        };
        var tiles = HandAssembler.Arrange(detections);
        Assert.Equal(["7z", "7z", "1m", "2m", "3m"], tiles.Select(t => t.Tile.ToString()));
        Assert.Equal([0, 0, 1, 1, 1], tiles.Select(t => t.Row));
        Assert.Equal(1, tiles[2].DetectionIndex);
    }

    [Fact]
    public void Red_fives_read_as_fives_and_unknowns_need_review()
    {
        var tiles = HandAssembler.Arrange([D("0p", 0, 0), D("UNKNOWN", 50, 0), D("4s", 100, 0, conf: 0.4)]);
        Assert.Equal(Tile.Parse("5p"), tiles[0].Tile);
        Assert.False(tiles[0].NeedsReview);
        Assert.Null(tiles[1].Tile);
        Assert.True(tiles[1].NeedsReview);
        Assert.True(tiles[2].NeedsReview);
    }

    [Fact]
    public void Wide_boxes_are_marked_sideways()
    {
        var tiles = HandAssembler.Arrange([D("5m", 0, 0, w: 70, h: 45), D("5m", 80, 0)]);
        Assert.True(tiles[0].Sideways);
        Assert.False(tiles[1].Sideways);
    }

    [Fact]
    public void Empty_input_gives_no_tiles()
    {
        Assert.Empty(HandAssembler.Arrange([]));
    }

    [Fact]
    public void A_tile_laid_apart_from_the_hand_is_found()
    {
        // 1m 2m 3m 4p 5p 6p touching, then 7s a third of a tile away, at the end of the row.
        var detections = Enumerable.Range(0, 6).Select(k => D(new[] { "1m", "2m", "3m", "4p", "5p", "6p" }[k], k * 40, 100))
            .Append(D("7s", 6 * 40 + 14, 100)).ToArray();
        var tiles = HandAssembler.Arrange(detections);

        var apart = HandAssembler.SetApartTile(detections, tiles, HandAssembler.FindMelds(detections, tiles));

        Assert.Equal("7s", tiles[Assert.NotNull(apart)].Tile.ToString());
    }

    [Fact]
    public void No_tile_is_taken_when_the_hand_is_laid_touching()
    {
        var detections = Enumerable.Range(0, 7).Select(k => D(new[] { "1m", "2m", "3m", "4p", "5p", "6p", "7s" }[k], k * 40 + 1, 100)).ToArray();
        var tiles = HandAssembler.Arrange(detections);

        Assert.Null(HandAssembler.SetApartTile(detections, tiles, HandAssembler.FindMelds(detections, tiles)));
    }

    [Fact]
    public void Two_different_tiles_alone_leave_the_winning_tile_open()
    {
        // 1m alone at the start and 7s alone at the end: which one they won on can't be told.
        var detections = new[] { D("1m", 0, 100) }
            .Concat(Enumerable.Range(0, 5).Select(k => D(new[] { "2m", "3m", "4p", "5p", "6p" }[k], 54 + k * 40, 100)))
            .Append(D("7s", 54 + 5 * 40 + 14, 100)).ToArray();
        var tiles = HandAssembler.Arrange(detections);

        Assert.Null(HandAssembler.SetApartTile(detections, tiles, HandAssembler.FindMelds(detections, tiles)));
    }
}
