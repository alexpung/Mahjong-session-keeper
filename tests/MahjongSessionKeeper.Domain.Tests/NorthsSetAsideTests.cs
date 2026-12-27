using MahjongSessionKeeper.Domain.Recognition;
using MahjongSessionKeeper.Domain.Tiles;

namespace MahjongSessionKeeper.Domain.Tests;

/// <summary>Three-player riichi: Norths set aside next to the hand are told from the hand, the winning tile and the indicators.</summary>
public class NorthsSetAsideTests
{
    /// <summary>Alex's IMG_8874 (1600×1200 as the app reads it): 13 tiles (the winning one isn't there), two pungs, a North, and a 3m that three players don't use.</summary>
    private static readonly Detection[] Photo8874 =
    [
        new("8s", 0.965, 942, 489, 93, 123),
        new("2s", 0.963, 474, 503, 87, 124),
        new("3m", 0.959, 540, 211, 94, 130),
        new("8s", 0.955, 1144, 488, 102, 124),
        new("1s", 0.954, 130, 511, 91, 123),
        new("8s", 0.951, 1033, 520, 121, 93),
        new("1s", 0.947, 218, 508, 88, 123),
        new("2s", 0.946, 387, 503, 89, 123),
        new("7s", 0.945, 930, 350, 123, 100),
        new("2s", 0.944, 303, 504, 87, 125),
        new("7s", 0.940, 1046, 318, 93, 130),
        new("7s", 0.939, 1133, 316, 92, 130),
        new("6s", 0.929, 645, 498, 88, 125),
        new("6s", 0.927, 559, 501, 87, 125),
        new("4z", 0.920, 1343, 478, 120, 129),
    ];

    /// <summary>Alex's IMG_8873 (1600×1200 as the app reads it): the 1m won on, then a North, and a 2s indicator above.</summary>
    private static readonly Detection[] Photo8873 =
    [
        new("1m", 0.969, 1107, 567, 91, 108),
        new("3z", 0.967, 912, 569, 76, 107),
        new("1m", 0.964, 767, 567, 75, 108),
        new("3p", 0.964, 691, 572, 78, 105),
        new("3z", 0.959, 984, 566, 82, 107),
        new("3s", 0.956, 392, 578, 77, 104),
        new("1s", 0.955, 173, 581, 74, 107),
        new("3z", 0.952, 839, 573, 77, 107),
        new("3s", 0.946, 466, 575, 80, 106),
        new("1p", 0.946, 543, 577, 79, 104),
        new("1s", 0.945, 95, 589, 81, 107),
        new("2s", 0.944, 743, 303, 75, 110),
        new("2s", 0.940, 245, 580, 77, 107),
        new("2p", 0.934, 618, 572, 77, 105),
        new("2s", 0.916, 319, 578, 73, 106),
        new("4z", 0.901, 1255, 566, 93, 107),
    ];

    /// <summary>Alex's IMG_8872 (1600×1200 as the app reads it): the 6p won on, a pung, two Norths, and a 4p indicator above.</summary>
    private static readonly Detection[] Photo8872 =
    [
        new("8p", 0.980, 589, 481, 70, 99),
        new("1p", 0.960, 171, 493, 74, 101),
        new("2z", 0.958, 722, 480, 68, 98),
        new("6p", 0.958, 892, 489, 75, 100),
        new("2p", 0.958, 244, 489, 73, 100),
        new("5p", 0.958, 453, 485, 72, 102),
        new("3z", 0.953, 1207, 484, 73, 98),
        new("4p", 0.952, 385, 486, 71, 102),
        new("3z", 0.952, 1041, 509, 104, 74),
        new("3p", 0.950, 315, 487, 74, 102),
        new("3z", 0.946, 1133, 481, 80, 98),
        new("9p", 0.945, 655, 481, 71, 100),
        new("4p", 0.944, 741, 218, 67, 103),
        new("4z", 0.934, 1313, 485, 90, 99),
        new("2z", 0.932, 787, 481, 71, 98),
        new("4z", 0.915, 1399, 487, 71, 96),
        new("7p", 0.848, 521, 484, 70, 100),
    ];

    private const double W = 40, H = 55;

    private static List<Detection> Row(string tiles, double x, double y) =>
        [.. Tile.ParseMany(tiles).Select((t, k) => new Detection(t.ToString(), 0.9, x + k * (W + 1), y, W, H))];

    private static (string Hand, string Melds, string? Apart, string Dora, int Norths) Read(IReadOnlyList<Detection> photo)
    {
        var norths = HandAssembler.FindNorthsSetAside(photo, 1200);
        Assert.All(norths, i => Assert.Equal("4z", photo[i].Label));
        var rest = photo.Where((_, i) => !norths.Contains(i)).ToList();
        var (dora, ura) = HandAssembler.FindIndicators(rest, 1200);
        Assert.Empty(ura);
        var arranged = HandAssembler.Arrange(rest, out _, 1200, dora);
        var melds = HandAssembler.FindMelds(rest, arranged);
        var inMelds = melds.SelectMany(m => m.Tiles).ToHashSet();
        return (string.Join(" ", arranged.Where((_, i) => !inMelds.Contains(i)).Select(t => t.Tile)), string.Join(" ", melds.Select(m => m.Meld.First).Order()),
            HandAssembler.SetApartTile(rest, arranged, melds) is { } apart ? arranged[apart].Tile.ToString() : null, string.Join(" ", dora.Select(i => rest[i].Label)), norths.Count);
    }

    [Fact]
    public void Photo_of_a_ready_hand_with_two_pungs_and_a_North() =>
        Assert.Equal(("1s 1s 2s 2s 2s 6s 6s", "7s 8s", null, "3m", 1), Read(Photo8874));

    [Fact]
    public void Photo_with_the_winning_tile_between_the_hand_and_the_North() =>
        Assert.Equal(("1s 1s 2s 2s 3s 3s 1p 2p 3p 1m 3z 3z 3z 1m", "", "1m", "2s", 1), Read(Photo8873));

    [Fact]
    public void Photo_with_a_pung_and_two_Norths() =>
        Assert.Equal(("1p 2p 3p 4p 5p 7p 8p 9p 2z 2z 6p", "3z", "6p", "4p", 2), Read(Photo8872));

    [Fact]
    public void A_North_that_completes_the_hand_is_the_winning_tile()
    {
        var photo = Row("123p456p789s111z4z", 100, 700).Concat(Row("4z", 700, 700)).ToList();
        Assert.Empty(HandAssembler.FindNorthsSetAside(photo, 1200));
        photo.AddRange(Row("4z", 800, 700)); // another one is set aside
        Assert.Single(HandAssembler.FindNorthsSetAside(photo, 1200));
    }

    [Fact]
    public void A_North_above_the_hand_is_an_indicator()
    {
        var photo = Row("123p456p789s111z55p", 100, 700).Concat(Row("4z", 300, 550)).ToList();
        Assert.Empty(HandAssembler.FindNorthsSetAside(photo, 1200));
        Assert.Single(HandAssembler.FindIndicators(photo, 1200).Dora);
    }

    [Fact]
    public void Norths_in_the_hand_stay_there()
    {
        Assert.Empty(HandAssembler.FindNorthsSetAside(Row("123p456p789s444z55p", 100, 700), 1200));
        Assert.Empty(HandAssembler.FindNorthsSetAside(Row("123p456p789s55p", 100, 700).Concat(Row("444z", 700, 700)).ToList(), 1200));
    }
}
