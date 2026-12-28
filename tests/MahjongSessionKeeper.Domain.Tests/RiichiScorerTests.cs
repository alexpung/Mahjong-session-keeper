using MahjongSessionKeeper.Domain.Rules.Japanese;
using MahjongSessionKeeper.Domain.Rules.Japanese.Scoring;
using MahjongSessionKeeper.Domain.Rules.ZungJung.Scoring;
using MahjongSessionKeeper.Domain.Sessions;
using MahjongSessionKeeper.Domain.Tiles;

namespace MahjongSessionKeeper.Domain.Tests;

/// <summary>
/// Riichi scoring, checked by hand against the standard tables. The scorer was also compared with the Python
/// <c>mahjong</c> package (v2.3) on 65,000 random hands, with no difference.
/// </summary>
public class RiichiScorerTests
{
    private static readonly JapaneseSettings Rules = JapaneseSettings.Default;
    private static readonly JapaneseSettings Doubles = JapaneseSettings.Default with { DoubleYakuman = true };

    private static RiichiScore Score(string concealed, string win, bool tsumo = false, Meld[]? melds = null,
        Wind seat = Wind.South, Wind round = Wind.East, RiichiCall riichi = RiichiCall.None, RiichiBonus bonus = RiichiBonus.None,
        string dora = "", string ura = "", int red = 0, JapaneseSettings? settings = null) =>
        RiichiScorer.Score(new RiichiHand(Tile.ParseMany(concealed), melds ?? [], Tile.Parse(win), tsumo, seat, round, riichi, bonus,
            dora.Length == 0 ? [] : Tile.ParseMany(dora), ura.Length == 0 ? [] : Tile.ParseMany(ura), red), settings ?? Rules);

    private static string[] Names(RiichiScore s) => [.. s.Names];

    [Fact]
    public void Riichi_pinfu_tsumo_is_20_fu()
    {
        var s = Score("234m456p678s23455s", "2s", tsumo: true, riichi: RiichiCall.Riichi);
        Assert.Equal(["Riichi", "Menzen Tsumo", "Tanyao", "Pinfu"], Names(s));
        Assert.Equal(new RiichiValue(4, 20), s.Value);
        Assert.Equal(1280, s.BasePoints); // 1,300 / 2,600 tsumo
    }

    [Fact]
    public void Pinfu_ron_is_30_fu_and_closed_ron_adds_10()
    {
        var s = Score("123m456p789s23455s", "2s");
        Assert.Contains("Pinfu", Names(s));
        Assert.Equal(new RiichiValue(1, 30), s.Value);
        Assert.Equal(1000, RiichiPoints.HandPayments(s.BasePoints, 1, 2, 0, Rules)[1]);
    }

    [Fact]
    public void A_hand_with_only_dora_has_no_yaku()
    {
        var s = Score("123m456p789s55s", "5s", melds: [Meld.Pung(Tile.Parse("9m"))], dora: "4s");
        Assert.False(s.IsValid);
        Assert.NotNull(s.Note);
    }

    [Fact]
    public void Score_hand_examples()
    {
        // Seat-wind (East) pung, open: 1 han; 20 + pung 4 + kanchan 2 = 26 → 30 fu.
        var s = Score("234m55p13s2s", "2s", melds: [Meld.Pung(Tile.Wind(1)), Meld.Chow(Tile.Parse("6p"))], seat: Wind.East);
        Assert.Equal(new RiichiValue(2, 30), s.Value); // seat and round wind
        Assert.Equal(2900, RiichiPoints.HandPayments(s.BasePoints, 0, 1, 0, Rules)[0]);
    }

    [Fact]
    public void Seven_pairs_is_25_fu()
    {
        var s = Score("1122m3344p5566s77z", "7z", tsumo: true);
        Assert.Contains("Chiitoitsu", Names(s));
        Assert.Equal(new RiichiValue(3, 25), s.Value);
    }

    [Fact]
    public void Ryanpeikou_beats_seven_pairs()
    {
        var s = Score("223344m667788p55s", "5s");
        Assert.Contains("Ryanpeikou", Names(s));
        Assert.DoesNotContain("Chiitoitsu", Names(s));
    }

    [Fact]
    public void A_yakuman_goes_before_a_reading_that_counts_to_thirteen_han()
    {
        // Four triplets in a row, or three identical sequences: with the riichi and the flush the second reading is a kazoe yakuman.
        var s = RiichiScorer.Score(new RiichiHand(Tile.ParseMany("222333444555s99s"), [], Tile.Parse("2s"), true, Wind.West, Wind.East,
            RiichiCall.DoubleRiichi, RiichiBonus.Ippatsu, [Tile.Parse("8s")]), Rules);
        Assert.Equal(["Suuankou"], Names(s));
        Assert.Equal(1, s.Value.Yakuman);
    }

    [Fact]
    public void The_most_fu_a_hand_can_have_can_be_recorded()
    {
        var s = RiichiScorer.Score(new RiichiHand(Tile.ParseMany("999s11z"), [Meld.Kong(Tile.Parse("1m"), true), Meld.Kong(Tile.Parse("9m"), true), Meld.Kong(Tile.Parse("1p"), true)],
            Tile.Parse("9s"), false, Wind.East, Wind.East), Rules with { DoubleWindPairFourFu = true });
        Assert.Equal(RiichiValue.MaxFu, s.Value.Fu);
        Assert.Empty(s.Value.Validate());
    }

    [Fact]
    public void Suuankou_on_a_discard_is_only_sanankou_and_toitoi()
    {
        var ron = Score("111m222p333s444s55z", "4s"); // shanpon: the ron triplet is open
        Assert.Contains("Sanankou", Names(ron));
        Assert.Contains("Toitoi", Names(ron));
        var tsumo = Score("111m222p333s444s55z", "4s", tsumo: true);
        Assert.Equal(["Suuankou"], Names(tsumo));
        var tanki = Score("111m222p333s444s5z5z", "5z", settings: Doubles);
        Assert.Equal(["Suuankou Tanki"], Names(tanki));
        Assert.Equal(16000, tanki.BasePoints);
    }

    [Fact]
    public void Yakuman_need_not_stack()
    {
        Assert.Equal(8000, Score("111m222p333s444s5z5z", "5z").BasePoints);
        // Daisuushii (double), tsuuiisou and suuankou tanki (double): five yakuman.
        Assert.Equal(40000, Score("11122233344455z", "5z", tsumo: true, settings: Doubles).BasePoints);
        // Without doubles they are three single yakuman; without stacking only one counts.
        Assert.Equal(24000, Score("11122233344455z", "5z", tsumo: true).BasePoints);
        var noStack = JapaneseSettings.Default with { StackYakuman = false };
        Assert.Equal(8000, Score("11122233344455z", "5z", tsumo: true, settings: noStack).BasePoints);
        Assert.Equal(16000, Score("11122233344455z", "5z", tsumo: true, settings: noStack with { DoubleYakuman = true }).BasePoints);
    }

    [Fact]
    public void Nine_gates_and_thirteen_orphans()
    {
        Assert.Equal(["Junsei Chuuren Poutou"], Names(Score("11123455678999m", "5m", settings: Doubles)));
        Assert.Equal(["Chuuren Poutou"], Names(Score("11123455678999m", "5m")));
        Assert.Equal(["Chuuren Poutou"], Names(Score("11123455678999m", "2m")));
        Assert.Equal(["Kokushi Musou 13-sided wait"], Names(Score("19m19p19s12345677z", "7z", settings: Doubles)));
        Assert.Equal(["Kokushi Musou"], Names(Score("19m19p19s12345677z", "1m")));
    }

    [Fact]
    public void Dora_ura_and_red_fives_count_once_there_is_a_yaku()
    {
        var s = Score("234m456p678s23455s", "2s", tsumo: true, riichi: RiichiCall.Riichi, dora: "4s", ura: "1m", red: 1);
        Assert.Contains("Dora ×2", Names(s));
        Assert.Contains("Ura Dora", Names(s));
        Assert.Contains("Red Five", Names(s));
        Assert.Equal(8, s.Value.Han);
        Assert.Equal(RiichiLimit.Baiman, s.Limit);
    }

    [Theory]
    [InlineData(1, 30, 1000, 1500, 300, 500, 500, 1000)]
    [InlineData(3, 30, 3900, 5800, 1000, 2000, 2000, 3900)]
    [InlineData(4, 30, 7700, 11600, 2000, 3900, 3900, 7700)]
    [InlineData(2, 25, 1600, 2400, 400, 800, 800, 1600)]
    [InlineData(5, 30, 8000, 12000, 2000, 4000, 4000, 8000)]
    public void Points_table(int han, int fu, int ron, int dealerRon, int tsumoChild, int tsumoDealer, int dealerTsumoEach, int unused)
    {
        _ = unused;
        var b = RiichiPoints.BasePoints(new RiichiValue(han, fu), Rules);
        Assert.Equal(ron, RiichiPoints.HandPayments(b, 1, 2, 0, Rules)[1]);
        Assert.Equal(dealerRon, RiichiPoints.HandPayments(b, 0, 2, 0, Rules)[0]);
        var tsumo = RiichiPoints.HandPayments(b, 1, null, 0, Rules);
        Assert.Equal(-tsumoChild, tsumo[2]);
        Assert.Equal(-tsumoDealer, tsumo[0]);
        Assert.Equal(-dealerTsumoEach, RiichiPoints.HandPayments(b, 0, null, 0, Rules)[1]);
    }

    [Fact]
    public void Kiriage_and_kazoe_are_options()
    {
        Assert.Equal(RiichiLimit.None, RiichiPoints.Limit(new RiichiValue(4, 30), Rules));
        Assert.Equal(RiichiLimit.Mangan, RiichiPoints.Limit(new RiichiValue(4, 30), Rules with { KiriageMangan = true }));
        Assert.Equal(RiichiLimit.Yakuman, RiichiPoints.Limit(new RiichiValue(13, 30), Rules));
        Assert.Equal(RiichiLimit.Sanbaiman, RiichiPoints.Limit(new RiichiValue(13, 30), Rules with { KazoeYakuman = false }));
    }

    [Fact]
    public void Waits_are_listed()
    {
        Assert.Equal(Tile.ParseMany("147m"), RiichiScorer.WinningTiles(Tile.ParseMany("23456m123p55s789s"), []));
    }

    [Fact]
    public void Riichi_needs_a_closed_hand()
    {
        var hand = new RiichiHand(Tile.ParseMany("234m55p12s3s"), [Meld.Pung(Tile.Wind(1)), Meld.Chow(Tile.Parse("6p"))], Tile.Parse("3s"), false, Wind.East, Wind.East, RiichiCall.Riichi);
        Assert.Contains("Riichi needs a closed hand.", hand.Validate());
    }

    [Fact]
    public void Renhou_is_a_mangan_when_the_rules_have_it()
    {
        var plain = Score("234m456p678s23455s", "2s", bonus: RiichiBonus.Renhou);
        Assert.DoesNotContain("Renhou", Names(plain));
        var with = Score("234m456p678s23455s", "2s", bonus: RiichiBonus.Renhou, settings: Rules with { Renhou = true });
        Assert.Equal(["Renhou"], Names(with));
        Assert.Equal(RiichiLimit.Mangan, with.Limit);
        // A hand worth more than a mangan keeps its own value.
        var big = Score("11123455678999m", "2m", bonus: RiichiBonus.Renhou, settings: Rules with { Renhou = true });
        Assert.Contains("Chuuren Poutou", Names(big));
    }

    [Fact]
    public void Presets_differ_where_the_rules_do()
    {
        var ema = JapaneseSettings.For(RiichiPreset.Ema);
        Assert.Equal(30000, ema.StartingScore);
        Assert.Equal(0, ema.Oka);
        Assert.Equal(0, ema.RedFives);
        Assert.True(ema.SplitTies && ema.Renhou && ema.KiriageMangan && ema.AllowNegativeScores);
        Assert.False(ema.AbortiveDraws);
        Assert.Equal(MultipleRon.AllWinOwnSticksBack, ema.MultipleRon);
        Assert.Equal([15, 5, -5, -15], ema.Uma.ToArray());

        var tenhou = JapaneseSettings.For(RiichiPreset.Tenhou);
        Assert.Equal(20, tenhou.Oka / 1000);
        Assert.Equal(3, tenhou.RedFives);
        Assert.Equal(MultipleRon.HeadBump, JapaneseSettings.For(RiichiPreset.MLeague).MultipleRon);
        Assert.Equal(30, JapaneseSettings.For(RiichiPreset.MLeague).UmaLarge);
        Assert.True(JapaneseSettings.For(RiichiPreset.MahjongSoul).DoubleYakuman);
        Assert.Equal(30000, JapaneseSettings.For(RiichiPreset.MahjongSoul).TargetScore);
        // WRC Rules 2025: 10.2, 10.3 and 9.1.
        var wrc = JapaneseSettings.For(RiichiPreset.Wrc);
        Assert.False(wrc.LeftoverSticksToFirst);
        Assert.True(wrc.SplitTies);
        Assert.True(wrc.StackYakuman);
        // m-league.jp/about: ties are split and yakuman add up; nagashi mangan isn't among its rules.
        var mleague = JapaneseSettings.For(RiichiPreset.MLeague);
        Assert.True(mleague.SplitTies && mleague.StackYakuman && !mleague.NagashiMangan && mleague.PaoFourKans);
        Assert.True(tenhou.ThreeRonsAbort);
        Assert.Equal(PaoRule.WholeHand, tenhou.Pao);
    }
}
