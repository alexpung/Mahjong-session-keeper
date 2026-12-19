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
    private static (IReadOnlyList<DetectedTile> Tiles, IReadOnlyList<int> Strays, IReadOnlyList<MeldGroup> Melds) Read(Detection[] photo, double height = 0)
    {
        var tiles = HandAssembler.Arrange(photo, out var strays, height);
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
    public void Kong_backs_found_beside_the_pair_close_the_kong()
    {
        // Sample 3 with the boxes the app's own back finder puts on the two face-down tiles of the East kong.
        Detection[] photo =
        [
            .. Sample3,
            new(HandAssembler.FaceDown, 0.6, 875, 517, 78, 75),
            new(HandAssembler.FaceDown, 0.6, 1092, 515, 78, 75),
        ];
        var (tiles, _, melds) = Read(photo);

        var kong = Assert.Single(melds, m => m.Meld.Kind == MeldKind.Kong);
        Assert.Equal(Meld.Kong(Tile.Parse("1z")) with { Concealed = true }, kong.Meld);
        Assert.Equal(4, kong.Tiles.Count);
        Assert.Equal(2, kong.Tiles.Count(i => tiles[i].Tile is null));
        Assert.Equal(Tile.ParseMany("23334s123p").Order(), Concealed(tiles, melds));
    }

    [Fact]
    public void Shot_in_portrait_the_same_hand_still_has_its_pungs()
    {
        // Sample 2 again, shrunk into a portrait frame as a phone held upright sees it: tiles about half the size.
        var (_, _, melds) = Read(Sample2Portrait);

        Assert.Equal(2, melds.Count);
        Assert.All(melds, m => Assert.Equal(MeldKind.Pung, m.Meld.Kind));
    }

    [Theory]
    [InlineData(1, null)] // the 7m the model missed leaves 6m and 8m both alone: no telling which
    [InlineData(2, "8m")]
    [InlineData(3, "3p")]
    [InlineData(5, "5p")] // the pair, both laid apart: either is the 5p
    [InlineData(6, "5p")]
    [InlineData(7, "7s")]
    [InlineData(8, "4z")]
    [InlineData(10, "1m")]
    [InlineData(11, "1m")]
    [InlineData(12, "2p")]
    [InlineData(13, "2p")]
    [InlineData(14, "1m")]
    [InlineData(4, null)] // nothing laid apart
    [InlineData(9, null)]
    public void The_tile_laid_apart_is_taken_as_the_winning_tile(int sample, string? winning)
    {
        var photo = sample switch
        {
            1 => Sample1, 2 => Sample2, 3 => Sample3, 4 => Sample4, 5 => Sample5, 6 => Sample6, 7 => Sample7,
            8 => Sample8, 9 => Sample9, 10 => Sample10, 11 => Sample11, 12 => Sample12, 13 => Sample13, _ => Sample14,
        };
        var (tiles, _, melds) = Read(photo);

        var apart = HandAssembler.SetApartTile(photo, tiles, melds);

        Assert.Equal(winning, apart is { } i ? tiles[i].Tile.ToString() : null);
    }

    [Fact]
    public void Sevens_the_model_missed_or_misread_come_back_from_the_second_look()
    {
        // 678m 222s 3s, winning on the 3s laid apart, with exposed chows 567p and 678m (5p and 7m sideways).
        // The model missed the concealed 7m (the detector's second look found it in the gap, unsure) and read
        // the sideways 7m as a 9m (the second look, the photo also read turned upright, relabels it).
        var (tiles, _, melds) = Read(Sample15);

        Assert.Equal([Meld.Chow(Tile.Parse("6m")), Meld.Chow(Tile.Parse("5p"))], melds.Select(m => m.Meld).OrderBy(m => m.First));
        Assert.Equal(Tile.ParseMany("678m2223s3s").Order(), Concealed(tiles, melds));
        Assert.True(tiles.Single(t => t.Tile == Tile.Parse("7m") && !t.Sideways).NeedsReview);
        Assert.Equal("3s", HandAssembler.SetApartTile(Sample15, tiles, melds) is { } i ? tiles[i].Tile.ToString() : null);
    }

    [Fact]
    public void A_White_Dragon_lying_sideways_stays_a_White_Dragon()
    {
        // 111z 33p 123m, winning on the 1m laid apart, with an exposed chow 678s (6s sideways) beside the hand
        // and an exposed White Dragon pung above it (its first tile sideways). The model hardly scores the
        // blank faces; the app's blank-face finder boxes them, and the second look must not relabel the
        // sideways one by the model's leftover scores there (it took a 2s).
        var (tiles, _, melds) = Read(Sample16);

        Assert.Equal([Meld.Chow(Tile.Parse("6s")), Meld.Pung(Tile.Parse("5z"))], melds.Select(m => m.Meld).OrderBy(m => m.First));
        Assert.Contains(melds, m => m.Meld == Meld.Pung(Tile.Parse("5z")) && m.Tiles.Any(i => tiles[i].Sideways));
        Assert.Equal(Tile.ParseMany("111z33p123m").Order(), Concealed(tiles, melds));
        Assert.Equal("1m", HandAssembler.SetApartTile(Sample16, tiles, melds) is { } i ? tiles[i].Tile.ToString() : null);
    }

    [Fact]
    public void A_white_dragon_pung_near_the_camera_is_three_tiles_not_a_kong()
    {
        // 999m 456s 77z, with an exposed chow 789p (7p sideways) and an exposed White Dragon pung at the end of
        // the row (its last tile sideways), shot at a slant with a heap of smaller, further-off tiles behind.
        // The blank-face finder used to size faces by all the tiles, most of them the small ones in the heap:
        // the two upright White Dragons looked too tall to be faces and the sideways one wide enough for two.
        // Measured against the tiles nearest them, they are three White Dragons, one sideways.
        var (tiles, _, melds) = Read(Sample17);

        Assert.Equal([Meld.Chow(Tile.Parse("7p")), Meld.Pung(Tile.Parse("5z"))], melds.Select(m => m.Meld).OrderBy(m => m.First));
        Assert.Contains(melds, m => m.Meld == Meld.Pung(Tile.Parse("5z")) && m.Tiles.Count(i => tiles[i].Sideways) == 1);
        Assert.Equal(Tile.ParseMany("999m456s77z").Order(), Concealed(tiles, melds));
    }

    [Fact]
    public void Upside_down_sevens_and_a_five_come_back_from_the_photo_turned_round()
    {
        // 555z 999m 77m 66m 55m and a Red Dragon at each end of the row (the model misses both), shot from across
        // the table, with the two 7m and one 5m laid upside down. Read the right way up, the model takes the
        // 7m for 6m (0.53, 0.40, with a trace of 7m) and the 5m for a 6m (0.6): the photo turned half round
        // reads the 5m as a 5m, and an unsure 6m or 9m with a trace of 7m is taken for a 7m, marked for review.
        var (tiles, _, melds) = Read(Sample18);

        Assert.Empty(melds);
        Assert.Equal(Tile.ParseMany("555z999m77m66m55m").Order(), Concealed(tiles, melds));
        Assert.All(tiles.Where(t => t.Tile == Tile.Parse("7m")), t => Assert.True(t.NeedsReview));
    }

    [Fact]
    public void Wall_tiles_face_down_behind_the_hand_dont_join_it()
    {
        // IMG_8702 read by an RF-DETR model, which also finds three tiles of the wall lying face down just
        // in front of the hand. Taken for melds stacked against it, they made the hand longer than any
        // hand can be, and a row of the heap nearer the camera was read as the hand instead.
        var (tiles, _, melds) = Read(Sample19);

        Assert.Empty(melds);
        var hand = Concealed(tiles, melds);
        Assert.Equal(14, hand.Count());
        Assert.Contains(Tile.Parse("5z"), hand);
        Assert.Contains(Tile.Parse("9m"), hand);
        Assert.DoesNotContain(Tile.Parse("8s"), hand);
    }

    [Theory]
    [InlineData(20)] // IMG_8733: one row, the 7m kong with a stray box across its two faces
    [InlineData(21)] // IMG_8734: the 7m kong a row above; the added White Dragon's lower tile boxed nearly square
    [InlineData(22)] // IMG_8735: two rows of melds, the 3m kong with one back seen, the 2m set apart between them
    public void Four_kongs_close_up_with_the_winning_tile_apart(int sample)
    {
        // 2m and four kongs: 7m and 3m concealed (back, face, face, back), 4z exposed (a tile sideways) and 5z made
        // from a pung by adding a tile (two blank faces sideways, one on the other).
        var (tiles, _, melds) = Read(sample switch { 20 => Sample20, 21 => Sample21, _ => Sample22 });

        Assert.Equal([Tile.Parse("2m")], Concealed(tiles, melds));
        Assert.Equal(
            ["Kong 3m concealed", "Kong 4z", "Kong 5z", "Kong 7m concealed"],
            melds.Select(m => $"{m.Meld.Kind} {m.Meld.First}{(m.Meld.Concealed ? " concealed" : "")}").Order());
    }

    [Fact]
    public void Chow_whose_claimed_seven_lies_sideways_upside_down()
    {
        // IMG_8736: 678m 4z, with chows 123m, 567m and 567s, each with its claimed tile sideways. The 7m of
        // 567m lies sideways and upside down, and the model reads it as a 1z: the run's missing 7m.
        var (_, _, melds) = Read(Sample23);

        Assert.Equal(["Chow 1m", "Chow 5m", "Chow 5s"], melds.Select(m => $"{m.Meld.Kind} {m.Meld.First}").Order());
    }

    [Fact]
    public void Pung_set_a_tile_apart_above_the_melds()
    {
        // IMG_8738: 1233m, with chows 567m (its 7m sideways and upside down, read as a weak 1z) and 567s, and a
        // White Dragon pung set about a tile's length above them.
        var (tiles, _, melds) = Read(Sample24);

        Assert.Equal(Tile.ParseMany("1233m").Order(), Concealed(tiles, melds));
        Assert.Equal(["Chow 5m", "Chow 5s", "Pung 5z"], melds.Select(m => $"{m.Meld.Kind} {m.Meld.First}").Order());
    }

    [Fact]
    public void Short_hand_takes_in_the_pung_set_apart_and_leaves_a_stray_guess()
    {
        // IMG_8740: 1233m, with chows 567s and 567m (its 7m sideways and upside down, surely read as a 1z) and a
        // White Dragon pung further up, its upright tiles boxed small. The hand comes out short of 14 tiles,
        // so the pung is taken in; a large unsure 6s box over the table between the rows is not a tile.
        var (tiles, _, melds) = Read(Sample25, 1200);

        Assert.Equal(Tile.ParseMany("1233m").Order(), Concealed(tiles, melds));
        Assert.Equal(["Chow 5m", "Chow 5s", "Pung 5z"], melds.Select(m => $"{m.Meld.Kind} {m.Meld.First}").Order());
    }

    [Fact]
    public void Run_set_apart_past_the_melds_is_a_meld_though_no_tile_looks_sideways()
    {
        // IMG_8742: 1233m | 567s chow | White Dragon pung | 567m chow, all in one row along the rail. The 567m
        // chow's claimed 7m lies sideways upside down, boxed short so it looks upright.
        var (tiles, _, melds) = Read(Sample26, 1200);

        Assert.Equal(Tile.ParseMany("1233m").Order(), Concealed(tiles, melds));
        Assert.Equal(["Chow 5m", "Chow 5s", "Pung 5z"], melds.Select(m => $"{m.Meld.Kind} {m.Meld.First}").Order());
    }

    [Fact]
    public void Short_hand_row_takes_in_melds_laid_a_little_further_off()
    {
        // IMG_8756: 2233p on its own at the left; a White Dragon pung, a 234m chow and a 9p kong (backs at the
        // ends) stacked to the right, about three tiles away.
        var (tiles, _, melds) = Read(Sample27, 1200);

        Assert.Equal(Tile.ParseMany("2233p").Order(), Concealed(tiles, melds));
        Assert.Equal(["Chow 2m", "Kong 9p", "Pung 5z"], melds.Select(m => $"{m.Meld.Kind} {m.Meld.First}").Order());
    }

    [Fact]
    public void Added_tiles_join_their_own_pungs_when_two_melds_are_stacked()
    {
        // IMG_8777: 5m 666s; above, a Green Dragon and a White Dragon kong each made by adding a tile on the
        // sideways one, stacked tight; below, a concealed Red Dragon kong.
        var (tiles, _, melds) = Read(Sample28, 1200);

        Assert.Equal(Tile.ParseMany("5m666s").Order(), Concealed(tiles, melds));
        Assert.Equal(["Kong 5z", "Kong 6z", "Kong 7z"], melds.Select(m => $"{m.Meld.Kind} {m.Meld.First}").Order());
    }

    [Fact]
    public void Winning_tile_turned_at_the_end_of_the_hand_is_not_a_chow()
    {
        // IMG_8794: 567m 345p 55z 57s, the 6s won on laid sideways at the end; a South pung apart. The model
        // also boxes a sliver of the red 5s.
        var (tiles, _, melds) = Read(Sample29, 1200);

        Assert.Equal(Tile.ParseMany("567m345p567s55z").Order(), Concealed(tiles, melds));
        Assert.Equal(["Pung 2z"], melds.Select(m => $"{m.Meld.Kind} {m.Meld.First}").Order());
    }

    [Fact]
    public void Chows_stacked_apart_from_a_short_hand_are_its_melds()
    {
        // IMG_8800 (flowers taken out): 89m 22z; a 123m chow and a 456m chow stacked to the right, the lower one
        // at the hand's level two tiles away.
        var (tiles, _, melds) = Read(Sample30, 1200);

        Assert.Equal(Tile.ParseMany("89m22z").Order(), Concealed(tiles, melds));
        Assert.Equal(["Chow 1m", "Chow 4m"], melds.Select(m => $"{m.Meld.Kind} {m.Meld.First}").Order());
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

    [Fact]
    public void Hand_of_a_pair_with_four_melds_in_a_column()
    {
        // 55p with an exposed 2p pung and chows 789m, 456m and 123m, each with one tile sideways, laid one
        // under another; the pair sits apart to the left. The model misses the 6m in this photo.
        var (tiles, strays, melds) = Read(Sample5);

        Assert.Equal([Meld.Pung(Tile.Parse("2p")), Meld.Chow(Tile.Parse("7m")), Meld.Chow(Tile.Parse("1m"))], melds.Select(m => m.Meld));
        Assert.Equal(Tile.ParseMany("45m55p").Order(), Concealed(tiles, melds));
        Assert.Equal(2, strays.Count);
    }

    [Fact]
    public void Phone_held_upright_over_a_heap_longer_than_any_row_of_the_hand()
    {
        // Sample 5's hand shot with the phone upright from above: rows of the heap run longer than the
        // hand's rows of three, but they grow into far more tiles than a hand can have.
        // The model misses the 7m here (and finds the 6m).
        var (tiles, strays, melds) = Read(Sample6);

        Assert.Equal(13, tiles.Count);
        Assert.Equal([Meld.Pung(Tile.Parse("2p")), Meld.Chow(Tile.Parse("4m")), Meld.Chow(Tile.Parse("1m"))], melds.Select(m => m.Meld));
        Assert.Equal(Tile.ParseMany("89m55p").Order(), Concealed(tiles, melds));
        Assert.Equal(35, strays.Count);
    }

    [Fact]
    public void Hand_with_two_exposed_kongs_and_the_winning_tile_set_apart()
    {
        // 33p 999p 68s, winning on 7s set apart, with exposed kongs of 2p and 2m (one tile sideways each).
        var (tiles, strays, melds) = Read(Sample7);

        Assert.Equal([Meld.Kong(Tile.Parse("2p")), Meld.Kong(Tile.Parse("2m"))], melds.Select(m => m.Meld));
        Assert.Equal(Tile.ParseMany("33999p678s").Order(), Concealed(tiles, melds));
        Assert.Equal(37, strays.Count);

        var hand = new WinningHand(Concealed(tiles, melds), melds.Select(m => m.Meld).ToList(), Tile.Parse("7s"), SelfDrawn: false, Wind.East);
        Assert.NotNull(ZungJungScorer.Score(hand, ZungJungSettings.Default).Value);
    }

    [Fact]
    public void Wind_hand_beside_the_discards_laid_in_rows()
    {
        // South, East and North winds (222z 111z 44z, winning on North) with exposed chows 123p and 234s.
        // The discards are laid in neat rows of six above: rows, but far from the hand.
        var (tiles, strays, melds) = Read(Sample8);

        Assert.Equal([Meld.Chow(Tile.Parse("1p")), Meld.Chow(Tile.Parse("2s"))], melds.Select(m => m.Meld));
        Assert.Equal(Tile.ParseMany("11122244z").Order(), Concealed(tiles, melds));
        Assert.Equal(24, strays.Count);

        var hand = new WinningHand(Concealed(tiles, melds), melds.Select(m => m.Meld).ToList(), Tile.Parse("4z"), SelfDrawn: false, Wind.East);
        Assert.NotNull(ZungJungScorer.Score(hand, ZungJungSettings.Default).Value);
    }

    private static readonly Detection[] Sample5 =
    [
        new("8m", 0.863, 935.2, 379.8, 114.5, 119.7),
        new("3m", 0.843, 1139.4, 782.9, 142.3, 164.3),
        new("9m", 0.841, 1049.3, 409.3, 151.7, 86.6),
        new("1m", 0.831, 833.9, 827.4, 139.6, 158.9),
        new("2m", 0.815, 975.4, 832.0, 175.2, 119.7),
        new("2p", 0.806, 1063.4, 216.0, 104.5, 104.8),
        new("2p", 0.779, 817.9, 257.9, 136.7, 78.1),
        new("5p", 0.777, 271.7, 574.5, 128.8, 134.4),
        new("2p", 0.773, 959.6, 216.9, 103.8, 106.3),
        new("5p", 0.71, 454.6, 549.7, 129.6, 134.3),
        new("5m", 0.684, 803.0, 609.7, 163.2, 99.3),
        new("4m", 0.516, 966.8, 577.7, 135.6, 134.8),
        new("8p", 0.464, 30.7, 0, 115.6, 91.5),
        new("2s", 0.46, 148.1, 0, 134.8, 79.5),
        new("7m", 0.387, 824.7, 386.2, 112.6, 122.2),
    ];

    private static readonly Detection[] Sample6 =
    [
        new("9m", 0.87, 763.2, 768.3, 96.8, 61.5),
        new("2p", 0.854, 716.5, 623.0, 68.9, 83.0),
        new("8p", 0.847, 742.4, 25.0, 88.0, 56.1),
        new("2p", 0.844, 783.8, 623.4, 67.7, 83.0),
        new("2p", 0.843, 723.2, 137.6, 87.4, 63.0),
        new("8m", 0.842, 692.6, 746.2, 71.7, 83.8),
        new("4z", 0.806, 887.2, 109.3, 67.3, 69.1),
        new("2p", 0.803, 626.7, 654.4, 88.6, 58.4),
        new("4z", 0.791, 755.7, 74.8, 70.4, 73.4),
        new("3m", 0.791, 792.0, 1013.5, 74.5, 93.6),
        new("7p", 0.768, 601.7, 193.2, 88.6, 60.2),
        new("5p", 0.763, 411.1, 862.8, 71.8, 84.2),
        new("5p", 0.758, 303.3, 870.1, 74.2, 84.9),
        new("1m", 0.752, 620.1, 1030.5, 73.7, 90.9),
        new("8s", 0.737, 820.5, 92.5, 68.0, 78.2),
        new("2s", 0.728, 345.6, 312.6, 95.8, 87.2),
        new("7s", 0.726, 647.1, 40.3, 86.0, 85.4),
        new("2m", 0.726, 694.5, 1039.8, 98.8, 66.9),
        new("3m", 0.71, 811.2, 167.3, 72.0, 72.8),
        new("1p", 0.701, 435.3, 15.7, 83.7, 64.3),
        new("5m", 0.692, 612.4, 899.0, 93.8, 66.2),
        new("2s", 0.666, 166.7, 394.5, 104.5, 103.3),
        new("8p", 0.662, 520.0, 16.9, 88.1, 60.4),
        new("8s", 0.66, 563.1, 295.9, 81.8, 88.0),
        new("8p", 0.646, 559.5, 72.7, 92.1, 59.0),
        new("6m", 0.632, 776.3, 879.8, 75.0, 90.7),
        new("8m", 0.623, 829.9, 29.6, 70.3, 68.5),
        new("8p", 0.604, 1015.8, 122.5, 79.9, 49.9),
        new("8m", 0.602, 70.1, 326.7, 103.5, 95.3),
        new("1m", 0.602, 918.1, 262.7, 67.0, 76.4),
        new("9p", 0.583, 78.0, 395.0, 105.7, 110.0),
        new("1s", 0.578, 840.4, 0, 90.2, 36.7),
        new("6z", 0.548, 1126.4, 85.0, 73.7, 51.7),
        new("7s", 0.535, 730.4, 197.6, 74.2, 79.7),
        new("9s", 0.501, 131.5, 0.9, 95.0, 80.1),
        new("4s", 0.483, 342.8, 10.6, 92.9, 90.8),
        new("7s", 0.462, 986.3, 0.2, 77.2, 25.3),
        new("8m", 0.444, 602.4, 0, 86.1, 56.1),
        new("6s", 0.437, 476.2, 312.4, 96.0, 85.2),
        new("2s", 0.395, 559.2, 126.7, 88.6, 59.2),
        new("2m", 0.392, 791.5, 238.4, 76.7, 79.2),
        new("1p", 0.362, 227.0, 98.4, 86.4, 86.2),
        new("4m", 0.35, 705.8, 882.0, 74.3, 87.3),
        new("5s", 0.342, 1027.5, 172.5, 78.5, 56.9),
        new("4z", 0.339, 1.7, 95.9, 91.3, 88.3),
        new("1z", 0.332, 756.9, 0, 82.7, 28.5),
        new("4m", 0.318, 1123.3, 39.6, 75.3, 45.9),
        new("4z", 0.299, 180.4, 33.4, 93.7, 83.8),
        new("1z", 0.29, 247.0, 154.5, 98.4, 90.2),
        new("4p", 0.235, 466.8, 227.5, 102.3, 93.6),
        new("9p", 0.231, 6.9, 437.3, 100.9, 103.4),
        new("1m", 0.229, 1036.8, 71.1, 88.0, 53.2),
        new("6p", 0.209, 409.7, 264.1, 81.2, 86.8),
        new("3p", 0.205, 386.8, 65.5, 83.9, 85.4),
        new("4s", 0.204, 64.4, 256.1, 101.0, 105.8),
        new("5s", 0.193, 503.6, 169.5, 100.2, 78.1),
        new("6z", 0.189, 314.9, 99.0, 87.4, 80.9),
        new("3s", 0.162, 315.1, 248.6, 93.2, 83.7),
        new("3p", 0.16, 0, 365.1, 90.6, 106.7),
        new("6m", 0.156, 1134.2, 218.4, 64.9, 52.8),
        new("2p", 0.151, 884.9, 180.6, 73.7, 77.5),
    ];

    private static readonly Detection[] Sample7 =
    [
        new("8s", 0.89, 546.8, 595.3, 84.2, 84.7),
        new("7s", 0.886, 665.2, 589.9, 81.9, 83.4),
        new("9p", 0.867, 378.7, 596.5, 88.8, 89.9),
        new("2p", 0.861, 948.5, 560.6, 84.9, 82.1),
        new("6s", 0.849, 463.7, 597.7, 86.8, 85.9),
        new("2m", 0.849, 1241.9, 544.6, 93.9, 83.6),
        new("2m", 0.848, 1316.5, 544.5, 93.5, 82.4),
        new("9p", 0.848, 291.9, 601.4, 91.9, 92.4),
        new("9p", 0.846, 205.4, 602.0, 94.7, 91.8),
        new("8m", 0.828, 558.9, 273.5, 74.0, 62.9),
        new("3s", 0.824, 898.2, 254.0, 73.8, 55.7),
        new("2p", 0.823, 1026.6, 559.0, 83.1, 81.9),
        new("2p", 0.823, 1099.5, 555.9, 87.1, 83.4),
        new("2s", 0.822, 780.9, 292.5, 73.3, 66.3),
        new("3p", 0.817, 123.0, 604.2, 94.0, 92.5),
        new("8m", 0.813, 1173.4, 195.6, 78.8, 47.4),
        new("2s", 0.805, 620.6, 246.4, 68.2, 65.4),
        new("3p", 0.801, 29.7, 608.5, 104.5, 93.5),
        new("2s", 0.785, 685.5, 298.1, 91.0, 42.6),
        new("6p", 0.781, 843.4, 277.1, 67.7, 68.5),
        new("2m", 0.762, 1390.2, 543.4, 91.2, 82.7),
        new("4s", 0.739, 548.4, 218.7, 68.5, 57.8),
        new("2p", 0.737, 847.0, 585.2, 106.3, 60.0),
        new("2m", 0.723, 1462.3, 537.0, 105.4, 57.4),
        new("7z", 0.714, 551.3, 178.3, 82.6, 42.3),
        new("7p", 0.706, 969.7, 248.9, 78.8, 50.4),
        new("1p", 0.706, 569.0, 105.1, 75.3, 42.5),
        new("1m", 0.691, 1185.1, 148.4, 61.8, 52.5),
        new("2z", 0.662, 552.4, 142.7, 80.9, 38.0),
        new("7p", 0.649, 942.9, 204.9, 75.5, 50.7),
        new("2z", 0.585, 673.2, 111.7, 63.3, 54.6),
        new("1p", 0.573, 87.9, 79.7, 81.1, 44.2),
        new("9s", 0.559, 0, 254.9, 55.6, 46.6),
        new("3z", 0.55, 440.3, 111.3, 99.8, 54.1),
        new("8m", 0.542, 1085.6, 88.5, 61.1, 52.5),
        new("1z", 0.542, 643.4, 162.5, 83.5, 48.6),
        new("6s", 0.504, 0, 212.5, 71.5, 47.9),
        new("4z", 0.504, 1164.6, 101.7, 56.1, 48.5),
        new("3s", 0.494, 666.5, 206.3, 77.3, 55.7),
        new("7p", 0.482, 463.4, 196.4, 84.6, 52.7),
        new("4p", 0.469, 1133.4, 150.8, 59.5, 52.7),
        new("1p", 0.454, 362.7, 112.0, 79.5, 61.1),
        new("4p", 0.435, 1.6, 97.0, 80.8, 46.1),
        new("3s", 0.406, 809.8, 237.8, 81.2, 51.3),
        new("7p", 0.406, 0, 133.3, 82.7, 44.6),
        new("1z", 0.404, 344.0, 68.5, 86.6, 49.5),
        new("4s", 0.389, 736.2, 197.8, 69.8, 61.7),
        new("4z", 0.38, 981.2, 138.8, 67.1, 49.6),
        new("7m", 0.345, 369.6, 220.9, 101.7, 57.3),
        new("1p", 0.341, 756.5, 28.7, 63.7, 38.5),
        new("4p", 0.304, 429.0, 152.0, 76.2, 66.6),
        new("5z", 0.3, 280.4, 37.0, 78.0, 52.2),
        new("1p", 0.287, 101.1, 6.4, 80.7, 40.3),
        new("5z", 0.267, 291.6, 58.9, 67.6, 42.5),
        new("6p", 0.262, 95.7, 40.5, 86.2, 42.7),
        new("2z", 0.251, 772.0, 113.8, 72.7, 40.3),
        new("1p", 0.234, 449.4, 0, 96.1, 37.6),
        new("6m", 0.232, 1108.2, 200.5, 69.0, 57.9),
        new("8p", 0.225, 880.4, 82.6, 70.8, 33.4),
        new("1z", 0.215, 562.1, 69.2, 76.3, 42.4),
        new("7z", 0.198, 554.2, 29.0, 66.7, 45.1),
        new("6z", 0.197, 13.9, 30.0, 84.0, 40.2),
        new("8m", 0.191, 441.7, 37.3, 105.9, 56.3),
        new("7z", 0.189, 418.1, 77.2, 95.3, 38.7),
    ];

    private static readonly Detection[] Sample8 =
    [
        new("1z", 0.91, 657.3, 664.8, 73.7, 86.3),
        new("1z", 0.908, 507.6, 670.4, 73.8, 85.4),
        new("1z", 0.903, 582.8, 671.2, 72.2, 85.4),
        new("2z", 0.871, 433.4, 671.2, 71.6, 83.4),
        new("2z", 0.863, 281.5, 668.8, 75.9, 85.1),
        new("4z", 0.861, 733.7, 666.4, 71.9, 82.6),
        new("2z", 0.844, 356.1, 667.0, 77.0, 86.0),
        new("2p", 0.795, 1081.1, 524.0, 76.0, 85.2),
        new("3z", 0.765, 371.0, 54.7, 83.0, 61.4),
        new("4z", 0.755, 841.1, 661.1, 76.0, 86.1),
        new("4p", 0.728, 868.4, 355.4, 67.8, 73.1),
        new("8m", 0.717, 1018.3, 112.8, 92.0, 68.9),
        new("9p", 0.709, 530.8, 452.4, 72.1, 79.7),
        new("1p", 0.702, 451.3, 30.1, 81.5, 58.2),
        new("7s", 0.694, 1113.0, 31.0, 62.6, 63.6),
        new("7z", 0.677, 443.5, 76.9, 87.7, 60.0),
        new("2p", 0.634, 980.1, 51.8, 84.2, 66.9),
        new("7p", 0.614, 279.4, 102.0, 91.4, 63.1),
        new("4s", 0.611, 522.4, 34.8, 73.8, 70.0),
        new("9m", 0.602, 1066.2, 69.6, 86.7, 70.1),
        new("2s", 0.592, 668.4, 283.0, 71.4, 78.2),
        new("8p", 0.539, 1286.7, 66.7, 81.4, 52.6),
        new("9p", 0.536, 601.7, 287.6, 65.9, 77.9),
        new("2s", 0.478, 1105.3, 657.6, 80.0, 95.2),
        new("8s", 0.454, 905.0, 15.2, 82.7, 70.7),
        new("6p", 0.441, 15.1, 0, 91.0, 44.3),
        new("1p", 0.431, 988.8, 554.2, 97.2, 65.5),
        new("4z", 0.42, 235.8, 11.6, 104.4, 70.4),
        new("3s", 0.405, 197.5, 121.1, 86.8, 63.1),
        new("2s", 0.374, 631.8, 75.5, 88.2, 67.3),
        new("2m", 0.374, 803.1, 358.3, 67.9, 71.0),
        new("6z", 0.357, 1385.0, 35.6, 89.1, 59.0),
        new("9p", 0.356, 536.1, 296.9, 68.8, 74.4),
        new("3s", 0.351, 1180.1, 655.2, 82.0, 94.2),
        new("2p", 0.343, 600.7, 365.7, 66.5, 75.5),
        new("5p", 0.307, 688.0, 115.1, 88.2, 80.3),
        new("7s", 0.267, 0, 243.2, 42.9, 64.3),
        new("1p", 0.261, 195.9, 73.6, 89.1, 61.2),
        new("6m", 0.252, 256.4, 157.5, 90.9, 60.8),
        new("8m", 0.245, 979.1, 4.8, 83.9, 65.5),
        new("2p", 0.219, 827.9, 35.8, 81.6, 69.1),
        new("4s", 0.184, 1010.3, 698.0, 101.4, 68.2),
        new("9p", 0.164, 590.4, 111.5, 94.4, 85.4),
        new("9m", 0.164, 770.3, 88.1, 85.8, 63.4),
        new("3p", 0.157, 1149.6, 522.2, 80.4, 86.0),
        new("4m", 0.155, 1380.9, 3.1, 85.1, 45.8),
    ];

    [Fact]
    public void Dim_hand_under_a_block_of_discards_with_an_added_kong()
    {
        // 999s 345m 234s and a White Dragon pair, with a 9m kong made by adding a tile on top of the
        // sideways tile of a pung. Three rows of discards sit just above the hand: rows of six and seven
        // are not melds stacked against it. The model doesn't see the plain White Dragons in this set.
        var (tiles, strays, melds) = Read(Sample9);

        Assert.Equal(Meld.Kong(Tile.Parse("9m")), Assert.Single(melds).Meld);
        Assert.Equal(Tile.ParseMany("999s345m234s").Order(), Concealed(tiles, melds));
        Assert.Equal(32, strays.Count);
    }

    private static readonly Detection[] Sample9 =
    [
        new("4m", 0.888, 465.2, 705.2, 111.7, 127.3),
        new("9m", 0.875, 1356.5, 667.0, 127.9, 134.3),
        new("2z", 0.862, 794.8, 484.3, 106.0, 107.9),
        new("8m", 0.862, 703.4, 493.4, 102.6, 105.8),
        new("9m", 0.861, 1450.4, 653.7, 125.3, 132.7),
        new("1z", 0.853, 946.3, 367.0, 102.1, 101.5),
        new("2s", 0.851, 670.1, 704.3, 109.4, 129.9),
        new("1z", 0.847, 885.6, 477.7, 107.9, 106.2),
        new("3s", 0.845, 765.4, 702.0, 118.3, 137.1),
        new("9p", 0.843, 593.6, 397.4, 104.5, 109.3),
        new("2z", 0.838, 612.1, 501.6, 100.5, 110.1),
        new("4s", 0.834, 869.1, 691.4, 116.3, 129.9),
        new("9s", 0.831, 37.7, 736.3, 124.3, 133.0),
        new("9m", 0.829, 1238.2, 734.9, 155.4, 111.2),
        new("9p", 0.827, 846.6, 285.9, 100.0, 96.0),
        new("4z", 0.826, 1156.0, 450.6, 106.2, 109.1),
        new("1p", 0.826, 677.5, 297.3, 93.4, 95.1),
        new("9s", 0.825, 139.1, 729.9, 130.3, 133.7),
        new("3m", 0.823, 358.2, 710.6, 117.7, 128.3),
        new("9s", 0.823, 252.9, 717.3, 119.8, 131.4),
        new("2s", 0.822, 930.6, 275.1, 96.6, 96.1),
        new("1z", 0.82, 1401.9, 67.4, 93.0, 85.0),
        new("7z", 0.82, 761.5, 281.9, 92.8, 99.1),
        new("9p", 0.816, 1059.2, 448.7, 114.4, 115.6),
        new("5m", 0.805, 570.2, 707.1, 109.4, 125.9),
        new("9m", 0.793, 994.6, 90.7, 115.5, 83.9),
        new("3p", 0.761, 684.2, 393.0, 100.6, 102.5),
        new("2p", 0.76, 773.1, 382.8, 96.1, 104.4),
        new("2m", 0.751, 1028.9, 355.0, 102.6, 99.8),
        new("5p", 0.751, 1009.1, 265.1, 99.8, 95.5),
        new("7p", 0.699, 368.2, 45.3, 117.2, 92.3),
        new("1p", 0.687, 1038.5, 37.5, 98.0, 82.5),
        new("4s", 0.666, 1418.6, 140.9, 98.6, 90.9),
        new("2m", 0.664, 1191.4, 73.6, 95.5, 88.6),
        new("9p", 0.64, 697.0, 0, 84.6, 75.7),
        new("9m", 0.636, 1210.2, 646.9, 153.8, 105.2),
        new("3p", 0.608, 511.3, 57.8, 116.1, 95.7),
        new("9m", 0.55, 454.0, 7.6, 112.7, 90.6),
        new("9m", 0.512, 838.3, 0, 107.4, 74.7),
        new("1z", 0.447, 1299.5, 44.0, 94.3, 70.8),
        new("2s", 0.441, 1107.5, 63.9, 97.3, 88.6),
        new("4p", 0.439, 1255.0, 98.1, 106.6, 95.0),
        new("2m", 0.419, 944.4, 14.2, 105.5, 77.4),
        new("2z", 0.405, 579.1, 13.5, 103.2, 80.7),
        new("1m", 0.3, 977.5, 469.2, 105.2, 108.1),
        new("1z", 0.247, 555.3, 0, 83.1, 33.0),
        new("5z", 0.194, 591.7, 304.3, 95.0, 97.9),
        new("4p", 0.178, 1090.4, 1.2, 111.2, 76.7),
        new("6m", 0.167, 0, 91.3, 103.2, 77.4),
        new("1m", 0.161, 859.6, 379.7, 102.9, 99.2),
    ];

    [Fact]
    public void White_dragon_pung_set_in_line_with_the_hand()
    {
        // East pung, 33p, 23m winning on 1m set apart, an exposed 678s chow (6s sideways) and an exposed
        // White Dragon pung (plain faces, the first sideways) at the end of the row. Read with both
        // passes of the detector (640 and 960 pixels).
        var (tiles, _, melds) = Read(Sample11);

        Assert.Equal([Meld.Chow(Tile.Parse("6s")), Meld.Pung(Tile.Parse("5z"))], melds.Select(m => m.Meld));
        Assert.Equal(Tile.ParseMany("111z33p123m").Order(), Concealed(tiles, melds));

        var hand = new WinningHand(Concealed(tiles, melds), melds.Select(m => m.Meld).ToList(), Tile.Parse("1m"), SelfDrawn: false, Wind.East);
        Assert.NotNull(ZungJungScorer.Score(hand, ZungJungSettings.Default).Value);
    }

    [Fact]
    public void White_dragon_pung_set_further_off_is_missed_by_the_model_alone()
    {
        // The same hand with the White Dragon pung set back above the chow: blank faces seen at a slant,
        // which the model doesn't find at all (one pass, without the detector's White Dragon finder).
        var (tiles, _, melds) = Read(Sample10);

        Assert.Equal(Meld.Chow(Tile.Parse("6s")), Assert.Single(melds).Meld);
        Assert.Equal(Tile.ParseMany("111z33p123m").Order(), Concealed(tiles, melds));
    }

    [Fact]
    public void White_dragon_pung_set_further_off_is_found_by_its_blank_faces()
    {
        // Sample 10 read as the app does: both passes and the White Dragon finder, whose boxes keep each
        // face's shape, so the claimed tile lying sideways makes the pung a declared one.
        var (tiles, _, melds) = Read(Sample10Found);

        Assert.Equal([Meld.Pung(Tile.Parse("5z")), Meld.Chow(Tile.Parse("6s"))], melds.Select(m => m.Meld));
        Assert.Equal(Tile.ParseMany("111z33p123m").Order(), Concealed(tiles, melds));
    }

    [Fact]
    public void Three_of_a_kind_in_a_row_of_their_own_are_a_declared_pung()
    {
        // The finder's boxes as they were, all a tile wide: no tile looks sideways. Three White Dragons
        // alone above the hand's row are still the declared pung, not concealed tiles.
        var (tiles, _, melds) = Read(Sample10Narrow);

        Assert.Equal([Meld.Chow(Tile.Parse("6s")), Meld.Pung(Tile.Parse("5z"))], melds.Select(m => m.Meld));
        Assert.Equal(Tile.ParseMany("111z33p123m").Order(), Concealed(tiles, melds));
    }

    [Fact]
    public void White_dragon_kongs_declared_or_concealed()
    {
        // Made from samples 10 and 14: a fourth White Dragon set beside the pung (an exposed kong); one
        // laid sideways on the turned tile (a kong added to the pung); and the two 9m faces of a concealed
        // kong painted blank, between its face-down ends. Not real hands (too many White Dragons in the
        // last), but read as the app reads a photo.
        var (exposedTiles, _, exposed) = Read(WhiteKongExposed);
        Assert.Equal([Meld.Kong(Tile.Parse("5z")), Meld.Chow(Tile.Parse("6s"))], exposed.Select(m => m.Meld));
        Assert.Equal(Tile.ParseMany("111z33p123m").Order(), Concealed(exposedTiles, exposed));

        var (_, _, added) = Read(WhiteKongAdded);
        Assert.Equal([Meld.Kong(Tile.Parse("5z")), Meld.Chow(Tile.Parse("6s"))], added.Select(m => m.Meld));

        var (concealedTiles, _, concealed) = Read(WhiteKongConcealed);
        Assert.Contains(Meld.Kong(Tile.Parse("5z")) with { Concealed = true }, concealed.Select(m => m.Meld));
        Assert.Contains(Meld.Pung(Tile.Parse("5z")), concealed.Select(m => m.Meld));
        Assert.Equal(Tile.ParseMany("11m999p").Order(), Concealed(concealedTiles, concealed));
    }

    private static readonly Detection[] Sample10Found =
    [
        new("1z", 0.883, 67.6, 803.6, 125.8, 113.7),
        new("1z", 0.88, 171.9, 802.5, 116.1, 111.3),
        new("1p", 0.874, 883.3, 276.4, 68.5, 58.2),
        new("7s", 0.872, 1092.3, 767.8, 108.2, 94.2),
        new("2m", 0.861, 672.2, 788.7, 99.3, 102.6),
        new("2z", 0.854, 757.8, 269.2, 65.7, 53.0),
        new("2s", 0.852, 817.8, 268.2, 66.7, 55.2),
        new("3m", 0.851, 579.7, 785.0, 97.9, 98.0),
        new("3s", 0.843, 709.2, 325.1, 71.0, 61.8),
        new("1m", 0.829, 792.8, 783.3, 100.5, 104.6),
        new("1z", 0.829, 278.1, 800.4, 107.2, 109.2),
        new("8s", 0.824, 1182.8, 772.8, 109.5, 101.3),
        new("3p", 0.812, 480.3, 792.2, 99.0, 101.0),
        new("2s", 0.81, 565.3, 196.4, 63.9, 49.5),
        new("3m", 0.801, 693.1, 270.1, 65.9, 52.3),
        new("2z", 0.798, 775.1, 321.0, 68.3, 56.3),
        new("3p", 0.796, 381.3, 793.1, 101.7, 108.2),
        new("6p", 0.772, 327.6, 56.2, 78.7, 39.1),
        new("7z", 0.767, 567.4, 274.6, 67.3, 54.8),
        new("4s", 0.762, 1144.4, 235.6, 81.1, 60.1),
        new("7p", 0.711, 642.0, 321.1, 70.7, 59.1),
        new("1p", 0.676, 510.2, 70.2, 70.0, 52.8),
        new("1p", 0.657, 655.8, 177.5, 81.0, 50.3),
        new("6s", 0.617, 971.0, 797.6, 150.8, 76.2),
        new("8m", 0.608, 628.5, 205.8, 90.7, 55.3),
        new("9m", 0.597, 588.0, 147.6, 81.0, 42.5),
        new("6s", 0.587, 532.0, 91.9, 80.7, 53.0),
        new("9m", 0.582, 1049.9, 219.6, 90.2, 63.9),
        new("9s", 0.561, 1209.4, 289.1, 92.6, 60.4),
        new("5p", 0.548, 1434.7, 298.9, 80.9, 71.5),
        new("2m", 0.5, 534.2, 150.3, 59.7, 49.8),
        new("8m", 0.461, 468.7, 123.7, 74.8, 52.8),
        new("2s", 0.45, 670.5, 20.1, 62.8, 49.7),
        new("5z", 0.45, 1509.9, -8.3, 102.2, 70.6),
        new("5z", 0.45, 1080.9, 614.7, 106.2, 91.6),
        new("5z", 0.45, 1001.9, 618.7, 106.2, 90.6),
        new("5z", 0.45, 897.9, 637.7, 128.2, 72.6),
        new("4z", 0.42, 325.0, 27.8, 71.6, 37.1),
        new("1z", 0.416, 808.6, 22.2, 57.2, 51.0),
        new("2z", 0.413, 1162.5, 195.4, 69.8, 54.2),
        new("2z", 0.404, 114.9, 37.9, 76.2, 35.2),
        new("7z", 0.397, 34.0, 173.7, 98.5, 50.9),
        new("9m", 0.385, 1012.3, 265.3, 86.2, 65.9),
        new("6m", 0.345, 630.6, 271.1, 65.8, 51.2),
        new("1s", 0.329, 200.1, 0, 72.3, 27.2),
        new("4s", 0.31, 427.3, 24.6, 66.8, 46.9),
        new("1z", 0.298, 1213.3, 215.1, 61.3, 56.7),
        new("2s", 0.292, 708.0, 32.6, 64.7, 49.6),
        new("2p", 0.292, 856.4, 179.3, 87.2, 66.0),
        new("9s", 0.273, 133.6, 167.8, 97.5, 48.3),
        new("3s", 0.253, 882.0, 59.1, 58.6, 52.5),
        new("2z", 0.224, 883.8, 229.3, 82.5, 54.8),
        new("7m", 0.221, 1341.6, 313.7, 85.7, 63.8),
        new("8s", 0.215, 80.4, 65.5, 91.6, 51.0),
        new("4s", 0.176, 547.0, 14.8, 68.5, 49.2),
        new("7p", 0.176, 136.8, 103.5, 90.7, 52.6),
        new("8m", 0.173, 408.3, 70.8, 75.2, 49.7),
        new("9s", 0.169, 1262.0, 196.5, 79.7, 56.2),
    ];

    private static readonly Detection[] Sample10Narrow =
    [
        new("1z", 0.883, 67.6, 803.6, 125.8, 113.7),
        new("1z", 0.88, 171.9, 802.5, 116.1, 111.3),
        new("1p", 0.874, 883.3, 276.4, 68.5, 58.2),
        new("7s", 0.872, 1092.3, 767.8, 108.2, 94.2),
        new("2m", 0.861, 672.2, 788.7, 99.3, 102.6),
        new("2z", 0.854, 757.8, 269.2, 65.7, 53.0),
        new("2s", 0.852, 817.8, 268.2, 66.7, 55.2),
        new("3m", 0.851, 579.7, 785.0, 97.9, 98.0),
        new("3s", 0.843, 709.2, 325.1, 71.0, 61.8),
        new("1m", 0.829, 792.8, 783.3, 100.5, 104.6),
        new("1z", 0.829, 278.1, 800.4, 107.2, 109.2),
        new("8s", 0.824, 1182.8, 772.8, 109.5, 101.3),
        new("3p", 0.812, 480.3, 792.2, 99.0, 101.0),
        new("2s", 0.81, 565.3, 196.4, 63.9, 49.5),
        new("3m", 0.801, 693.1, 270.1, 65.9, 52.3),
        new("2z", 0.798, 775.1, 321.0, 68.3, 56.3),
        new("3p", 0.796, 381.3, 793.1, 101.7, 108.2),
        new("6p", 0.772, 327.6, 56.2, 78.7, 39.1),
        new("7z", 0.767, 567.4, 274.6, 67.3, 54.8),
        new("4s", 0.762, 1144.4, 235.6, 81.1, 60.1),
        new("7p", 0.711, 642.0, 321.1, 70.7, 59.1),
        new("1p", 0.676, 510.2, 70.2, 70.0, 52.8),
        new("1p", 0.657, 655.8, 177.5, 81.0, 50.3),
        new("6s", 0.617, 971.0, 797.6, 150.8, 76.2),
        new("8m", 0.608, 628.5, 205.8, 90.7, 55.3),
        new("9m", 0.597, 588.0, 147.6, 81.0, 42.5),
        new("6s", 0.587, 532.0, 91.9, 80.7, 53.0),
        new("9m", 0.582, 1049.9, 219.6, 90.2, 63.9),
        new("9s", 0.561, 1209.4, 289.1, 92.6, 60.4),
        new("5p", 0.548, 1434.7, 298.9, 80.9, 71.5),
        new("2m", 0.5, 534.2, 150.3, 59.7, 49.8),
        new("8m", 0.461, 468.7, 123.7, 74.8, 52.8),
        new("2s", 0.45, 670.5, 20.1, 62.8, 49.7),
        new("5z", 0.45, 1509.9, -8.3, 102.2, 70.6),
        new("5z", 0.45, 1080.9, 614.7, 104.9, 91.6),
        new("5z", 0.45, 1001.9, 618.7, 104.9, 90.6),
        new("5z", 0.45, 897.9, 637.7, 104.9, 72.6),
        new("4z", 0.42, 325.0, 27.8, 71.6, 37.1),
        new("1z", 0.416, 808.6, 22.2, 57.2, 51.0),
        new("2z", 0.413, 1162.5, 195.4, 69.8, 54.2),
        new("2z", 0.404, 114.9, 37.9, 76.2, 35.2),
        new("7z", 0.397, 34.0, 173.7, 98.5, 50.9),
        new("9m", 0.385, 1012.3, 265.3, 86.2, 65.9),
        new("6m", 0.345, 630.6, 271.1, 65.8, 51.2),
        new("1s", 0.329, 200.1, 0, 72.3, 27.2),
        new("4s", 0.31, 427.3, 24.6, 66.8, 46.9),
        new("1z", 0.298, 1213.3, 215.1, 61.3, 56.7),
        new("2s", 0.292, 708.0, 32.6, 64.7, 49.6),
        new("2p", 0.292, 856.4, 179.3, 87.2, 66.0),
        new("9s", 0.273, 133.6, 167.8, 97.5, 48.3),
        new("3s", 0.253, 882.0, 59.1, 58.6, 52.5),
        new("2z", 0.224, 883.8, 229.3, 82.5, 54.8),
        new("7m", 0.221, 1341.6, 313.7, 85.7, 63.8),
        new("8s", 0.215, 80.4, 65.5, 91.6, 51.0),
        new("4s", 0.176, 547.0, 14.8, 68.5, 49.2),
        new("7p", 0.176, 136.8, 103.5, 90.7, 52.6),
        new("8m", 0.173, 408.3, 70.8, 75.2, 49.7),
        new("9s", 0.169, 1262.0, 196.5, 79.7, 56.2),
    ];

    private static readonly Detection[] WhiteKongExposed =
    [
        new("1z", 0.883, 67.7, 803.7, 125.7, 113.5),
        new("1z", 0.88, 171.8, 802.5, 116.2, 111.3),
        new("1p", 0.874, 883.3, 276.5, 68.4, 57.9),
        new("7s", 0.874, 1092.3, 767.9, 108.1, 94.0),
        new("2m", 0.86, 672.2, 788.7, 99.4, 102.5),
        new("2z", 0.855, 757.9, 269.3, 65.6, 52.8),
        new("2s", 0.853, 817.8, 268.2, 66.8, 55.2),
        new("3m", 0.852, 579.7, 785.0, 97.8, 97.8),
        new("3s", 0.843, 709.2, 325.2, 71.0, 61.8),
        new("1z", 0.832, 278.2, 800.5, 107.1, 109.0),
        new("1m", 0.829, 792.8, 783.5, 100.5, 104.3),
        new("8s", 0.826, 1182.2, 773.4, 110.0, 100.4),
        new("3p", 0.813, 480.3, 792.3, 99.0, 100.9),
        new("2s", 0.81, 565.2, 196.4, 63.9, 49.6),
        new("3m", 0.803, 692.6, 270.3, 65.8, 52.1),
        new("2z", 0.799, 775.1, 321.0, 68.4, 56.3),
        new("3p", 0.797, 381.4, 793.2, 101.6, 108.0),
        new("6p", 0.772, 327.6, 56.2, 78.7, 39.2),
        new("7z", 0.768, 567.4, 274.6, 67.4, 54.8),
        new("4s", 0.761, 1144.3, 235.6, 81.3, 60.0),
        new("7p", 0.717, 641.9, 321.2, 70.7, 59.0),
        new("1p", 0.679, 510.2, 70.4, 70.0, 52.5),
        new("1p", 0.664, 655.8, 177.8, 81.0, 49.8),
        new("6s", 0.653, 971.0, 797.7, 150.7, 76.1),
        new("8m", 0.611, 628.5, 205.8, 90.7, 55.3),
        new("9m", 0.59, 588.0, 147.6, 81.0, 42.5),
        new("9m", 0.587, 1049.8, 219.7, 90.2, 63.8),
        new("6s", 0.583, 532.0, 91.9, 80.7, 53.0),
        new("9s", 0.567, 1209.5, 289.5, 92.5, 59.8),
        new("5p", 0.555, 1434.6, 299.0, 80.9, 71.3),
        new("2m", 0.505, 534.2, 150.6, 59.6, 49.5),
        new("8m", 0.457, 468.7, 123.7, 74.9, 52.9),
        new("5z", 0.45, 1509.9, -8.4, 102.2, 70.9),
        new("5z", 0.45, 1080.9, 614.6, 106.2, 91.9),
        new("5z", 0.45, 1178.9, 614.6, 101.2, 91.9),
        new("5z", 0.45, 1001.9, 618.6, 106.2, 90.9),
        new("5z", 0.45, 897.9, 637.6, 128.2, 72.9),
        new("2s", 0.447, 670.5, 20.3, 62.6, 49.5),
        new("1z", 0.432, 808.6, 22.3, 57.1, 50.7),
        new("4z", 0.422, 325.0, 27.8, 71.5, 37.1),
        new("2z", 0.415, 1162.5, 195.6, 69.8, 53.8),
        new("2z", 0.403, 114.9, 37.9, 76.3, 35.2),
        new("7z", 0.396, 33.9, 173.7, 98.5, 50.9),
        new("9m", 0.395, 1012.2, 265.2, 86.3, 65.8),
        new("1s", 0.343, 200.1, 0, 72.4, 27.1),
        new("6m", 0.333, 630.6, 271.1, 65.9, 51.2),
        new("4s", 0.308, 427.2, 24.6, 67.0, 46.8),
        new("2p", 0.304, 856.3, 179.3, 87.3, 66.0),
        new("1z", 0.3, 1213.2, 215.2, 61.4, 56.6),
        new("2s", 0.279, 708.0, 32.6, 64.7, 49.4),
        new("9s", 0.263, 133.6, 167.8, 97.5, 48.3),
        new("3s", 0.258, 882.0, 59.2, 58.6, 52.3),
        new("7m", 0.253, 1341.7, 314.3, 85.7, 62.9),
        new("2z", 0.24, 883.8, 229.3, 82.6, 54.8),
        new("8s", 0.218, 80.4, 65.7, 91.7, 50.6),
        new("4s", 0.178, 546.2, 16.1, 70.0, 48.2),
        new("7p", 0.174, 136.8, 103.6, 90.6, 52.5),
        new("9s", 0.169, 1262.0, 196.5, 79.7, 56.0),
        new("8m", 0.165, 408.3, 70.8, 75.3, 49.7),
    ];

    private static readonly Detection[] WhiteKongAdded =
    [
        new("1z", 0.883, 67.7, 803.5, 125.8, 113.9),
        new("1z", 0.879, 171.8, 802.4, 116.2, 111.4),
        new("7s", 0.873, 1092.4, 767.9, 107.8, 93.7),
        new("1p", 0.873, 883.2, 276.2, 68.6, 58.8),
        new("2m", 0.862, 672.0, 788.6, 99.5, 102.7),
        new("2s", 0.853, 817.9, 268.1, 66.7, 55.3),
        new("2z", 0.852, 757.8, 269.1, 65.7, 53.2),
        new("3m", 0.85, 579.6, 784.9, 98.1, 98.1),
        new("3s", 0.842, 709.2, 325.1, 71.0, 61.9),
        new("1m", 0.834, 792.7, 783.2, 100.5, 104.6),
        new("1z", 0.829, 278.2, 800.4, 107.2, 109.1),
        new("8s", 0.823, 1183.2, 772.9, 108.8, 100.7),
        new("3p", 0.811, 480.3, 792.1, 99.1, 101.2),
        new("2s", 0.809, 565.2, 196.4, 64.0, 49.7),
        new("3m", 0.795, 693.1, 270.1, 66.0, 52.4),
        new("3p", 0.794, 381.3, 793.0, 101.7, 108.3),
        new("2z", 0.792, 775.2, 321.0, 68.2, 56.3),
        new("6p", 0.771, 327.6, 56.1, 78.8, 39.3),
        new("7z", 0.764, 567.3, 274.5, 67.5, 55.0),
        new("4s", 0.76, 1144.3, 235.5, 81.2, 60.3),
        new("7p", 0.709, 642.0, 321.0, 70.6, 59.3),
        new("1p", 0.668, 510.2, 70.1, 69.9, 53.1),
        new("1p", 0.643, 655.7, 177.1, 80.9, 50.9),
        new("6s", 0.626, 971.0, 797.6, 150.9, 76.2),
        new("8m", 0.599, 628.5, 205.7, 90.8, 55.6),
        new("9m", 0.588, 1049.8, 219.6, 90.3, 64.2),
        new("6s", 0.584, 532.0, 91.7, 80.7, 53.3),
        new("9m", 0.578, 588.0, 147.5, 81.1, 42.7),
        new("9s", 0.576, 1209.5, 288.9, 92.4, 60.7),
        new("5p", 0.555, 1434.7, 298.9, 80.8, 71.6),
        new("2m", 0.49, 534.1, 150.2, 59.8, 50.1),
        new("2z", 0.452, 1162.6, 195.4, 69.5, 54.2),
        new("8m", 0.452, 468.7, 123.6, 74.9, 53.0),
        new("5z", 0.45, 1509.9, -8.3, 102.2, 70.7),
        new("5z", 0.45, 897.9, 577.7, 114.2, 69.7),
        new("5z", 0.45, 1080.9, 614.7, 106.2, 91.7),
        new("5z", 0.45, 1001.9, 618.7, 106.2, 90.7),
        new("5z", 0.45, 904.9, 657.7, 121.2, 52.7),
        new("2s", 0.446, 670.5, 20.2, 62.8, 49.7),
        new("4z", 0.416, 325.0, 27.7, 71.6, 37.3),
        new("1z", 0.412, 808.5, 22.0, 57.5, 51.3),
        new("9m", 0.4, 1012.2, 265.1, 86.3, 66.0),
        new("2z", 0.398, 115.0, 37.9, 76.3, 35.3),
        new("7z", 0.394, 34.0, 173.7, 98.4, 51.0),
        new("6m", 0.347, 630.6, 271.0, 65.9, 51.3),
        new("1s", 0.328, 200.1, 0, 72.3, 27.2),
        new("4s", 0.306, 427.2, 24.5, 67.0, 47.0),
        new("1z", 0.297, 1213.2, 215.1, 61.5, 56.8),
        new("2p", 0.292, 856.3, 179.0, 87.4, 66.4),
        new("2s", 0.281, 708.0, 32.6, 64.8, 49.6),
        new("9s", 0.271, 133.6, 167.8, 97.4, 48.3),
        new("3s", 0.251, 882.0, 59.1, 58.6, 52.5),
        new("2z", 0.225, 883.7, 229.0, 82.7, 55.3),
        new("8s", 0.214, 80.5, 65.4, 91.6, 51.1),
        new("7m", 0.204, 1341.6, 313.6, 85.7, 64.1),
        new("4s", 0.177, 546.2, 16.1, 70.0, 48.3),
        new("7p", 0.173, 136.9, 103.5, 90.6, 52.7),
        new("9s", 0.171, 1262.0, 196.5, 79.7, 56.2),
        new("8m", 0.167, 408.2, 70.7, 75.4, 49.9),
    ];

    private static readonly Detection[] WhiteKongConcealed =
    [
        new("1z", 0.884, 662.0, 560.5, 77.7, 68.6),
        new("9p", 0.848, 285.8, 573.0, 97.7, 79.8),
        new("1z", 0.841, 738.9, 555.4, 75.1, 63.6),
        new("9p", 0.835, 203.3, 577.6, 92.2, 80.1),
        new("1p", 0.821, 558.2, 286.1, 70.3, 54.7),
        new("5z", 0.82, 1390.9, 526.0, 90.5, 65.4),
        new("3s", 0.816, 623.2, 212.2, 61.6, 54.2),
        new("1p", 0.809, 496.9, 298.6, 73.3, 61.6),
        new("2s", 0.801, 774.0, 115.1, 75.6, 50.6),
        new("9p", 0.801, 119.8, 581.8, 97.7, 83.2),
        new("5z", 0.788, 1452.3, 522.4, 97.7, 66.7),
        new("1m", 0.763, 40.0, 582.0, 96.8, 80.8),
        new("6p", 0.751, 559.7, 234.1, 65.0, 54.1),
        new("1p", 0.742, 414.9, 325.6, 97.6, 57.3),
        new("3s", 0.741, 697.5, 234.0, 92.8, 49.9),
        new("5z", 0.734, 1071.8, 538.9, 91.4, 65.0),
        new("5z", 0.724, 1009.6, 541.1, 76.7, 68.8),
        new("9s", 0.709, 482.1, 249.6, 73.1, 58.3),
        new("1m", 0.685, 780.0, 285.6, 68.9, 59.1),
        new("2s", 0.679, 639.4, 95.4, 57.6, 45.9),
        new("1p", 0.65, 631.4, 34.2, 52.4, 34.3),
        new("5z", 0.647, 1302.3, 548.0, 116.4, 52.6),
        new("4z", 0.625, 975.5, 188.7, 77.4, 45.8),
        new("1m", 0.594, 534.5, 53.4, 72.1, 33.7),
        new("7z", 0.591, 218.1, 110.3, 84.8, 43.8),
        new("1m", 0.583, 396.1, 570.2, 88.7, 77.9),
        new("back", 0.583, 812.9, 555.2, 78.3, 68.8),
        new("3z", 0.487, 1018.6, 122.3, 59.4, 44.0),
        new("4z", 0.464, 1187.8, 89.6, 62.4, 51.8),
        new("6p", 0.451, 437.8, 0, 67.9, 30.4),
        new("2p", 0.448, 1101.6, 124.9, 65.4, 50.2),
        new("back", 0.426, 585.2, 564.0, 78.7, 74.3),
        new("3m", 0.393, 726.1, 140.5, 56.1, 45.8),
        new("8s", 0.389, 1276.0, 18.5, 61.8, 58.6),
        new("9m", 0.34, 1211.7, 25.2, 71.7, 49.6),
        new("7z", 0.328, 610.3, 133.6, 55.4, 44.7),
        new("7z", 0.327, 510.8, 21.5, 68.4, 32.8),
        new("7p", 0.309, 682.6, 195.2, 65.5, 48.2),
        new("6s", 0.294, 675.8, 38.7, 53.7, 39.5),
        new("4s", 0.276, 1015.9, 32.8, 64.7, 46.8),
        new("8m", 0.253, 949.0, 112.1, 67.7, 52.4),
        new("3p", 0.237, 269.8, 339.8, 84.4, 67.2),
        new("8p", 0.236, 565.8, 0, 67.7, 17.9),
        new("2s", 0.226, 698.0, 9.0, 48.4, 37.7),
        new("8s", 0.223, 215.6, 7.5, 76.3, 45.0),
        new("4z", 0.209, 249.9, 75.1, 76.8, 48.9),
        new("9s", 0.204, 311.0, 89.5, 83.5, 47.2),
        new("3z", 0.171, 883.0, 120.4, 75.5, 53.8),
        new("4z", 0.169, 1028.2, 63.2, 63.7, 41.7),
        new("8s", 0.161, 1074.4, 0, 87.1, 27.7),
        new("2z", 0.156, 997.3, 94.5, 70.5, 39.8),
        new("7p", 0.15, 505.0, 0, 67.0, 32.7),
    ];

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Four_declared_melds_and_a_white_dragon_pair(bool portrait)
    {
        // Samples 5 and 6 with the 5p pair painted blank: the only concealed tiles are two White Dragons,
        // which the model doesn't see and the finder does. They stay in the hand, not taken for a meld.
        var photo = portrait ? WhitePairPortrait : WhitePair;
        var (tiles, _, melds) = Read(photo);

        Assert.Equal(
            [Meld.Pung(Tile.Parse("2p")), Meld.Chow(Tile.Parse("7m")), Meld.Chow(Tile.Parse("4m")), Meld.Chow(Tile.Parse("1m"))],
            melds.Select(m => m.Meld));
        Assert.Equal(Tile.ParseMany("55z"), Concealed(tiles, melds));
        Assert.Equal("5z", tiles[Assert.NotNull(HandAssembler.SetApartTile(photo, tiles, melds))].Tile.ToString());
    }

    [Fact]
    public void A_lone_white_dragon_beside_four_melds_waits_on_the_other()
    {
        // The same with one White Dragon taken away, as when the pair was made on a discard that stayed
        // on the table: the one left is read, and it is the tile the hand waits on.
        var (tiles, _, melds) = Read(WhiteDragonWaitedOn);

        Assert.Equal(4, melds.Count);
        var concealed = Concealed(tiles, melds);
        Assert.Equal(Tile.ParseMany("5z"), concealed);
        Assert.Equal(Tile.ParseMany("5z"), ZungJungScorer.WinningTiles(concealed, melds.Select(m => m.Meld).ToList(), selfDrawn: false, Wind.East));
    }

    private static readonly Detection[] WhitePair =
    [
        new("8m", 0.87, 933.3, 380.1, 115.1, 119.4),
        new("2p", 0.86, 1058.8, 215.3, 107.6, 107.8),
        new("2p", 0.859, 956.1, 215.8, 105.2, 108.1),
        new("3m", 0.85, 1138.6, 781.8, 143.2, 165.7),
        new("1m", 0.846, 833.9, 826.1, 139.7, 160.2),
        new("4m", 0.838, 964.6, 577.0, 134.8, 138.1),
        new("9m", 0.831, 1048.4, 407.8, 155.4, 88.4),
        new("2m", 0.821, 975.5, 831.4, 175.2, 120.7),
        new("6m", 0.797, 1087.9, 570.3, 130.7, 141.2),
        new("2p", 0.779, 819.2, 257.2, 140.0, 77.8),
        new("8p", 0.681, 29.3, 0, 120.0, 94.0),
        new("2s", 0.629, 143.0, 0, 146.5, 76.3),
        new("5m", 0.618, 803.3, 609.2, 166.3, 101.3),
        new("5z", 0.45, 443.0, 536.1, 151.9, 171.8),
        new("5z", 0.45, 254.0, 560.1, 160.9, 168.8),
        new("7m", 0.331, 822.9, 384.4, 116.0, 124.7),
        new("6p", 0.178, 0.6, 12.7, 40.1, 115.2),
    ];

    private static readonly Detection[] WhitePairPortrait =
    [
        new("9m", 0.852, 762.7, 767.5, 98.0, 63.0),
        new("2p", 0.846, 783.6, 624.1, 68.3, 81.3),
        new("2p", 0.845, 716.6, 622.2, 69.0, 84.0),
        new("3m", 0.845, 792.2, 1016.8, 74.3, 89.5),
        new("4z", 0.831, 754.3, 74.6, 72.5, 75.2),
        new("8m", 0.831, 694.0, 747.1, 71.0, 82.9),
        new("4z", 0.828, 888.9, 110.8, 64.6, 65.6),
        new("8p", 0.815, 741.9, 22.6, 89.4, 59.9),
        new("2m", 0.798, 695.5, 1039.6, 97.7, 69.0),
        new("1m", 0.791, 621.5, 1028.4, 72.2, 95.8),
        new("2p", 0.772, 626.5, 654.0, 88.9, 59.7),
        new("2p", 0.748, 723.4, 135.7, 87.5, 65.7),
        new("2s", 0.739, 341.4, 309.3, 101.4, 93.7),
        new("8p", 0.732, 519.2, 15.1, 90.3, 60.7),
        new("4s", 0.727, 344.3, 10.0, 88.4, 90.9),
        new("2s", 0.721, 164.8, 391.7, 108.1, 109.0),
        new("2s", 0.721, 560.6, 126.2, 86.1, 57.0),
        new("9p", 0.718, 79.1, 395.0, 101.4, 111.7),
        new("1s", 0.691, 837.9, 0, 86.4, 35.6),
        new("7s", 0.686, 650.0, 36.0, 82.6, 90.0),
        new("5m", 0.68, 611.6, 898.7, 94.3, 66.7),
        new("8p", 0.679, 565.3, 74.9, 85.4, 52.9),
        new("8s", 0.667, 562.7, 295.4, 82.3, 89.0),
        new("1p", 0.664, 434.1, 16.4, 86.1, 60.5),
        new("5s", 0.658, 499.1, 163.5, 101.6, 90.4),
        new("8p", 0.655, 1014.0, 122.4, 83.9, 50.6),
        new("1z", 0.651, 758.3, 0, 84.3, 32.3),
        new("9p", 0.646, 8.1, 438.6, 104.5, 104.9),
        new("8m", 0.628, 67.3, 325.8, 107.9, 97.3),
        new("8m", 0.611, 830.1, 29.5, 67.3, 68.8),
        new("7s", 0.602, 730.7, 195.6, 73.2, 81.2),
        new("6z", 0.594, 1125.2, 86.9, 74.0, 50.7),
        new("7m", 0.543, 625.9, 748.7, 69.5, 83.6),
        new("7p", 0.539, 601.6, 192.2, 89.7, 63.0),
        new("5s", 0.539, 1024.5, 172.3, 84.1, 59.9),
        new("9s", 0.529, 379.5, 0, 80.7, 34.4),
        new("1m", 0.527, 1141.6, 151.4, 59.0, 64.0),
        new("8s", 0.525, 821.1, 92.5, 68.2, 79.4),
        new("6z", 0.523, 666.1, 0.5, 91.0, 31.7),
        new("9s", 0.504, 131.9, 0.5, 94.8, 80.9),
        new("6m", 0.503, 775.9, 878.9, 77.2, 91.8),
        new("3m", 0.491, 810.6, 166.3, 71.5, 77.7),
        new("7s", 0.487, 982.6, 0, 86.0, 25.8),
        new("4s", 0.456, 66.4, 255.6, 99.8, 103.3),
        new("5z", 0.45, 402.1, 851.1, 86.8, 110.8),
        new("5z", 0.45, 295.1, 861.1, 88.8, 107.8),
        new("7p", 0.448, 373.8, 141.6, 104.2, 81.8),
        new("6s", 0.426, 474.9, 309.8, 98.2, 90.6),
        new("1m", 0.421, 596.7, 0, 89.7, 62.6),
        new("3p", 0.408, 0, 370.1, 94.8, 99.9),
        new("4z", 0.404, 0, 97.0, 89.0, 86.2),
        new("1m", 0.389, 917.1, 261.8, 69.8, 78.9),
        new("1z", 0.364, 174.0, 31.6, 102.7, 84.0),
        new("6p", 0.352, 397.5, 196.2, 102.6, 81.4),
        new("4m", 0.343, 705.1, 883.7, 75.8, 85.9),
        new("1z", 0.333, 246.7, 153.2, 100.5, 93.4),
        new("4m", 0.331, 1123.0, 39.6, 78.2, 47.9),
        new("3m", 0.293, 1130.9, 217.8, 69.8, 53.6),
        new("1p", 0.249, 225.1, 97.6, 90.6, 88.3),
        new("3m", 0.239, 792.3, 236.0, 77.2, 82.3),
        new("3p", 0.233, 383.8, 65.0, 97.4, 86.0),
        new("5p", 0.225, 466.4, 0, 81.5, 29.9),
        new("6p", 0.223, 409.6, 261.3, 88.1, 98.4),
        new("6s", 0.207, 304.8, 0, 85.6, 41.0),
        new("7s", 0.202, 82.2, 0, 99.1, 45.1),
        new("2z", 0.199, 315.6, 93.8, 94.3, 91.7),
        new("7p", 0.191, 17.7, 211.4, 107.5, 113.5),
        new("4p", 0.187, 462.9, 222.8, 107.5, 106.4),
        new("2s", 0.184, 156.3, 263.8, 89.1, 99.0),
        new("4p", 0.166, 884.1, 178.5, 67.0, 79.1),
        new("1m", 0.162, 1035.0, 69.7, 91.7, 56.8),
    ];

    private static readonly Detection[] WhiteDragonWaitedOn =
    [
        new("8m", 0.869, 933.4, 380.1, 114.9, 119.5),
        new("2p", 0.86, 1058.8, 215.4, 107.6, 107.7),
        new("2p", 0.86, 956.2, 215.8, 105.1, 108.1),
        new("3m", 0.85, 1138.7, 781.9, 143.0, 165.6),
        new("1m", 0.841, 834.1, 826.0, 139.4, 160.3),
        new("4m", 0.839, 964.7, 577.0, 134.7, 138.1),
        new("9m", 0.833, 1048.4, 407.8, 155.4, 88.5),
        new("2m", 0.821, 975.5, 831.5, 175.1, 120.7),
        new("6m", 0.798, 1088.0, 570.3, 130.7, 141.2),
        new("2p", 0.777, 819.3, 257.2, 140.1, 77.8),
        new("8p", 0.684, 29.5, 0, 119.8, 94.0),
        new("2s", 0.628, 142.8, 0, 147.0, 77.0),
        new("5m", 0.599, 803.5, 609.2, 166.0, 101.4),
        new("5z", 0.45, 443.1, 536.1, 151.8, 171.8),
        new("7m", 0.366, 824.2, 384.5, 114.3, 124.6),
        new("6p", 0.178, 0.6, 13.2, 40.1, 114.7),
    ];

    private static readonly Detection[] Sample10 =
    [
        new("1z", 0.883, 67.6, 803.6, 125.8, 113.7),
        new("1z", 0.88, 171.9, 802.5, 116.1, 111.3),
        new("1p", 0.874, 883.3, 276.4, 68.5, 58.2),
        new("7s", 0.872, 1092.3, 767.8, 108.2, 94.2),
        new("2m", 0.861, 672.2, 788.7, 99.3, 102.6),
        new("2z", 0.854, 757.8, 269.2, 65.7, 53.0),
        new("2s", 0.852, 817.8, 268.2, 66.7, 55.2),
        new("3m", 0.851, 579.7, 785.0, 97.9, 98.0),
        new("3s", 0.843, 709.2, 325.1, 71.0, 61.8),
        new("1m", 0.829, 792.8, 783.3, 100.5, 104.6),
        new("1z", 0.829, 278.1, 800.4, 107.2, 109.2),
        new("8s", 0.824, 1182.8, 772.8, 109.5, 101.3),
        new("3p", 0.812, 480.3, 792.2, 99.0, 101.0),
        new("2s", 0.81, 565.3, 196.4, 63.9, 49.5),
        new("3m", 0.801, 693.1, 270.1, 65.9, 52.3),
        new("2z", 0.798, 775.1, 321.0, 68.3, 56.3),
        new("3p", 0.796, 381.3, 793.1, 101.7, 108.2),
        new("6p", 0.772, 327.6, 56.2, 78.7, 39.1),
        new("7z", 0.767, 567.4, 274.6, 67.3, 54.8),
        new("4s", 0.762, 1144.4, 235.6, 81.1, 60.1),
        new("7p", 0.711, 642.0, 321.1, 70.7, 59.1),
        new("1p", 0.676, 510.2, 70.2, 70.0, 52.8),
        new("1p", 0.657, 655.8, 177.5, 81.0, 50.3),
        new("6s", 0.617, 971.0, 797.6, 150.8, 76.2),
        new("8m", 0.608, 628.5, 205.8, 90.7, 55.3),
        new("9m", 0.597, 588.0, 147.6, 81.0, 42.5),
        new("6s", 0.587, 532.0, 91.9, 80.7, 53.0),
        new("9m", 0.582, 1049.9, 219.6, 90.2, 63.9),
        new("9s", 0.561, 1209.4, 289.1, 92.6, 60.4),
        new("5p", 0.548, 1434.7, 298.9, 80.9, 71.5),
        new("2m", 0.5, 534.2, 150.3, 59.7, 49.8),
        new("8m", 0.461, 468.7, 123.7, 74.8, 52.8),
        new("2s", 0.45, 670.5, 20.1, 62.8, 49.7),
        new("4z", 0.42, 325.0, 27.8, 71.6, 37.1),
        new("1z", 0.416, 808.6, 22.2, 57.2, 51.0),
        new("2z", 0.413, 1162.5, 195.4, 69.8, 54.2),
        new("2z", 0.404, 114.9, 37.9, 76.2, 35.2),
        new("7z", 0.397, 34.0, 173.7, 98.5, 50.9),
        new("9m", 0.385, 1012.3, 265.3, 86.2, 65.9),
        new("6m", 0.345, 630.6, 271.1, 65.8, 51.2),
        new("1s", 0.329, 200.1, 0, 72.3, 27.2),
        new("4s", 0.31, 427.3, 24.6, 66.8, 46.9),
        new("1z", 0.298, 1213.3, 215.1, 61.3, 56.7),
        new("2s", 0.292, 708.0, 32.6, 64.7, 49.6),
        new("2p", 0.292, 856.4, 179.3, 87.2, 66.0),
        new("9s", 0.273, 133.6, 167.8, 97.5, 48.3),
        new("3s", 0.253, 882.0, 59.1, 58.6, 52.5),
        new("2z", 0.224, 883.8, 229.3, 82.5, 54.8),
        new("7m", 0.221, 1341.6, 313.7, 85.7, 63.8),
        new("8s", 0.215, 80.4, 65.5, 91.6, 51.0),
        new("4s", 0.176, 547.0, 14.8, 68.5, 49.2),
        new("7p", 0.176, 136.8, 103.5, 90.7, 52.6),
        new("8m", 0.173, 408.3, 70.8, 75.2, 49.7),
        new("9s", 0.169, 1262.0, 196.5, 79.7, 56.2),
    ];

    private static readonly Detection[] Sample11 =
    [
        new("7s", 0.879, 979.6, 701.1, 94.1, 87.4),
        new("1z", 0.879, 163.0, 705.7, 102.3, 94.9),
        new("1z", 0.866, 76.6, 703.1, 102.9, 98.4),
        new("8s", 0.859, 1061.2, 709.1, 98.2, 93.6),
        new("1z", 0.844, 248.5, 705.7, 97.2, 97.5),
        new("2s", 0.834, 793.5, 202.9, 64.7, 57.3),
        new("3m", 0.833, 508.6, 700.9, 93.5, 89.7),
        new("3s", 0.832, 681.7, 262.0, 66.7, 61.3),
        new("2m", 0.828, 592.6, 706.1, 96.8, 94.7),
        new("2z", 0.826, 744.8, 257.6, 63.8, 57.3),
        new("1m", 0.821, 703.2, 708.0, 89.6, 92.7),
        new("2s", 0.816, 557.5, 119.8, 64.2, 62.6),
        new("3p", 0.81, 424.4, 703.4, 90.3, 89.6),
        new("1p", 0.799, 854.5, 212.3, 68.2, 60.6),
        new("2z", 0.799, 733.6, 204.4, 62.4, 53.3),
        new("3p", 0.79, 336.7, 701.2, 92.0, 95.2),
        new("7z", 0.782, 555.2, 208.8, 61.2, 54.0),
        new("5z", 0.78, 1318.6, 709.8, 100.9, 92.9),
        new("3m", 0.776, 672.4, 201.8, 64.7, 55.6),
        new("5z", 0.765, 1397.8, 704.1, 112.7, 102.3),
        new("1p", 0.705, 512.5, 0.9, 71.4, 45.7),
        new("7p", 0.704, 618.1, 256.5, 68.7, 62.2),
        new("7z", 0.687, 70.0, 102.3, 92.2, 55.0),
        new("5p", 0.673, 1395.1, 237.5, 91.5, 85.7),
        new("5z", 0.671, 1210.2, 735.3, 125.4, 69.8),
        new("1p", 0.62, 648.6, 103.8, 75.9, 57.4),
        new("6s", 0.612, 542.2, 19.8, 72.9, 53.3),
        new("9s", 0.607, 1176.5, 226.0, 95.8, 69.7),
        new("6s", 0.581, 869.2, 725.5, 117.3, 70.6),
        new("7z", 0.576, 425.2, 0, 73.1, 51.6),
        new("6p", 0.573, 1348.1, 284.6, 95.8, 82.6),
        new("8m", 0.557, 473.3, 47.7, 71.7, 57.2),
        new("9s", 0.544, 159.8, 94.9, 85.7, 53.2),
        new("3m", 0.43, 536.4, 86.0, 55.6, 45.4),
        new("9m", 0.425, 981.1, 200.6, 89.9, 70.5),
        new("1z", 0.413, 1186.9, 148.1, 71.4, 63.6),
        new("3s", 0.387, 932.7, 140.7, 91.3, 73.6),
        new("2z", 0.386, 861.9, 158.0, 86.3, 63.7),
        new("8s", 0.384, 1088.8, 0.5, 86.7, 41.5),
        new("1z", 0.376, 1144.2, 121.6, 76.8, 64.7),
        new("4s", 0.363, 1119.4, 169.6, 83.5, 64.8),
        new("2p", 0.349, 842.5, 110.6, 82.3, 68.1),
        new("9m", 0.343, 617.0, 138.5, 87.6, 59.3),
        new("7z", 0.301, 1199.0, 188.5, 85.9, 60.2),
        new("4p", 0.3, 40.1, 24.4, 87.7, 56.8),
        new("4s", 0.285, 896.7, 92.9, 76.2, 65.3),
        new("5p", 0.272, 1353.6, 203.1, 84.2, 83.3),
        new("4p", 0.238, 672.0, 61.9, 81.4, 48.9),
        new("9s", 0.238, 1247.6, 130.6, 84.0, 59.8),
        new("9m", 0.236, 1035.3, 153.7, 86.3, 68.7),
        new("6m", 0.233, 614.2, 203.9, 62.4, 53.8),
        new("8s", 0.23, 118.9, 0, 77.2, 45.1),
        new("5p", 0.217, 1379.0, 219.0, 78.8, 80.0),
        new("0m", 0.215, 247.2, 28.9, 78.3, 44.0),
        new("9s", 0.196, 586.1, 0, 73.1, 46.7),
        new("6m", 0.183, 608.9, 26.3, 71.3, 52.2),
        new("3s", 0.18, 888.6, 0.3, 58.4, 32.4),
        new("9m", 0.166, 590.0, 79.6, 75.2, 37.8),
    ];

    [Fact]
    public void All_honours_hand_with_two_added_kongs()
    {
        // White Dragon and West pungs and a 2p pair (the winning 2p set apart), with South and East
        // kongs each made by adding a tile on top of the pung's sideways tile.
        var (tiles, _, melds) = Read(Sample13);

        Assert.Equal([Meld.Kong(Tile.Parse("2z")), Meld.Kong(Tile.Parse("1z"))], melds.Select(m => m.Meld));
        Assert.Equal(Tile.ParseMany("555z333z22p").Order(), Concealed(tiles, melds));

        var hand = new WinningHand(Concealed(tiles, melds), melds.Select(m => m.Meld).ToList(), Tile.Parse("2p"), SelfDrawn: false, Wind.East);
        Assert.NotNull(ZungJungScorer.Score(hand, ZungJungSettings.Default).Value);
    }

    [Fact]
    public void Added_kongs_seen_from_across_the_table()
    {
        // The same hand photographed from the opposite seat, upside down: each added tile hangs below
        // the row rather than straddling it, and still makes its kong. The blank White Dragons are not found.
        var (tiles, _, melds) = Read(Sample12);

        Assert.Equal([Meld.Kong(Tile.Parse("1z")), Meld.Kong(Tile.Parse("2z"))], melds.Select(m => m.Meld));
        Assert.Equal(Tile.ParseMany("333z22p").Order(), Concealed(tiles, melds));
    }

    private static readonly Detection[] Sample12 =
    [
        new("1z", 0.836, 262.7, 531.7, 96.1, 58.7),
        new("3z", 0.787, 949.9, 444.6, 69.0, 68.8),
        new("1z", 0.761, 191.3, 469.7, 76.1, 76.5),
        new("3z", 0.757, 1013.8, 441.0, 71.4, 69.7),
        new("3z", 0.754, 1077.2, 438.6, 74.3, 72.9),
        new("1z", 0.751, 360.3, 468.6, 75.2, 74.4),
        new("2m", 0.743, 674.8, 1070.5, 119.6, 91.8),
        new("5p", 0.728, 129.6, 1068.0, 112.2, 125.0),
        new("1z", 0.715, 267.5, 474.2, 93.1, 57.4),
        new("2z", 0.695, 626.3, 455.0, 88.0, 54.7),
        new("2p", 0.679, 886.3, 446.3, 66.5, 70.4),
        new("2z", 0.626, 626.9, 510.1, 91.3, 54.8),
        new("2z", 0.565, 554.3, 458.3, 73.1, 73.3),
        new("1p", 0.557, 823.2, 1061.8, 131.9, 135.6),
        new("7p", 0.535, 1143.8, 1008.6, 106.3, 126.5),
        new("2z", 0.509, 489.8, 463.3, 68.5, 68.4),
        new("2s", 0.45, 937.2, 1112.2, 114.2, 87.5),
        new("2p", 0.446, 779.6, 449.9, 66.8, 75.7),
        new("7s", 0.388, 397.9, 938.6, 114.3, 136.8),
        new("1m", 0.372, 554.2, 1051.7, 123.5, 141.6),
        new("3s", 0.34, 1061.3, 899.7, 132.6, 111.2),
        new("8s", 0.328, 349.4, 850.5, 129.6, 139.2),
        new("6p", 0.277, 229.9, 916.1, 141.7, 115.1),
        new("2s", 0.182, 580.4, 239.0, 79.9, 81.0),
        new("2s", 0.169, 933.2, 247.3, 57.8, 72.3),
    ];

    private static readonly Detection[] Sample13 =
    [
        new("3z", 0.884, 479.4, 611.1, 99.1, 82.8),
        new("3z", 0.883, 306.5, 608.8, 106.7, 81.3),
        new("3z", 0.881, 393.3, 613.1, 101.8, 82.8),
        new("1z", 0.877, 1198.6, 595.3, 100.6, 81.5),
        new("1z", 0.837, 1387.1, 577.0, 105.1, 87.8),
        new("2p", 0.834, 565.8, 606.8, 91.3, 87.4),
        new("5z", 0.831, 217.4, 610.2, 108.0, 84.3),
        new("2z", 0.83, 1059.9, 598.7, 85.5, 81.7),
        new("2z", 0.824, 980.8, 600.1, 86.0, 81.5),
        new("2s", 0.822, 612.8, 166.9, 73.5, 59.5),
        new("1z", 0.816, 1264.4, 548.3, 109.7, 61.4),
        new("2p", 0.815, 709.1, 602.8, 82.7, 80.6),
        new("1z", 0.813, 1293.6, 607.4, 114.6, 57.1),
        new("2z", 0.804, 864.9, 567.0, 105.6, 57.1),
        new("2s", 0.803, 397.9, 93.4, 61.6, 53.9),
        new("6p", 0.796, 1123.0, 271.9, 94.5, 62.6),
        new("5z", 0.787, 129.4, 611.9, 112.2, 91.0),
        new("7z", 0.785, 271.7, 0, 68.7, 39.5),
        new("7s", 0.771, 1004.5, 250.3, 74.0, 63.5),
        new("2z", 0.757, 872.7, 623.8, 109.0, 59.5),
        new("1p", 0.739, 501.4, 72.5, 75.1, 58.2),
        new("5z", 0.71, 41.6, 612.2, 119.1, 97.2),
        new("1p", 0.705, 406.6, 22.6, 62.5, 44.5),
        new("7z", 0.702, 389.8, 165.5, 65.2, 52.1),
        new("1p", 0.698, 676.7, 185.7, 84.9, 66.8),
        new("1m", 0.691, 291.0, 28.2, 82.6, 53.7),
        new("3s", 0.68, 461.7, 262.6, 101.2, 56.3),
        new("8s", 0.674, 1049.9, 288.3, 80.3, 71.7),
        new("2s", 0.66, 515.4, 0, 57.3, 43.1),
        new("4z", 0.624, 968.4, 86.4, 67.1, 53.9),
        new("7p", 0.609, 446.5, 205.6, 74.2, 57.2),
        new("1m", 0.537, 872.2, 200.4, 81.2, 64.0),
        new("3p", 0.523, 610.9, 37.4, 73.7, 56.7),
        new("4p", 0.494, 12.0, 0, 84.1, 54.6),
        new("4s", 0.473, 941.1, 160.3, 87.0, 68.8),
        new("6s", 0.398, 457.7, 27.4, 59.0, 43.4),
        new("9s", 0.391, 1014.6, 67.3, 71.1, 60.1),
        new("1m", 0.391, 1075.6, 98.7, 79.8, 65.7),
        new("1s", 0.386, 761.8, 0, 75.2, 36.3),
        new("9s", 0.372, 1026.0, 201.7, 85.5, 57.2),
        new("5s", 0.363, 444.7, 1.6, 70.6, 32.2),
        new("9m", 0.316, 879.0, 126.6, 73.3, 64.5),
        new("2m", 0.306, 785.3, 206.9, 87.2, 46.3),
        new("2p", 0.276, 882.8, 0, 80.2, 47.9),
        new("3m", 0.248, 449.1, 160.1, 65.2, 50.8),
        new("3p", 0.248, 1116.3, 161.4, 73.9, 67.7),
        new("9m", 0.236, 1106.9, 229.1, 92.6, 58.8),
        new("9s", 0.232, 5.4, 75.2, 90.2, 44.8),
        new("5p", 0.22, 1173.1, 204.8, 79.7, 67.2),
        new("9m", 0.216, 816.5, 153.2, 88.6, 63.8),
        new("8m", 0.215, 457.0, 103.3, 84.6, 57.9),
        new("3s", 0.199, 551.5, 49.5, 68.9, 53.3),
        new("3s", 0.195, 758.7, 128.8, 90.5, 62.7),
        new("2m", 0.185, 372.9, 54.7, 61.5, 49.0),
        new("5p", 0.185, 1199.8, 246.4, 86.4, 64.2),
        new("8m", 0.184, 917.8, 110.6, 73.9, 62.1),
    ];

    [Fact]
    public void Two_concealed_kongs_with_their_ends_face_down()
    {
        // 1m 999p with the winning 1m set apart, concealed kongs of East and 9m each laid back, tile, tile,
        // back, and an exposed White Dragon pung. The detector reads the yellow backs as plain faces and
        // relabels them by colour: they close the kongs and are not White Dragons of the hand.
        var (tiles, _, melds) = Read(Sample14);

        Assert.Equal(
            [Meld.Kong(Tile.Parse("1z")) with { Concealed = true }, Meld.Kong(Tile.Parse("9m")) with { Concealed = true }, Meld.Pung(Tile.Parse("5z"))],
            melds.Select(m => m.Meld));
        Assert.Equal(Tile.ParseMany("11m999p").Order(), Concealed(tiles, melds));

        var hand = new WinningHand(Concealed(tiles, melds), melds.Select(m => m.Meld).ToList(), Tile.Parse("1m"), SelfDrawn: false, Wind.East);
        Assert.NotNull(ZungJungScorer.Score(hand, ZungJungSettings.Default).Value);
    }

    private static readonly Detection[] Sample14 =
    [
        new("1z", 0.886, 662.2, 560.5, 77.3, 68.6),
        new("9m", 0.852, 1083.7, 538.6, 81.7, 70.0),
        new("9m", 0.851, 1010.7, 541.0, 84.6, 72.2),
        new("9p", 0.848, 285.8, 573.0, 97.7, 79.7),
        new("1z", 0.843, 739.1, 555.5, 74.5, 63.5),
        new("9p", 0.835, 203.3, 577.6, 92.1, 80.1),
        new("1p", 0.821, 558.2, 286.1, 70.3, 54.7),
        new("3s", 0.816, 623.3, 212.2, 61.6, 54.1),
        new("5z", 0.815, 1391.4, 526.1, 89.7, 65.1),
        new("1p", 0.81, 496.9, 298.6, 73.3, 61.5),
        new("9p", 0.801, 119.9, 581.8, 97.6, 83.2),
        new("2s", 0.801, 774.0, 115.1, 75.6, 50.6),
        new("5z", 0.788, 1452.5, 522.6, 97.3, 66.4),
        new("1m", 0.764, 40.0, 582.0, 96.7, 80.8),
        new("6p", 0.755, 559.8, 234.2, 64.9, 54.1),
        new("1p", 0.742, 414.9, 325.6, 97.6, 57.3),
        new("3s", 0.741, 697.7, 234.0, 92.6, 49.9),
        new("9s", 0.709, 482.1, 249.6, 73.1, 58.3),
        new("1m", 0.697, 780.0, 285.7, 68.8, 59.0),
        new("back", 0.684, 936.2, 547.9, 89.4, 74.3),
        new("2s", 0.678, 639.4, 95.4, 57.6, 45.9),
        new("1p", 0.649, 631.4, 34.2, 52.4, 34.3),
        new("back", 0.643, 813.2, 555.1, 77.6, 68.6),
        new("4z", 0.639, 975.6, 188.6, 77.4, 45.7),
        new("5z", 0.635, 1303.1, 546.5, 114.8, 54.0),
        new("7z", 0.594, 217.8, 112.1, 85.4, 41.4),
        new("1m", 0.587, 534.6, 53.4, 72.0, 33.7),
        new("1m", 0.579, 397.6, 570.0, 87.6, 76.7),
        new("3z", 0.49, 1018.6, 122.4, 59.4, 43.9),
        new("4z", 0.473, 1188.0, 89.9, 62.0, 51.1),
        new("back", 0.454, 585.5, 564.1, 78.3, 74.1),
        new("2p", 0.452, 1101.8, 125.0, 65.0, 49.8),
        new("6p", 0.45, 437.9, 0, 67.9, 30.4),
        new("3m", 0.403, 726.1, 140.5, 56.1, 45.8),
        new("8s", 0.394, 1276.0, 18.5, 61.7, 58.5),
        new("9m", 0.343, 1211.8, 25.2, 71.6, 49.6),
        new("7z", 0.327, 610.2, 133.6, 55.4, 44.8),
        new("7z", 0.327, 510.8, 21.5, 68.4, 32.8),
        new("7p", 0.308, 682.6, 195.2, 65.5, 48.3),
        new("6s", 0.3, 675.7, 38.7, 53.7, 39.5),
        new("4s", 0.277, 1016.0, 32.8, 64.6, 46.7),
        new("8m", 0.253, 948.9, 112.1, 67.7, 52.3),
        new("8p", 0.238, 565.7, 0, 67.7, 17.9),
        new("3p", 0.231, 269.9, 339.8, 84.2, 67.2),
        new("back", 0.229, 1148.2, 535.0, 89.4, 69.7),
        new("2s", 0.225, 698.0, 9.0, 48.4, 37.7),
        new("8s", 0.217, 215.6, 7.6, 76.2, 44.9),
        new("9s", 0.201, 311.0, 89.5, 83.4, 47.2),
        new("4z", 0.196, 249.9, 75.1, 76.8, 48.7),
        new("3z", 0.177, 882.9, 120.4, 75.5, 53.9),
        new("4z", 0.169, 1028.2, 63.2, 63.6, 41.6),
        new("2p", 0.163, 460.0, 1028.9, 118.2, 171.7),
        new("8s", 0.158, 1074.8, 0, 86.4, 27.4),
    ];

    private static readonly Detection[] Sample15 =
    [
        new("8m", 0.885, 1448.5, 507.8, 94.5, 88.2),
        new("8m", 0.865, 216.5, 531.9, 96.9, 90.6),
        new("6m", 0.849, 47.2, 529.9, 101.5, 94.4),
        new("2s", 0.848, 301.4, 532.0, 92.0, 91.6),
        new("2s", 0.845, 384.4, 530.9, 91.9, 90.3),
        new("2s", 0.834, 466.6, 528.7, 90.3, 90.7),
        new("6p", 0.817, 999.3, 510.7, 92.3, 89.1),
        new("3s", 0.817, 547.9, 523.2, 93.2, 92.9),
        new("6m", 0.791, 1373.7, 508.2, 93.6, 84.5),
        new("9p", 0.786, 1015.3, 213.5, 94.2, 63.6),
        new("3s", 0.773, 694.2, 523.8, 94.4, 93.8),
        new("1z", 0.772, 701.8, 132.1, 98.7, 67.4),
        new("7p", 0.767, 1070.7, 503.9, 99.3, 90.7),
        new("4s", 0.765, 671.3, 200.9, 76.1, 65.0),
        new("2p", 0.749, 868.8, 167.2, 65.8, 61.9),
        new("4z", 0.742, 1051.9, 72.0, 71.5, 59.6),
        new("7z", 0.721, 111.3, 215.6, 104.9, 66.5),
        new("1p", 0.71, 223.1, 0.4, 82.6, 48.5),
        new("3s", 0.709, 600.9, 193.0, 82.8, 70.7),
        new("2p", 0.703, 1078.2, 127.9, 69.0, 61.7),
        new("4z", 0.689, 1241.7, 16.3, 69.9, 60.4),
        new("5p", 0.677, 897.6, 537.0, 115.5, 67.7),
        new("1m", 0.674, 1250.4, 63.3, 84.9, 62.9),
        new("1p", 0.674, 754.9, 33.1, 71.9, 69.7),
        new("9p", 0.672, 1039.5, 176.2, 89.8, 58.5),
        new("2z", 0.644, 687.3, 104.0, 82.9, 61.8),
        new("4p", 0.628, 136.4, 20.3, 93.6, 60.6),
        new("2p", 0.587, 889.2, 227.0, 93.2, 81.3),
        new("2p", 0.577, 938.6, 164.6, 85.5, 72.7),
        new("7s", 0.572, 1030.1, 25.3, 68.0, 55.4),
        new("6p", 0.562, 802.1, 117.3, 69.7, 65.0),
        new("7z", 0.542, 777.7, 0.0, 75.4, 50.5),
        new("8s", 0.54, 81.4, 116.0, 104.5, 69.0),
        new("9p", 0.529, 836.1, 252.7, 112.5, 91.8),
        new("9s", 0.502, 199.3, 170.3, 103.9, 59.3),
        new("4p", 0.484, 38.1, 0.0, 91.1, 38.9),
        new("4s", 0.47, 566.6, 252.3, 98.3, 56.9),
        new("8m", 0.439, 1142.3, 6.9, 95.3, 69.7),
        new("9m", 0.436, 51.7, 19.5, 86.2, 48.1),
        new("4p", 0.401, 1218.6, 90.2, 78.7, 62.2),
        new("0m", 0.397, 172.5, 87.9, 96.6, 66.6),
        new("4z", 0.391, 412.5, 0.0, 82.2, 48.6),
        new("8p", 0.366, 964.8, 0.0, 88.1, 43.7),
        new("3s", 0.36, 493.2, 113.9, 102.8, 70.5),
        new("1z", 0.343, 633.9, 0.2, 93.2, 24.5),
        new("7p", 0.332, 517.2, 151.7, 100.0, 73.5),
        new("3p", 0.326, 596.9, 81.6, 89.5, 70.1),
        new("7z", 0.308, 475.6, 0.0, 96.5, 38.1),
        new("6s", 0.259, 184.0, 129.0, 101.6, 59.7),
        new("2z", 0.256, 922.1, 96.7, 87.0, 53.9),
        new("7m", 0.25, 133.0, 530.9, 96.9, 92.5),
        new("8p", 0.219, 942.2, 29.7, 89.4, 49.4),
        new("1z", 0.201, 101.5, 172.8, 106.6, 72.7),
        new("3z", 0.2, 506.9, 50.5, 79.8, 66.6),
        new("7p", 0.199, 155.5, 50.2, 95.7, 65.4),
        new("7m", 0.197, 1268.9, 524.5, 117.0, 65.7),
        new("1s", 0.152, 814.8, 0.4, 98.5, 38.4),
        new("1s", 0.152, 1195.2, 0.0, 93.7, 43.0),
    ];

    private static readonly Detection[] Sample16 =
    [
        new("1z", 0.885, 67.9, 803.5, 125.5, 113.7),
        new("1z", 0.879, 171.8, 802.6, 116.2, 111.1),
        new("1p", 0.874, 883.1, 276.5, 68.7, 58.2),
        new("7s", 0.873, 1090.9, 765.2, 109.2, 95.0),
        new("2m", 0.858, 672.6, 788.6, 98.9, 102.7),
        new("2z", 0.852, 757.9, 269.1, 65.5, 53.1),
        new("2s", 0.852, 817.7, 268.2, 66.9, 55.2),
        new("3m", 0.848, 579.6, 784.7, 98.2, 98.2),
        new("3s", 0.844, 709.1, 325.2, 71.0, 61.7),
        new("1m", 0.827, 793.3, 784.9, 101.2, 102.2),
        new("1z", 0.824, 278.3, 800.3, 106.2, 108.9),
        new("8s", 0.823, 1182.4, 772.7, 110.2, 101.5),
        new("3m", 0.823, 692.6, 270.2, 65.9, 52.2),
        new("3p", 0.809, 480.2, 791.9, 99.0, 101.4),
        new("2s", 0.809, 565.1, 196.4, 64.1, 49.5),
        new("2z", 0.8, 775.0, 321.1, 68.2, 56.0),
        new("3p", 0.795, 381.1, 792.8, 101.9, 108.8),
        new("6p", 0.768, 327.7, 56.3, 78.6, 39.2),
        new("4s", 0.767, 1144.6, 235.6, 81.2, 60.3),
        new("7z", 0.763, 568.0, 274.8, 66.7, 54.7),
        new("7p", 0.691, 641.7, 321.0, 70.9, 59.3),
        new("1p", 0.671, 510.2, 70.2, 71.0, 53.0),
        new("1p", 0.654, 655.7, 177.5, 81.2, 50.5),
        new("9s", 0.606, 1209.4, 289.3, 92.7, 60.6),
        new("6s", 0.592, 531.8, 91.8, 81.5, 53.1),
        new("6s", 0.589, 971.1, 797.6, 150.8, 75.8),
        new("9m", 0.582, 1050.0, 219.6, 90.2, 63.8),
        new("8m", 0.577, 628.3, 206.0, 90.8, 55.0),
        new("5p", 0.557, 1434.5, 298.5, 81.0, 72.3),
        new("2m", 0.514, 534.1, 150.7, 59.6, 49.5),
        new("9m", 0.477, 589.5, 148.3, 80.5, 41.8),
        new("8m", 0.465, 469.0, 123.5, 74.5, 52.9),
        new("2s", 0.459, 670.4, 19.9, 63.6, 50.0),
        new("5z", 0.45, 1510.2, -8.3, 101.6, 70.6),
        new("5z", 0.45, 1080.2, 613.7, 107.6, 93.6),
        new("5z", 0.45, 1001.2, 617.7, 107.6, 92.6),
        new("5z", 0.45, 896.2, 635.7, 130.6, 74.6),
        new("1z", 0.422, 808.8, 22.3, 57.3, 51.2),
        new("2z", 0.422, 114.8, 37.6, 76.9, 35.5),
        new("2z", 0.416, 1162.2, 195.4, 70.2, 54.2),
        new("4z", 0.404, 324.8, 27.6, 71.5, 37.2),
        new("7z", 0.391, 33.8, 173.7, 98.7, 50.8),
        new("9m", 0.386, 1012.2, 265.1, 86.3, 66.2),
        new("6m", 0.371, 630.6, 271.1, 65.8, 51.4),
        new("1s", 0.356, 199.6, 0.0, 73.3, 27.3),
        new("4s", 0.336, 427.3, 24.7, 66.4, 46.6),
        new("1z", 0.325, 1212.3, 214.9, 62.6, 56.9),
        new("2p", 0.312, 856.3, 179.1, 87.5, 66.1),
        new("2s", 0.301, 709.0, 32.3, 65.6, 50.3),
        new("9s", 0.28, 133.3, 167.9, 98.0, 48.2),
        new("7m", 0.272, 1341.7, 313.5, 85.6, 64.5),
        new("3s", 0.246, 881.9, 59.0, 59.1, 52.9),
        new("2z", 0.237, 883.6, 229.0, 82.8, 55.0),
        new("8s", 0.21, 80.5, 65.2, 91.4, 51.4),
        new("7p", 0.205, 136.5, 102.9, 91.3, 53.6),
        new("4s", 0.189, 546.2, 16.2, 70.0, 48.3),
        new("9s", 0.16, 1262.0, 196.5, 79.7, 56.1),
    ];

    private static readonly Detection[] Sample17 =
    [
        new("4s", 0.902, 614.2, 885.6, 87.9, 94.5),
        new("7p", 0.897, 992.5, 755.0, 110.6, 63.6),
        new("9m", 0.891, 525.6, 886.6, 90.8, 96.8),
        new("5s", 0.885, 701.2, 877.4, 86.5, 95.6),
        new("6s", 0.875, 784.2, 875.3, 88.6, 95.3),
        new("9m", 0.873, 347.6, 890.1, 95.3, 95.9),
        new("7z", 0.869, 951.7, 878.5, 91.4, 89.5),
        new("9m", 0.858, 436.7, 890.0, 93.5, 96.8),
        new("8m", 0.856, 904.3, 502.5, 63.2, 49.7),
        new("8s", 0.855, 794.9, 561.1, 65.9, 56.5),
        new("4s", 0.854, 731.0, 563.3, 63.5, 57.6),
        new("9p", 0.851, 1168.1, 744.8, 92.9, 83.5),
        new("5z", 0.851, 847.6, 505.9, 59.1, 47.8),
        new("8p", 0.844, 1094.2, 747.6, 92.3, 83.6),
        new("4s", 0.824, 786.0, 508.3, 62.6, 50.0),
        new("7z", 0.782, 868.4, 872.9, 87.6, 93.7),
        new("3s", 0.779, 665.2, 563.6, 68.1, 59.7),
        new("1p", 0.775, 532.2, 360.3, 58.3, 39.1),
        new("5p", 0.759, 965.3, 503.9, 66.1, 51.6),
        new("2s", 0.751, 347.9, 422.9, 77.4, 35.4),
        new("4p", 0.75, 664.5, 509.5, 62.6, 53.5),
        new("2p", 0.743, 281.7, 418.8, 62.7, 48.6),
        new("5p", 0.732, 859.7, 559.4, 64.4, 57.0),
        new("7s", 0.697, 665.2, 373.7, 57.4, 44.4),
        new("4z", 0.695, 995.4, 397.7, 74.1, 40.7),
        new("8m", 0.678, 433.0, 389.5, 85.1, 35.6),
        new("8p", 0.612, 743.1, 316.6, 68.4, 31.2),
        new("3m", 0.601, 720.4, 372.4, 53.7, 45.9),
        new("9s", 0.576, 810.9, 277.1, 58.0, 43.0),
        new("9s", 0.529, 137.2, 408.9, 85.1, 35.1),
        new("3z", 0.498, 44.6, 468.1, 67.7, 49.1),
        new("2p", 0.488, 1277.9, 308.4, 57.2, 39.8),
        new("5s", 0.479, 348.6, 387.6, 75.6, 35.7),
        new("5z", 0.45, 48.1, -5.3, 123.7, 30.5),
        new("5z", 0.45, 1532.5, 11.5, 77.0, 49.9),
        new("5z", 0.45, 959.2, 163.9, 90.6, 36.2),
        new("5z", 0.45, 448.7, 235.6, 63.7, 57.7),
        new("5z", 0.45, 1080.2, 866.5, 112.7, 112.1),
        new("5z", 0.45, 1158.2, 867.5, 118.7, 113.1),
        new("5z", 0.45, 1248.2, 892.5, 143.7, 89.1),
        new("8s", 0.443, 774.2, 364.6, 58.7, 44.3),
        new("6z", 0.426, 593.5, 373.0, 70.7, 40.7),
        new("8p", 0.418, 663.0, 349.1, 63.4, 25.5),
        new("3p", 0.388, 754.6, 284.2, 54.3, 37.7),
        new("5s", 0.382, 93.5, 257.8, 85.7, 31.7),
        new("8m", 0.333, 172.5, 281.7, 79.1, 27.8),
        new("8m", 0.293, 1.0, 291.5, 85.2, 26.3),
        new("1m", 0.252, 725.3, 510.4, 61.3, 51.6),
        new("3z", 0.245, 103.2, 492.1, 77.4, 55.2),
        new("6m", 0.242, 0.4, 174.5, 57.5, 25.0),
        new("3m", 0.226, 141.9, 441.5, 75.2, 51.0),
        new("7p", 0.205, 7.3, 264.6, 86.6, 28.1),
        new("7s", 0.202, 690.4, 420.0, 68.8, 52.8),
        new("5s", 0.173, 93.1, 286.2, 83.2, 21.7),
        new("4p", 0.155, 0.0, 237.4, 31.0, 35.6),
    ];

    private static readonly Detection[] Sample18 =
    [
        new("8s", 0.912, 759.2, 718.7, 60.0, 67.8),
        new("9m", 0.902, 809.4, 451.9, 49.8, 49.0),
        new("9m", 0.896, 858.1, 449.5, 52.6, 50.2),
        new("8m", 0.895, 631.3, 797.6, 66.4, 74.3),
        new("0m", 0.881, 819.9, 788.6, 64.1, 74.0),
        new("4s", 0.877, 817.4, 716.7, 61.3, 67.9),
        new("5z", 0.863, 696.6, 791.9, 61.2, 73.5),
        new("5p", 0.861, 570.2, 792.5, 66.4, 72.0),
        new("4s", 0.854, 757.3, 792.0, 63.2, 74.4),
        new("6m", 0.85, 1063.7, 447.4, 53.1, 49.3),
        new("9m", 0.849, 759.2, 449.6, 50.5, 49.1),
        new("4p", 0.849, 881.5, 790.0, 63.9, 74.3),
        new("5p", 0.847, 700.7, 719.3, 58.5, 65.4),
        new("8m", 0.846, 1051.9, 628.4, 65.4, 64.5),
        new("3s", 0.838, 875.4, 716.5, 64.4, 69.9),
        new("7s", 0.836, 869.4, 1037.7, 87.2, 105.4),
        new("5m", 0.833, 1167.0, 448.3, 54.5, 52.4),
        new("2s", 0.823, 1121.7, 982.3, 103.1, 80.7),
        new("6m", 0.823, 1012.2, 449.0, 53.8, 50.6),
        new("8p", 0.82, 327.7, 812.0, 83.9, 91.2),
        new("8s", 0.818, 731.0, 1065.5, 81.3, 106.9),
        new("2p", 0.812, 1218.6, 979.2, 100.9, 107.0),
        new("1p", 0.802, 1055.1, 1081.7, 92.0, 102.4),
        new("9p", 0.797, 252.8, 796.4, 92.7, 87.7),
        new("7s", 0.787, 840.5, 929.8, 83.4, 100.5),
        new("7p", 0.779, 405.7, 885.7, 108.5, 80.4),
        new("1s", 0.769, 1031.1, 998.2, 102.9, 85.7),
        new("6z", 0.768, 948.2, 1050.2, 99.5, 77.9),
        new("7p", 0.753, 58.6, 1032.4, 121.9, 114.0),
        new("3m", 0.746, 739.1, 980.0, 100.8, 75.1),
        new("3s", 0.728, 1410.4, 840.0, 121.9, 101.9),
        new("8p", 0.725, 861.7, 1140.0, 112.3, 60.0),
        new("3z", 0.725, 1283.9, 842.0, 108.9, 71.1),
        new("5z", 0.715, 709.3, 449.4, 50.0, 47.1),
        new("3z", 0.704, 1318.5, 902.4, 121.0, 80.8),
        new("4z", 0.684, 480.3, 1002.9, 98.6, 77.2),
        new("3m", 0.651, 799.0, 1050.4, 86.8, 98.9),
        new("5m", 0.603, 1113.2, 450.7, 58.3, 49.7),
        new("2z", 0.587, 964.0, 1124.9, 104.6, 72.4),
        new("5s", 0.549, 172.3, 952.2, 122.2, 108.8),
        new("7m", 0.45, 908.9, 451.3, 56.9, 50.0),
        new("5z", 0.45, 604.4, 440.6, 59.1, 51.7),
        new("5z", 0.45, 654.4, 444.6, 59.1, 55.7),
        new("2z", 0.433, 117.1, 1118.5, 112.8, 84.3),
        new("6s", 0.421, 91.3, 929.3, 109.1, 116.2),
        new("7m", 0.403, 962.5, 450.0, 52.4, 51.6),
        new("5s", 0.348, 1134.3, 1051.3, 119.0, 105.8),
        new("9s", 0.338, 1471.5, 995.4, 118.0, 69.7),
        new("7s", 0.301, 338.9, 1124.1, 168.2, 88.9),
        new("4s", 0.267, 298.3, 915.8, 103.7, 110.0),
    ];

    private static readonly Detection[] Sample19 =
    [
        new("5s", 0.941, 177.0, 955.5, 125.1, 115.6),
        new("9p", 0.939, 253.0, 799.1, 94.6, 98.0),
        new("3z", 0.936, 1277.2, 843.8, 113.9, 83.4),
        new("3s", 0.933, 1406.3, 847.0, 123.1, 110.7),
        new("8s", 0.933, 729.7, 1068.1, 84.4, 118.1),
        new("3z", 0.932, 1315.3, 904.2, 120.4, 92.4),
        new("2z", 0.932, 955.5, 1121.7, 116.7, 76.5),
        new("4s", 0.929, 297.8, 918.5, 117.0, 115.9),
        new("5s", 0.925, 1129.5, 1055.6, 121.7, 109.3),
        new("3m", 0.923, 738.8, 979.5, 106.6, 89.1),
        new("3z", 0.921, 1115.7, 802.3, 113.5, 91.2),
        new("4z", 0.92, 477.9, 1004.7, 104.6, 86.8),
        new("7p", 0.916, 404.7, 889.8, 108.8, 91.8),
        new("2s", 0.915, 1113.8, 978.1, 113.0, 95.6),
        new("2p", 0.914, 1217.4, 982.1, 97.0, 112.3),
        new("1p", 0.909, 1049.8, 1087.6, 95.4, 100.9),
        new("4p", 0.907, 879.2, 790.2, 67.2, 93.8),
        new("6s", 0.9, 90.9, 935.2, 114.4, 115.1),
        new("8p", 0.9, 326.7, 817.1, 87.9, 99.0),
        new("7s", 0.898, 836.6, 931.7, 91.4, 116.5),
        new("8m", 0.895, 630.3, 796.5, 71.1, 94.9),
        new("5z", 0.895, 691.8, 792.9, 70.0, 96.3),
        new("7p", 0.891, 61.6, 1041.1, 134.8, 107.6),
        new("6z", 0.886, 943.1, 1050.4, 107.9, 83.4),
        new("1s", 0.885, 1025.4, 997.8, 113.7, 96.8),
        new("8s", 0.877, 755.1, 717.4, 65.5, 77.2),
        new("7z", 0.866, 551.3, 444.9, 61.1, 73.1),
        new("5p", 0.866, 697.6, 717.5, 61.8, 74.8),
        new("7s", 0.856, 867.2, 1039.3, 87.0, 112.1),
        new("5z", 0.847, 656.8, 447.0, 55.6, 73.5),
        new("3s", 0.846, 875.0, 714.8, 65.7, 78.7),
        new("9s", 0.846, 1464.5, 996.9, 122.0, 71.7),
        new("4s", 0.835, 815.1, 714.9, 64.2, 80.0),
        new("5p", 0.834, 566.7, 792.6, 71.3, 94.6),
        new("0m", 0.831, 817.2, 786.0, 67.2, 101.2),
        new("5z", 0.817, 705.2, 449.4, 53.3, 74.3),
        new("5z", 0.758, 607.3, 443.5, 59.9, 74.9),
        new("5m", 0.755, 1162.3, 446.9, 63.8, 76.2),
        new("5m", 0.755, 1109.3, 448.7, 60.5, 75.8),
        new("back", 0.751, 832.7, 580.9, 61.4, 76.7),
        new("back", 0.736, 890.8, 572.7, 62.6, 74.2),
        new("6s", 0.735, 375.8, 1142.4, 99.9, 65.0),
        new("back", 0.734, 778.4, 604.1, 54.6, 69.5),
        new("back", 0.708, 365.1, 979.0, 91.2, 109.9),
        new("4s", 0.697, 754.6, 788.7, 69.7, 99.8),
        new("8p", 0.676, 861.0, 1135.6, 105.1, 68.5),
        new("1m", 0.676, 801.1, 1047.5, 83.1, 114.6),
        new("1m", 0.664, 456.4, 444.0, 77.4, 75.2),
        new("6m", 0.643, 1058.7, 446.6, 55.5, 78.0),
        new("9m", 0.634, 806.1, 451.9, 56.0, 73.8),
        new("6m", 0.616, 1005.7, 449.2, 57.1, 76.5),
        new("back", 0.612, 273.8, 1124.9, 110.8, 82.5),
        new("2s", 0.559, 399.4, 1062.6, 110.0, 103.0),
        new("9m", 0.547, 854.0, 449.7, 58.1, 75.2),
        new("7m", 0.531, 904.1, 448.8, 59.5, 75.7),
        new("7m", 0.483, 957.2, 448.6, 58.8, 75.5),
        new("9m", 0.452, 753.2, 449.5, 59.9, 72.2),
        new("8m", 0.436, 1044.3, 627.4, 73.2, 91.1),
        new("3z", 0.314, 129.6, 1125.1, 117.1, 85.6),
    ];

    private static readonly Detection[] Sample20 =
    [
        new("4z", 0.861, 949.7, 563.9, 79.6, 86.9),
        new("4z", 0.861, 1022.9, 564.2, 82.1, 90.1),
        new("4z", 0.852, 877.0, 564.5, 79.8, 88.9),
        new("2m", 0.848, 67.8, 567.7, 83.7, 89.8),
        new("5z", 0.838, 1400.2, 560.5, 84.5, 94.9),
        new("5z", 0.838, 1218.9, 564.3, 88.9, 93.5),
        new("3m", 0.824, 609.3, 568.0, 76.1, 86.7),
        new("3m", 0.808, 682.1, 563.9, 74.2, 86.7),
        new("5z", 0.766, 1297.1, 569.8, 111.3, 86.9),
        new("back", 0.739, 414.8, 566.0, 83.8, 94.7),
        new("5z", 0.738, 1294.3, 514.8, 108.3, 67.3),
        new("back", 0.684, 751.6, 566.0, 75.0, 92.2),
        new("4z", 0.581, 1097.3, 586.7, 104.0, 69.0),
        new("back", 0.261, 540.6, 567.5, 72.4, 92.4),
        new("back", 0.253, 203.0, 565.4, 77.9, 92.9),
        new("7m", 0.995, 277.6, 566.9, 75.3, 99.6),
        new("7m", 0.991, 346.0, 567.1, 78.2, 99.8),
    ];

    private static readonly Detection[] Sample21 =
    [
        new("4z", 0.857, 978.2, 608.4, 71.6, 78.8),
        new("4z", 0.857, 913.2, 608.2, 70.5, 79.2),
        new("5z", 0.857, 1144.0, 607.1, 79.6, 81.2),
        new("4z", 0.847, 848.2, 607.9, 70.5, 80.5),
        new("3m", 0.841, 669.4, 606.8, 66.8, 82.1),
        new("3m", 0.84, 603.9, 611.3, 68.5, 81.6),
        new("2m", 0.833, 354.9, 536.9, 70.7, 80.0),
        new("8s", 0.818, 443.7, 5.4, 64.2, 65.2),
        new("5z", 0.811, 1304.7, 604.8, 74.7, 83.8),
        new("5z", 0.783, 1213.4, 602.1, 99.7, 88.2),
        new("5z", 0.74, 1209.8, 565.7, 96.2, 63.4),
        new("back", 0.699, 733.5, 610.5, 67.0, 83.1),
        new("1s", 0.649, 381.8, 10.3, 63.0, 66.0),
        new("6s", 0.646, 616.3, 19.8, 73.8, 49.9),
        new("4p", 0.622, 1038.2, 2.4, 81.3, 49.3),
        new("4z", 0.488, 1046.0, 626.5, 92.6, 62.9),
        new("9s", 0.469, 129.1, 0.4, 83.1, 42.7),
        new("9s", 0.461, 303.4, 0.0, 75.5, 46.1),
        new("back", 0.46, 535.3, 611.7, 68.8, 82.8),
        new("4s", 0.438, 218.8, 0.0, 81.4, 44.3),
        new("6z", 0.376, 1127.2, 0.0, 81.6, 55.2),
        new("8s", 0.326, 567.8, 0.4, 80.0, 30.7),
        new("0p", 0.278, 0.0, 20.2, 46.2, 78.6),
        new("1p", 0.223, 490.3, 1140.8, 168.3, 70.2),
        new("back", 0.193, 740.5, 457.6, 64.5, 80.0),
        new("7m", 0.185, 615.2, 451.7, 64.1, 76.7),
        new("back", 0.993, 549.7, 463.4, 71.0, 96.3),
        new("7m", 0.882, 677.6, 455.8, 65.7, 96.6),
    ];

    private static readonly Detection[] Sample22 =
    [
        new("3m", 0.841, 495.5, 738.8, 106.5, 129.1),
        new("4z", 0.839, 980.3, 737.5, 109.7, 118.3),
        new("3m", 0.836, 597.2, 730.3, 108.2, 132.1),
        new("2m", 0.828, 112.9, 619.1, 108.5, 125.5),
        new("4z", 0.827, 1088.4, 739.6, 104.0, 109.3),
        new("4z", 0.821, 878.4, 733.4, 112.1, 132.2),
        new("4z", 0.815, 1192.0, 765.7, 137.9, 97.2),
        new("5z", 0.753, 896.7, 455.0, 101.2, 120.0),
        new("5z", 0.719, 992.2, 452.2, 104.9, 121.5),
        new("5z", 0.701, 1087.2, 401.9, 135.7, 84.5),
        new("5z", 0.473, 1090.3, 486.8, 136.8, 92.2),
        new("back", 0.42, 709.9, 489.6, 101.3, 123.7),
        new("back", 0.331, 394.4, 742.0, 103.4, 129.2),
        new("back", 0.16, 695.5, 734.3, 105.1, 133.9),
        new("7m", 0.985, 518.2, 482.3, 104.7, 146.9),
        new("7m", 0.968, 615.8, 487.3, 100.2, 141.7),
        new("back", 0.9, 416.8, 497.2, 111.1, 145.0),
    ];

    private static readonly Detection[] Sample23 =
    [
        new("8m", 0.89, 258.4, 509.6, 93.8, 94.3),
        new("4z", 0.876, 344.6, 503.2, 96.3, 93.7),
        new("7s", 0.855, 776.8, 489.2, 83.9, 91.5),
        new("3m", 0.839, 1370.9, 459.4, 93.6, 85.5),
        new("1m", 0.831, 1269.9, 488.4, 117.2, 63.5),
        new("6s", 0.822, 692.1, 490.1, 88.8, 91.5),
        new("6m", 0.812, 1117.0, 470.5, 91.2, 92.2),
        new("5s", 0.78, 580.3, 518.7, 114.7, 71.4),
        new("2m", 0.677, 1445.6, 455.5, 93.5, 90.1),
        new("6m", 0.674, 79.5, 517.6, 96.3, 96.0),
        new("5m", 0.536, 1037.4, 474.5, 89.0, 90.6),
        new("1z", 0.365, 937.2, 503.4, 108.9, 62.4),
        new("3m", 0.289, 116.6, 0.0, 88.9, 63.5),
        new("1m", 0.152, 62.1, 0.2, 82.3, 24.9),
        new("UNKNOWN", 0.25, 169.6, 513.6, 93.8, 95.1),
        new("back", 0.913, 205.9, 6.0, 95.9, 107.2),
    ];

    private static readonly Detection[] Sample24 =
    [
        new("3m", 0.871, 412.7, 691.8, 134.7, 143.6),
        new("3m", 0.863, 540.8, 691.1, 131.3, 146.5),
        new("1m", 0.859, 153.1, 701.3, 140.8, 148.2),
        new("7s", 0.842, 1219.0, 681.8, 132.8, 156.0),
        new("6s", 0.818, 1095.4, 680.4, 138.7, 153.5),
        new("2m", 0.783, 278.7, 702.0, 137.3, 144.3),
        new("6m", 0.733, 1158.9, 510.4, 125.6, 135.8),
        new("5m", 0.574, 1037.0, 499.2, 127.4, 131.3),
        new("5s", 0.432, 930.9, 728.9, 174.2, 109.7),
        new("1z", 0.157, 879.6, 547.9, 161.8, 96.0),
        new("5z", 0.45, 1086.1, 231.6, 139.8, 134.7),
        new("5z", 0.45, 985.1, 232.6, 135.8, 133.7),
        new("5z", 0.45, 844.3, 271.6, 164.4, 109.7),
    ];

    private static readonly Detection[] Sample25 =
    [
        new("3m", 0.869, 530.0, 684.3, 133.4, 135.0),
        new("3m", 0.863, 655.5, 685.5, 128.0, 137.1),
        new("7s", 0.861, 1317.4, 681.6, 144.3, 144.1),
        new("1m", 0.859, 269.8, 694.9, 141.3, 138.5),
        new("6s", 0.85, 1193.7, 682.7, 143.2, 138.2),
        new("2m", 0.745, 395.8, 698.3, 137.8, 133.4),
        new("8m", 0.74, 155.5, 50.0, 115.7, 83.9),
        new("6m", 0.739, 1241.7, 532.3, 126.3, 122.0),
        new("5s", 0.702, 1034.9, 721.5, 180.6, 105.2),
        new("1z", 0.668, 980.4, 561.5, 157.5, 86.9),
        new("5z", 0.594, 1072.2, 308.2, 100.4, 88.5),
        new("5m", 0.473, 1128.4, 522.2, 124.2, 117.6),
        new("8m", 0.467, 2.3, 37.3, 93.6, 75.6),
        new("8m", 0.45, 227.9, 0.0, 115.2, 66.7),
        new("7s", 0.287, 433.9, 0.8, 121.3, 46.9),
        new("5z", 0.231, 1165.4, 307.6, 105.7, 88.9),
        new("6p", 0.225, 1202.5, 0.7, 84.9, 27.7),
        new("6s", 0.176, 853.5, 630.6, 174.6, 209.5),
        new("5z", 0.45, 928.1, 333.2, 162.9, 84.6),
        new("7m", 0.908, 74.8, 37.9, 109.4, 125.1),
        new("back", 0.639, 393.8, 31.8, 140.0, 116.6),
    ];

    private static readonly Detection[] Sample26 =
    [
        new("3m", 0.858, 278.8, 555.1, 79.5, 81.7),
        new("5z", 0.852, 1043.6, 535.4, 84.4, 82.3),
        new("7s", 0.851, 740.6, 546.5, 76.3, 82.8),
        new("3m", 0.849, 351.9, 555.5, 82.1, 80.8),
        new("1m", 0.847, 130.6, 557.5, 81.5, 80.5),
        new("6s", 0.837, 665.4, 548.0, 81.0, 84.3),
        new("2m", 0.836, 203.9, 557.2, 79.9, 82.4),
        new("6m", 0.813, 1437.6, 526.0, 87.2, 83.6),
        new("8m", 0.801, 206.3, 75.8, 79.3, 65.7),
        new("5z", 0.791, 1117.4, 532.1, 85.6, 87.6),
        new("5z", 0.785, 945.1, 560.9, 106.0, 59.7),
        new("6s", 0.765, 406.8, 0.0, 82.4, 60.6),
        new("7p", 0.581, 988.1, 0.0, 59.0, 26.7),
        new("4s", 0.464, 352.8, 0.7, 61.9, 30.2),
        new("5m", 0.452, 1361.3, 528.2, 88.4, 87.3),
        new("5s", 0.336, 568.3, 570.5, 100.4, 62.9),
        new("8m", 0.332, 249.5, 13.0, 87.3, 67.8),
        new("7m", 0.45, 1280.9, 530.1, 85.6, 87.4),
        new("back", 0.976, 377.4, 56.3, 103.1, 87.1),
        new("7m", 0.916, 151.4, 66.0, 75.1, 94.5),
        new("back", 0.899, 0.0, 113.5, 45.1, 84.8),
        new("7m", 0.87, 86.6, 67.9, 78.2, 93.1),
        new("back", 0.488, 195.4, 7.4, 81.1, 71.8),
        new("7m", 0.285, 77.1, 7.9, 71.8, 75.4),
        new("back", 0.253, 134.2, 1.6, 76.8, 69.9),
    ];

    private static readonly Detection[] Sample27 =
    [
        new("2p", 0.88, 372.4, 666.8, 134.7, 161.6),
        new("3m", 0.862, 1288.9, 443.0, 130.4, 142.9),
        new("2m", 0.858, 1166.2, 438.6, 141.2, 143.6),
        new("2p", 0.845, 502.3, 659.2, 134.4, 158.2),
        new("3p", 0.845, 113.4, 677.8, 131.3, 161.6),
        new("9p", 0.825, 1124.4, 837.9, 144.8, 173.4),
        new("3p", 0.811, 245.1, 671.6, 131.1, 163.6),
        new("9p", 0.811, 1253.5, 814.2, 138.2, 173.1),
        new("4m", 0.635, 1019.5, 491.4, 165.4, 104.5),
        new("back", 0.6, 1003, 837.9, 132, 173.4),
        new("back", 0.6, 1378, 814.2, 128, 173.1),
        new("5z", 0.45, 1167.8, 194.5, 142.4, 167.1),
        new("5z", 0.45, 1015.8, 196.5, 178.4, 128.1),
        new("5z", 0.45, 1277.8, 197.5, 149.4, 167.1),
    ];

    private static readonly Detection[] Sample28 =
    [
        new("6z", 0.919, 892.5, 291.1, 103.2, 105.7),
        new("6z", 0.908, 993.3, 299.0, 107.0, 106.7),
        new("6z", 0.901, 1086.8, 250.0, 126.0, 83.4),
        new("6z", 0.882, 1102.3, 333.4, 131.3, 85.1),
        new("7z", 0.85, 1132.9, 810.2, 125.8, 148.7),
        new("7z", 0.849, 1244.8, 801.6, 130.5, 152.6),
        new("6s", 0.838, 122.6, 574.3, 118.6, 133.7),
        new("6s", 0.836, 349.6, 564.7, 118.8, 132.2),
        new("6s", 0.83, 235.7, 571.7, 118.9, 133.0),
        new("5m", 0.787, 464.0, 557.0, 117.3, 130.5),
        new("5z", 0.71, 1180.4, 528.7, 114.1, 127.2),
        new("back", 0.581, 1349.8, 795.6, 132.3, 150.8),
        new("5z", 0.547, 1037.9, 563.4, 151.4, 97.2),
        new("back", 0.467, 1012.6, 811.0, 132.7, 156.2),
        new("5z", 0.45, 1016.1, 467.4, 172.8, 110.1),
        new("5z", 0.45, 917.9, 526.2, 137.2, 151.7),
    ];

    private static readonly Detection[] Sample29 =
    [
        new("4p", 0.882, 435.2, 392.8, 94.1, 117.6),
        new("5z", 0.864, 620.7, 378.3, 94.3, 121.6),
        new("7s", 0.863, 807.0, 383.2, 91.9, 115.3),
        new("2z", 0.84, 1202.1, 346.8, 96.2, 114.8),
        new("0m", 0.838, 62.7, 393.8, 95.2, 115.6),
        new("6m", 0.813, 152.3, 397.4, 99.8, 119.9),
        new("2z", 0.812, 1424.7, 348.7, 90.1, 119.1),
        new("2z", 0.808, 1300.1, 385.4, 120.0, 84.5),
        new("3p", 0.799, 340.8, 394.9, 99.4, 119.9),
        new("5p", 0.796, 527.7, 390.1, 95.1, 112.0),
        new("5z", 0.682, 712.7, 379.4, 94.9, 121.4),
        new("0s", 0.51, 912.9, 374.0, 82.5, 117.1),
        new("6s", 0.431, 990.9, 392.9, 125.4, 88.8),
        new("7m", 0.402, 248.1, 397.8, 94.0, 115.8),
        new("0s", 0.336, 897.0, 376.1, 42.5, 121.4),
        new("5z", 0.352, 110.4, 0, 144.7, 80.7),
    ];

    private static readonly Detection[] Sample30 =
    [
        new("9m", 0.901, 350.9, 501.2, 89.3, 111.9),
        new("2z", 0.883, 439.6, 495.2, 91.0, 109.5),
        new("1m", 0.878, 1039.4, 342.9, 92.9, 111.1),
        new("8m", 0.875, 259.3, 502.7, 83.8, 111.4),
        new("2m", 0.871, 1129.2, 340.2, 93.7, 108.2),
        new("2z", 0.866, 533.5, 496.8, 88.9, 106.9),
        new("3m", 0.802, 921.6, 383.0, 119.7, 78.8),
        new("5m", 0.796, 837.8, 632.1, 122.0, 82.1),
        new("6m", 0.756, 1052.8, 597.9, 88.9, 114.0),
        new("4m", 0.979, 955.8, 600.2, 95.1, 123.8),
    ];
}
