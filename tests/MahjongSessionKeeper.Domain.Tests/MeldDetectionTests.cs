using MahjongSessionKeeper.Domain.Recognition;
using MahjongSessionKeeper.Domain.Rules.ZungJung.Scoring;
using MahjongSessionKeeper.Domain.Tiles;

namespace MahjongSessionKeeper.Domain.Tests;

public class MeldDetectionTests
{
    private const double W = 40, H = 55, Gap = 30;

    /// <summary>
    /// Lays tiles out in one row like a photo: "123m 99s | 5p* 5p 5p" where * is a sideways tile
    /// (wide box, bottom-aligned) and | is a gap between groups.
    /// </summary>
    private static List<Detection> Row(string layout, double y = 100)
    {
        var detections = new List<Detection>();
        var x = 0.0;
        foreach (var token in layout.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (token == "|") { x += Gap; continue; }
            var sideways = token.EndsWith('*');
            foreach (var tile in Tile.ParseMany(token.TrimEnd('*')))
            {
                var (w, h) = sideways ? (H, W) : (W, H);
                detections.Add(new Detection(tile.ToString(), 0.9, x, y + (H - h), w, h));
                x += w + 1;
            }
        }
        return detections;
    }

    private static (IReadOnlyList<DetectedTile> Tiles, IReadOnlyList<MeldGroup> Melds) Find(List<Detection> detections)
    {
        var tiles = HandAssembler.Arrange(detections);
        return (tiles, HandAssembler.FindMelds(detections, tiles));
    }

    [Fact]
    public void Pung_with_a_sideways_tile_is_found()
    {
        var (tiles, melds) = Find(Row("1m 2m 3m 4p 5p 6p 9s 9s | 5p* 5p 5p"));
        var meld = Assert.Single(melds);
        Assert.Equal(Meld.Pung(Tile.Parse("5p")), meld.Meld);
        Assert.Equal([8, 9, 10], meld.Tiles);
        Assert.Single(tiles, t => t.Sideways);
    }

    [Theory]
    [InlineData("4s* 3s 5s")]   // claimed tile on the left
    [InlineData("3s 4s* 5s")]   // in the middle
    [InlineData("3s 5s 4s*")]   // on the right
    public void Chow_is_found_wherever_the_sideways_tile_is(string meld)
    {
        var (_, melds) = Find(Row($"1m 2m 3m 9s 9s | {meld}"));
        Assert.Equal(Meld.Chow(Tile.Parse("3s")), Assert.Single(melds).Meld);
    }

    [Fact]
    public void Meld_with_one_tile_that_fits_no_meld_is_guessed_from_the_others()
    {
        // 1z 2p 2p with the 1z sideways: a 2p pung, its claimed tile misread.
        var (tiles, melds) = Find(Row("1m 2m 3m 4s 5s 6s 7s 8s 9s 9m 9m | 1z* 2p 2p"));
        var meld = Assert.Single(melds);
        Assert.Equal(Meld.Pung(Tile.Parse("2p")), meld.Meld);
        Assert.Equal([(11, Tile.Parse("2p"))], meld.Guessed);
    }

    [Fact]
    public void Concealed_hand_one_tile_off_a_win_guesses_that_tile()
    {
        // 123m 456s 99m 12p + a 5p pung, the 3p unsure and read as 3s: the 3p makes the win.
        var detections = Row("1m 2m 3m 4s 5s 6s 9m 9m 1p 2p 3s | 5p* 5p 5p");
        detections[10] = detections[10] with { Confidence = 0.4 };
        var (tiles, melds) = Find(detections);
        Assert.Equal((10, Tile.Parse("3p")), HandAssembler.GuessConcealed(tiles, melds));
    }

    [Fact]
    public void Winning_hand_needs_no_guess()
    {
        var (tiles, melds) = Find(Row("1m 2m 3m 4s 5s 6s 9m 9m 1p 2p 3p | 5p* 5p 5p"));
        Assert.Null(HandAssembler.GuessConcealed(tiles, melds));
    }

    [Fact]
    public void Exposed_kong_is_four_identical_with_one_sideways()
    {
        var (_, melds) = Find(Row("1m 2m 3m 9s 9s | 7z 7z* 7z 7z"));
        var kong = Assert.Single(melds);
        Assert.Equal(Meld.Kong(Tile.Parse("7z")), kong.Meld);
        Assert.False(kong.Meld.Concealed);
        Assert.Equal(4, kong.Tiles.Count);
    }

    [Fact]
    public void Separate_group_of_four_identical_upright_tiles_is_a_concealed_kong()
    {
        var (_, melds) = Find(Row("1m 2m 3m 4p 5p 6p 9s 9s | 2m 2m 2m 2m"));
        var kong = Assert.Single(melds);
        Assert.Equal(Meld.Kong(Tile.Parse("2m"), concealed: true), kong.Meld);
    }

    [Fact]
    public void Several_melds_side_by_side_are_all_found()
    {
        var (_, melds) = Find(Row("2m 3m 4m 9s 9s | 5p* 5p 5p 7s 8s* 9s | 1z 1z 1z* 1z"));
        Assert.Equal(
            [Meld.Pung(Tile.Parse("5p")), Meld.Chow(Tile.Parse("7s")), Meld.Kong(Tile.Parse("1z"))],
            melds.Select(m => m.Meld));
    }

    [Fact]
    public void Sideways_tile_that_makes_no_set_is_left_alone()
    {
        var (_, melds) = Find(Row("1m 2m 3m 9s 9s | 5p* 7s 1z"));
        Assert.Empty(melds);
    }

    [Fact]
    public void Four_identical_tiles_inside_the_hand_are_not_a_kong()
    {
        var (_, melds) = Find(Row("2m 2m 2m 2m 3m 4m 5p 6p 7p 9s 9s"));
        Assert.Empty(melds);
    }

    [Fact]
    public void Full_winning_hand_with_two_exposed_melds_scores()
    {
        var detections = Row("2m 3m 4m 6p 7p 8p 5s 5s | 7z* 7z 7z | 1s 2s* 3s");
        var (tiles, melds) = Find(detections);
        Assert.Equal(2, melds.Count);

        var inMelds = melds.SelectMany(m => m.Tiles).ToHashSet();
        var concealed = tiles.Where((_, i) => !inMelds.Contains(i)).Select(t => t.Tile!.Value).ToList();
        var hand = new WinningHand(concealed, melds.Select(m => m.Meld).ToList(), Tile.Parse("5s"), SelfDrawn: false,
            MahjongSessionKeeper.Domain.Sessions.Wind.South);
        var score = ZungJungScorer.Score(hand, MahjongSessionKeeper.Domain.Rules.ZungJung.ZungJungSettings.Default);
        Assert.Equal(10, score.Value); // Value Honor (Red Dragon) only; exposed melds rule out Concealed Hand
    }

    /// <summary>The 12 boxes the model found in a real, angled photo (no tiles sideways).</summary>
    private static readonly Detection[] RealPhoto =
    [
        new("5s", 0.8128, 248.5, 93.6, 110.5, 94.8),
        new("5s", 0.7268, 358.4, 93.4, 113.2, 97.9),
        new("3p", 0.742, 474.6, 96.2, 102.7, 96.5),
        new("4p", 0.9051, 576.6, 67.7, 108.0, 125.3),
        new("0p", 0.8655, 682.5, 60.4, 110.6, 133.9),
        new("8m", 0.8869, 794.0, 94.1, 103.0, 96.6),
        new("8m", 0.9002, 897.1, 92.4, 105.7, 100.2),
        new("5m", 0.6905, 1000.2, 87.2, 114.8, 110.3),
        new("5m", 0.7162, 1108.6, 80.6, 113.9, 116.1),
        new("4m", 0.7914, 1211.8, 88.4, 115.5, 105.8),
        new("3m", 0.7409, 1311.7, 101.0, 130.9, 98.0),
        new("2m", 0.8155, 1411.9, 97.2, 138.3, 104.2),
    ];

    private static List<Detection> WithConfidence(List<Detection> detections, int index, double confidence)
    {
        detections[index] = detections[index] with { Confidence = confidence };
        return detections;
    }

    [Fact]
    public void Weak_sideways_tile_beside_a_meld_is_kept()
    {
        // The model is less sure of rotated tiles: a 0.2 claimed tile still completes the chow.
        var detections = WithConfidence(Row("1m 2m 3m 9s 9s | 3p* 4p 5p"), 5, 0.2);
        var (tiles, melds) = Find(detections);
        Assert.Equal(8, tiles.Count);
        Assert.True(tiles[5].NeedsReview);
        Assert.Equal(Meld.Chow(Tile.Parse("3p")), Assert.Single(melds).Meld);
    }

    [Fact]
    public void Weak_tile_in_line_with_the_hand_is_kept_for_review()
    {
        // In a real photo the model was only 0.27 sure of a 7m that was there: in the hand's line, it counts.
        var detections = WithConfidence(Row("1m 2m 3m 9s 9s | 3p 4p 5p"), 5, 0.2);
        var (tiles, _) = Find(detections);
        Assert.Equal(8, tiles.Count);
        Assert.True(Assert.Single(tiles, t => t.DetectionIndex == 5).NeedsReview);
    }

    [Fact]
    public void Weak_tile_away_from_the_hand_is_dropped()
    {
        var detections = Row("1m 2m 3m 9s 9s | 3p 4p 5p");
        detections.Add(new Detection("7m", 0.2, 100, 300, W, H));
        var (tiles, _) = Find(detections);
        Assert.Equal(8, tiles.Count);
        Assert.DoesNotContain(tiles, t => t.DetectionIndex == 8);
    }

    [Fact]
    public void Weak_sideways_box_far_from_any_tile_is_dropped()
    {
        var detections = Row("1m 2m 3m 9s 9s");
        detections.Add(new Detection("7z", 0.2, 900, 115, H, W));
        Assert.Equal(5, HandAssembler.Arrange(detections).Count);
    }

    [Fact]
    public void Weak_detection_overlapping_a_tile_is_dropped()
    {
        var detections = Row("1m 2m 3m 9s 9s");
        detections.Add(new Detection("4m", 0.2, 50, 115, H, W)); // over the second tile
        Assert.Equal(5, HandAssembler.Arrange(detections).Count);
    }

    [Fact]
    public void Fragments_above_a_real_hand_do_not_make_a_meld()
    {
        // Browser detections from the bottom of a whole-table photo: the hand row, plus small
        // "8s" boxes the model finds on the tops of the bamboo tiles (one of them weak).
        List<Detection> detections =
        [
            new("5s", 0.67, 325, 813, 86, 77),
            new("8s", 0.17, 345, 785, 56, 26),
            new("8s", 0.34, 407, 786, 45, 28),
            new("5s", 0.58, 419, 817, 89, 75),
            new("8s", 0.32, 436, 784, 51, 33),
            new("3p", 0.81, 510, 811, 84, 82),
            new("4p", 0.86, 594, 786, 89, 108),
            new("0p", 0.85, 680, 788, 91, 108),
            new("8m", 0.86, 773, 815, 84, 77),
            new("8m", 0.87, 857, 814, 86, 80),
            new("5m", 0.80, 942, 799, 91, 98),
            new("5m", 0.79, 1032, 796, 91, 101),
            new("4m", 0.83, 1117, 811, 92, 84),
            new("3m", 0.85, 1201, 811, 103, 89),
            new("2m", 0.78, 1284, 820, 105, 80),
        ];
        var (tiles, melds) = Find(detections);
        Assert.Empty(melds);
        Assert.DoesNotContain(tiles, t => t.Confidence < HandAssembler.MinConfidence);
    }

    [Fact]
    public void Perspective_in_a_real_photo_does_not_look_sideways()
    {
        // Upright tiles in this photo range from 0.83 to 1.34 wide-to-high because of the camera angle.
        var (tiles, melds) = Find([.. RealPhoto]);
        Assert.Equal(12, tiles.Count);
        Assert.DoesNotContain(tiles, t => t.Sideways);
        Assert.Empty(melds);
    }
}
