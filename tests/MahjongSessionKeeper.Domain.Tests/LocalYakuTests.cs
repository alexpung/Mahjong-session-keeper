using MahjongSessionKeeper.Domain.Rules.Japanese;
using MahjongSessionKeeper.Domain.Rules.Japanese.Scoring;
using MahjongSessionKeeper.Domain.Rules.ZungJung.Scoring;
using MahjongSessionKeeper.Domain.Sessions;
using MahjongSessionKeeper.Domain.Tiles;

namespace MahjongSessionKeeper.Domain.Tests;

/// <summary>What the local yaku are worth, what they stand in for, and hands that just miss them.</summary>
public class LocalYakuTests
{
    private static readonly JapaneseSettings Rules = JapaneseSettings.Default with { LocalYaku = LocalYaku.All };

    private static RiichiScore Score(string concealed, string win, bool tsumo = false, Meld[]? melds = null, RiichiCall riichi = RiichiCall.None,
        RiichiBonus bonus = RiichiBonus.None, JapaneseSettings? settings = null) =>
        RiichiScorer.Score(new RiichiHand(Tile.ParseMany(concealed), melds ?? [], Tile.Parse(win), tsumo, Wind.South, Wind.East, riichi, bonus), settings ?? Rules);

    private static string[] Yaku(RiichiScore s) => [.. s.Yaku.Select(y => $"{y.Name} {y.Value}")];

    private static Meld Pung(string t) => Meld.Pung(Tile.Parse(t));
    private static Meld Chow(string t) => Meld.Chow(Tile.Parse(t));

    [Theory]
    [InlineData("22334455667788p", "Daisharin")]
    [InlineData("22334455667788s", "Daichikurin")]
    [InlineData("22334455667788m", "Daisuurin")]
    public void Pairs_from_2_to_8_of_one_suit_are_a_yakuman_on_any_tile(string tiles, string name)
    {
        for (var rank = 2; rank <= 8; rank++)
        {
            foreach (var tsumo in new[] { true, false })
            {
                var s = Score(tiles, $"{rank}{tiles[^1]}", tsumo);
                Assert.Equal([$"{name} 1"], Yaku(s));
                Assert.Equal(8000, s.BasePoints);
            }
        }
        var off = Score(tiles, $"2{tiles[^1]}", settings: JapaneseSettings.Default);
        Assert.Contains("Chinitsu 6", Yaku(off));
        Assert.Contains("Ryanpeikou 3", Yaku(off));
    }

    [Fact]
    public void Pairs_from_1_to_7_are_not_daisharin() =>
        Assert.Contains("Chinitsu 6", Yaku(Score("11223344556677p", "1p")));

    [Fact]
    public void Three_identical_chows_count_once_and_less_when_open()
    {
        Assert.Equal(["Pinfu 1", "Isshoku Sanjun 3"], Yaku(Score("222333444s567p11m", "7p", settings: Rules with { LocalYaku = LocalYaku.IsshokuSanjun })));
        Assert.Equal(["Isshoku Sanjun 2"], Yaku(Score("223344s567p11m", "7p", melds: [Chow("2s")])));
        // Where both are played, the same tiles are worth more as three concealed pungs in a row.
        Assert.Equal(["Menzen Tsumo 1", "Sanankou 2", "Sanrenkou 2"], Yaku(Score("222333444s567p11m", "1m", tsumo: true)));
        Assert.Equal(["Sanankou 2", "Sanrenkou 2"], Yaku(Score("222333444s567p11m", "7p")));
        // Two each are two pairs of chows, not three.
        Assert.DoesNotContain(Yaku(Score("223344s556677p11m", "1m")), y => y.StartsWith("Isshoku", StringComparison.Ordinal));
    }

    [Fact]
    public void Pungs_in_a_row_must_be_in_one_suit()
    {
        Assert.Contains("Sanrenkou 2", Yaku(Score("777888p123m55s", "5s", melds: [Pung("9p")])));
        Assert.False(Score("777888p123m55s", "5s", melds: [Pung("6s")]).IsValid);
        // Not from the 9 of one suit to the 1 of the next.
        Assert.False(Score("888999m123s55s", "5s", melds: [Pung("1p")]).IsValid);
        // Four in a row without the yakuman still hold three.
        Assert.Contains("Sanrenkou 2", Yaku(Score("333444555s66m", "6m", melds: [Pung("2s")], settings: Rules with { LocalYaku = LocalYaku.Sanrenkou })));
    }

    [Fact]
    public void Four_called_sets_win_by_themselves_unless_one_is_a_concealed_kong()
    {
        Meld[] called = [Chow("1m"), Chow("4p"), Pung("9m")];
        var s = Score("55s", "5s", melds: [.. called, Meld.Kong(Tile.Parse("8s"))]);
        Assert.Equal(["Shiiaru Raotai 1"], Yaku(s));
        Assert.False(Score("55s", "5s", melds: [.. called, Meld.Kong(Tile.Parse("8s"), concealed: true)]).IsValid);
        Assert.False(Score("55s678s", "5s", melds: called).IsValid);
    }

    [Fact]
    public void All_five_kinds_of_tile_can_be_sets_or_pairs()
    {
        Assert.Equal(["White Dragon 1", "Uumensai 2"], Yaku(Score("123m456p678s44z", "8s", melds: [Pung("5z")])).Order(StringComparer.Ordinal).Reverse().ToArray());
        Assert.Contains("Uumensai 2", Yaku(Score("1122m3344p55s11z77z", "7z")));
        Assert.DoesNotContain("Uumensai 2", Yaku(Score("1122m3344p5566s77z", "7z")));
    }

    [Fact]
    public void The_last_tile_on_the_1_or_9_dots_stands_in_for_haitei_or_houtei()
    {
        var tsumo = Score("123p456m789s55s", "1p", tsumo: true, melds: [Chow("6m")], bonus: RiichiBonus.LastTile);
        Assert.Equal(["Iipin Mooyue 5"], Yaku(tsumo));
        Assert.Equal(RiichiLimit.Mangan, tsumo.Limit);
        Assert.Equal(["Haitei 1"], Yaku(Score("123p456m789s55s", "2p", tsumo: true, melds: [Chow("6m")], bonus: RiichiBonus.LastTile)));
        Assert.Equal(["Houtei 1"], Yaku(Score("123p456m789s55s", "1p", melds: [Chow("6m")], bonus: RiichiBonus.LastTile)));
        Assert.Equal(["Chuupin Raoyui 5"], Yaku(Score("789p456m789s55s", "9p", melds: [Chow("6m")], bonus: RiichiBonus.LastTile)));
    }

    [Fact]
    public void Seven_pairs_of_honours_are_double_only_where_double_yakuman_are_played()
    {
        Assert.Equal(["Daichisei 1"], Yaku(Score("11223344556677z", "7z")));
        Assert.Equal(["Daichisei 2"], Yaku(Score("11223344556677z", "7z", settings: Rules with { DoubleYakuman = true })));
        Assert.Equal(["Tsuuiisou 1"], Yaku(Score("11223344556677z", "7z", settings: JapaneseSettings.Default)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Double_riichi_to_the_last_tile_is_a_yakuman(bool tsumo)
    {
        const string tiles = "123m456p789s23455s";
        Assert.Equal(["Ishi no Ue ni mo Sannen 1"], Yaku(Score(tiles, "2s", tsumo, riichi: RiichiCall.DoubleRiichi, bonus: RiichiBonus.LastTile)));
        Assert.DoesNotContain("Ishi no Ue ni mo Sannen 1", Yaku(Score(tiles, "2s", tsumo, riichi: RiichiCall.Riichi, bonus: RiichiBonus.LastTile)));
    }

    [Fact]
    public void Hyakumangoku_needs_a_hundred()
    {
        Meld[] melds = [Meld.Kong(Tile.Parse("9m")), Pung("5m")];
        Assert.Equal(["Hyakumangoku 1"], Yaku(Score("777888m22m", "2m", melds: melds))); // 36 + 15 + 21 + 24 + 4 = 100
        Assert.Contains("Chinitsu 5", Yaku(Score("777888m11m", "1m", melds: melds))); // 98
    }

    [Fact]
    public void Wins_on_a_riichi_or_kong_discard_are_yaku_for_a_ron_only()
    {
        const RiichiBonus both = RiichiBonus.RiichiDiscard | RiichiBonus.KongDiscard;
        Assert.Equal(["Tsubame Gaeshi 1", "Kanburi 1"], Yaku(Score("456p789s234s55p", "5p", melds: [Chow("6m")], bonus: both)));
        Assert.False(Score("456p789s234s55p", "5p", melds: [Chow("6m")], bonus: both, settings: JapaneseSettings.Default).IsValid);
        Assert.Throws<ArgumentException>(() => Score("456p789s234s55p", "5p", tsumo: true, melds: [Chow("6m")], bonus: both));
    }

    [Fact]
    public void Local_yakuman_add_up_only_where_yakuman_do()
    {
        // Four concealed pungs in a row, on the pair.
        var s = Score("222333444555s99m", "9m");
        Assert.Equal(16000, s.BasePoints);
        Assert.Equal(8000, Score("222333444555s99m", "9m", settings: Rules with { StackYakuman = false }).BasePoints);
    }
}
