using MahjongSessionKeeper.Domain.Rules.ZungJung.Scoring;
using MahjongSessionKeeper.Domain.Sessions;
using MahjongSessionKeeper.Domain.Tiles;

namespace MahjongSessionKeeper.Domain.Rules.Japanese.Scoring;

/// <summary>
/// A sample winning hand for each riichi yaku, for the yaku reference. Each one scores its yaku under the default
/// rules (with renhou, double yakuman and the local yaku turned on for theirs: the tests check). The winner sits South in an
/// East round unless the yaku needs the dealer's seat. Yaku that are often made with calls show an everyday open
/// hand rather than a rare closed one.
/// </summary>
public static class RiichiYakuExamples
{
    private static readonly Dictionary<string, RiichiHand> Hands = new()
    {
        [RiichiYaku.Riichi.Name] = Hand("123m456p789s234s55p", "5p", riichi: RiichiCall.Riichi),
        [RiichiYaku.DoubleRiichi.Name] = Hand("123m456p789s234s55p", "5p", riichi: RiichiCall.DoubleRiichi),
        [RiichiYaku.Ippatsu.Name] = Hand("123m456p789s234s55p", "5p", riichi: RiichiCall.Riichi, bonus: RiichiBonus.Ippatsu),
        [RiichiYaku.MenzenTsumo.Name] = Hand("123m456p789s234s55p", "5p", selfDrawn: true),
        [RiichiYaku.Pinfu.Name] = Hand("234m567m345p678s99p", "4m"),
        [RiichiYaku.Iipeikou.Name] = Hand("223344m567p789s55s", "5s"),
        [RiichiYaku.Tanyao.Name] = Hand("234m456p678s345s88m", "8m"),
        [RiichiYaku.SeatWind.Name] = Hand("123m456p789s55s", "5s", melds: [Meld.Pung(T("2z"))]),
        [RiichiYaku.RoundWind.Name] = Hand("123m456p789s55s", "5s", melds: [Meld.Pung(T("1z"))]),
        [RiichiYaku.WhiteDragon.Name] = Hand("123m456p789s55s", "5s", melds: [Meld.Pung(T("5z"))]),
        [RiichiYaku.GreenDragon.Name] = Hand("123m456p789s55s", "5s", melds: [Meld.Pung(T("6z"))]),
        [RiichiYaku.RedDragon.Name] = Hand("123m456p789s55s", "5s", melds: [Meld.Pung(T("7z"))]),
        [RiichiYaku.Haitei.Name] = Hand("456p789s234s55p", "5p", selfDrawn: true, bonus: RiichiBonus.LastTile, melds: [Meld.Chow(T("6m"))]),
        [RiichiYaku.Houtei.Name] = Hand("456p789s234s55p", "5p", bonus: RiichiBonus.LastTile, melds: [Meld.Chow(T("6m"))]),
        [RiichiYaku.Rinshan.Name] = Hand("456p789s234s55p", "5p", selfDrawn: true, bonus: RiichiBonus.AfterKong, melds: [Meld.Kong(T("9m"))]),
        [RiichiYaku.Chankan.Name] = Hand("123m456p789s234s55p", "4s", bonus: RiichiBonus.RobbingKong, riichi: RiichiCall.Riichi),
        [RiichiYaku.Chiitoitsu.Name] = Hand("1122m3344p5566s77z", "7z"),
        [RiichiYaku.SanshokuDoujun.Name] = Hand("123m123p456s99m", "9m", melds: [Meld.Chow(T("1s"))]),
        [RiichiYaku.Ittsu.Name] = Hand("123m456m234p55s", "5s", melds: [Meld.Chow(T("7m"))]),
        [RiichiYaku.Chanta.Name] = Hand("123m789p111z22z", "2z", melds: [Meld.Chow(T("7s"))]),
        [RiichiYaku.Toitoi.Name] = Hand("444p777s22m", "2m", melds: [Meld.Pung(T("1m")), Meld.Pung(T("9s"))]),
        [RiichiYaku.Sanankou.Name] = Hand("111m444p777s456s99m", "9m"),
        [RiichiYaku.SanshokuDoukou.Name] = Hand("222m222p222s456s99m", "9m"),
        [RiichiYaku.Sankantsu.Name] = Hand("456p55s", "5s", melds: [Meld.Kong(T("9m")), Meld.Kong(T("1p")), Meld.Kong(T("7s"))]),
        [RiichiYaku.Honroutou.Name] = Hand("111m999p11z", "1z", melds: [Meld.Pung(T("9s")), Meld.Pung(T("5z"))]),
        [RiichiYaku.Shousangen.Name] = Hand("666z77z123m456p", "7z", melds: [Meld.Pung(T("5z"))]),
        [RiichiYaku.Honitsu.Name] = Hand("123m789m11z", "1z", melds: [Meld.Pung(T("5z")), Meld.Chow(T("3m"))]),
        [RiichiYaku.Junchan.Name] = Hand("123m789m123p11s", "1s", melds: [Meld.Chow(T("7s"))]),
        [RiichiYaku.Ryanpeikou.Name] = Hand("112233m556677p99s", "9s"),
        [RiichiYaku.Chinitsu.Name] = Hand("123m789m22m", "2m", melds: [Meld.Chow(T("3m")), Meld.Pung(T("6m"))]),
        [RiichiYaku.Renhou.Name] = Hand("123m456p789s234s55p", "5p", bonus: RiichiBonus.Renhou),
        [RiichiYaku.Kokushi.Name] = Hand("19m19p19s1234567z1m", "9m"),
        [RiichiYaku.Kokushi13.Name] = Hand("19m19p19s1234567z1m", "1m"),
        [RiichiYaku.Suuankou.Name] = Hand("111m444p777s999s22m", "9s", selfDrawn: true),
        [RiichiYaku.SuuankouTanki.Name] = Hand("111m444p777s999s22m", "2m"),
        [RiichiYaku.Daisangen.Name] = Hand("555z666z777z123m55p", "5p"),
        [RiichiYaku.Shousuushii.Name] = Hand("111z222z333z44z123m", "4z"),
        [RiichiYaku.Daisuushii.Name] = Hand("111z222z333z444z55m", "5m"),
        [RiichiYaku.Tsuuiisou.Name] = Hand("111z222z555z666z77z", "7z"),
        [RiichiYaku.Ryuuiisou.Name] = Hand("223344s666s888s66z", "6z"),
        [RiichiYaku.Chinroutou.Name] = Hand("111m999m111p999p11s", "1s"),
        [RiichiYaku.Suukantsu.Name] = Hand("55s", "5s", melds: [Meld.Kong(T("9m")), Meld.Kong(T("1p")), Meld.Kong(T("7s")), Meld.Kong(T("3m"), concealed: true)]),
        [RiichiYaku.Chuuren.Name] = Hand("11123455678999m", "1m"),
        [RiichiYaku.JunseiChuuren.Name] = Hand("11123455678999m", "5m"),
        [RiichiYaku.Tenhou.Name] = Hand("123m456p789s234s55p", "5p", selfDrawn: true, bonus: RiichiBonus.FirstDraw, seat: Wind.East),
        [RiichiYaku.Chiihou.Name] = Hand("123m456p789s234s55p", "5p", selfDrawn: true, bonus: RiichiBonus.FirstDraw),
        [RiichiYaku.TsubameGaeshi.Name] = Hand("123m456p789s234s55p", "5p", bonus: RiichiBonus.RiichiDiscard),
        [RiichiYaku.Kanburi.Name] = Hand("123m456p789s234s55p", "5p", bonus: RiichiBonus.KongDiscard),
        [RiichiYaku.ShiiaruRaotai.Name] = Hand("55s", "5s", melds: [Meld.Chow(T("1m")), Meld.Chow(T("4p")), Meld.Pung(T("9m")), Meld.Chow(T("6s"))]),
        [RiichiYaku.Uumensai.Name] = Hand("123m456p44z67s8s", "8s", melds: [Meld.Pung(T("5z"))]),
        [RiichiYaku.Sanrenkou.Name] = Hand("444p555p123m99s", "9s", melds: [Meld.Pung(T("6p"))]),
        [RiichiYaku.IsshokuSanjun.Name] = Hand("223344s567p11m", "1m", melds: [Meld.Chow(T("2s"))]),
        [RiichiYaku.IipinMooyue.Name] = Hand("23p1p456m789s55s", "1p", selfDrawn: true, bonus: RiichiBonus.LastTile, melds: [Meld.Chow(T("6m"))]),
        [RiichiYaku.ChuupinRaoyui.Name] = Hand("78p9p456m789s55s", "9p", bonus: RiichiBonus.LastTile, melds: [Meld.Chow(T("6m"))]),
        [RiichiYaku.Daisharin.Name] = Hand("22334455667788p", "2p"),
        [RiichiYaku.Daichikurin.Name] = Hand("22334455667788s", "8s"),
        [RiichiYaku.Daisuurin.Name] = Hand("22334455667788m", "5m"),
        [RiichiYaku.IshiNoUeNiMoSannen.Name] = Hand("123m456p789s234s55p", "5p", selfDrawn: true, riichi: RiichiCall.DoubleRiichi, bonus: RiichiBonus.LastTile),
        [RiichiYaku.Daichisei.Name] = Hand("11223344556677z", "7z"),
        [RiichiYaku.Suurenkou.Name] = Hand("333444555s66m", "5s", melds: [Meld.Pung(T("2s"))]),
        [RiichiYaku.IsshokuSuujun.Name] = Hand("222233334444p99s", "9s"),
        [RiichiYaku.Hyakumangoku.Name] = Hand("777m888m66m", "6m", melds: [Meld.Kong(T("9m")), Meld.Pung(T("5m"))]),
        [RiichiYaku.BeniKujaku.Name] = Hand("111s999s55s", "5s", melds: [Meld.Pung(T("7s")), Meld.Pung(T("7z"))]),
    };

    /// <summary>The settings the examples are checked under: the defaults, with renhou, double yakuman and the local yaku on.</summary>
    public static JapaneseSettings Settings { get; } = JapaneseSettings.Default with { Renhou = true, DoubleYakuman = true, LocalYaku = LocalYaku.All };

    public static IReadOnlyDictionary<string, RiichiHand> All => Hands;

    public static RiichiHand? For(string yaku) => Hands.GetValueOrDefault(yaku);

    private static Tile T(string s) => Tile.Parse(s);

    private static RiichiHand Hand(string concealed, string winning, bool selfDrawn = false, RiichiBonus bonus = RiichiBonus.None,
        RiichiCall riichi = RiichiCall.None, Meld[]? melds = null, Wind seat = Wind.South) =>
        new(Tile.ParseMany(concealed), melds ?? [], T(winning), selfDrawn, seat, Wind.East, riichi, bonus);
}
