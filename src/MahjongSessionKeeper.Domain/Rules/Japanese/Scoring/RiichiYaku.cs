namespace MahjongSessionKeeper.Domain.Rules.Japanese.Scoring;

/// <summary>A yaku and its han.</summary>
/// <param name="Name">English name, as recorded; the app translates it.</param>
/// <param name="ClosedHan">Han with a closed hand; 0 when the yaku needs an open hand.</param>
/// <param name="OpenHan">Han with an open hand; 0 when the yaku needs a closed hand.</param>
/// <param name="Yakuman">For a yakuman: how many yakuman it counts as (1, or 2 for a double yakuman); 0 otherwise.</param>
public sealed record YakuInfo(string Name, int ClosedHan, int OpenHan, int Yakuman = 0)
{
    public bool IsYakuman => Yakuman > 0;
}

/// <summary>The yaku of Japanese riichi mahjong, with the usual han (closed / open).</summary>
public static class RiichiYaku
{
    // 1 han
    public static readonly YakuInfo Riichi = new("Riichi", 1, 0);
    public static readonly YakuInfo DoubleRiichi = new("Double Riichi", 2, 0);
    public static readonly YakuInfo Ippatsu = new("Ippatsu", 1, 0);
    public static readonly YakuInfo MenzenTsumo = new("Menzen Tsumo", 1, 0);
    public static readonly YakuInfo Pinfu = new("Pinfu", 1, 0);
    public static readonly YakuInfo Iipeikou = new("Iipeikou", 1, 0);
    public static readonly YakuInfo Tanyao = new("Tanyao", 1, 1);
    public static readonly YakuInfo SeatWind = new("Seat Wind", 1, 1);
    public static readonly YakuInfo RoundWind = new("Round Wind", 1, 1);
    public static readonly YakuInfo WhiteDragon = new("White Dragon", 1, 1);
    public static readonly YakuInfo GreenDragon = new("Green Dragon", 1, 1);
    public static readonly YakuInfo RedDragon = new("Red Dragon", 1, 1);
    public static readonly YakuInfo Haitei = new("Haitei", 1, 1);
    public static readonly YakuInfo Houtei = new("Houtei", 1, 1);
    public static readonly YakuInfo Rinshan = new("Rinshan Kaihou", 1, 1);
    public static readonly YakuInfo Chankan = new("Chankan", 1, 1);

    // 2 han
    public static readonly YakuInfo Chiitoitsu = new("Chiitoitsu", 2, 0);
    public static readonly YakuInfo SanshokuDoujun = new("Sanshoku Doujun", 2, 1);
    public static readonly YakuInfo Ittsu = new("Ittsu", 2, 1);
    public static readonly YakuInfo Chanta = new("Chanta", 2, 1);
    public static readonly YakuInfo Toitoi = new("Toitoi", 2, 2);
    public static readonly YakuInfo Sanankou = new("Sanankou", 2, 2);
    public static readonly YakuInfo SanshokuDoukou = new("Sanshoku Doukou", 2, 2);
    public static readonly YakuInfo Sankantsu = new("Sankantsu", 2, 2);
    public static readonly YakuInfo Honroutou = new("Honroutou", 2, 2);
    public static readonly YakuInfo Shousangen = new("Shousangen", 2, 2);

    // 3 han and more
    public static readonly YakuInfo Honitsu = new("Honitsu", 3, 2);
    public static readonly YakuInfo Junchan = new("Junchan", 3, 2);
    public static readonly YakuInfo Ryanpeikou = new("Ryanpeikou", 3, 0);
    public static readonly YakuInfo Chinitsu = new("Chinitsu", 6, 5);

    /// <summary>A mangan when the rules play it (EMA, WRC); it doesn't add to other yaku.</summary>
    public static readonly YakuInfo Renhou = new("Renhou", 5, 0);

    /// <summary>Nagashi mangan, when the rules count it as a win: recorded as a mangan tsumo.</summary>
    public static readonly YakuInfo NagashiMangan = new("Nagashi Mangan", 5, 0);

    // Yakuman
    public static readonly YakuInfo Kokushi = new("Kokushi Musou", 13, 0, 1);
    public static readonly YakuInfo Kokushi13 = new("Kokushi Musou 13-sided wait", 13, 0, 2);
    public static readonly YakuInfo Suuankou = new("Suuankou", 13, 0, 1);
    public static readonly YakuInfo SuuankouTanki = new("Suuankou Tanki", 13, 0, 2);
    public static readonly YakuInfo Daisangen = new("Daisangen", 13, 13, 1);
    public static readonly YakuInfo Shousuushii = new("Shousuushii", 13, 13, 1);
    public static readonly YakuInfo Daisuushii = new("Daisuushii", 13, 13, 2);
    public static readonly YakuInfo Tsuuiisou = new("Tsuuiisou", 13, 13, 1);
    public static readonly YakuInfo Ryuuiisou = new("Ryuuiisou", 13, 13, 1);
    public static readonly YakuInfo Chinroutou = new("Chinroutou", 13, 13, 1);
    public static readonly YakuInfo Suukantsu = new("Suukantsu", 13, 13, 1);
    public static readonly YakuInfo Chuuren = new("Chuuren Poutou", 13, 0, 1);
    public static readonly YakuInfo JunseiChuuren = new("Junsei Chuuren Poutou", 13, 0, 2);
    public static readonly YakuInfo Tenhou = new("Tenhou", 13, 0, 1);
    public static readonly YakuInfo Chiihou = new("Chiihou", 13, 0, 1);

    // Local yaku, 1 han
    public static readonly YakuInfo TsubameGaeshi = new("Tsubame Gaeshi", 1, 1);
    public static readonly YakuInfo Kanburi = new("Kanburi", 1, 1);
    public static readonly YakuInfo ShiiaruRaotai = new("Shiiaru Raotai", 0, 1);

    // Local yaku, 2 han and more
    public static readonly YakuInfo Uumensai = new("Uumensai", 2, 2);
    public static readonly YakuInfo Sanrenkou = new("Sanrenkou", 2, 2);
    public static readonly YakuInfo IsshokuSanjun = new("Isshoku Sanjun", 3, 2);
    public static readonly YakuInfo IipinMooyue = new("Iipin Mooyue", 5, 5);
    public static readonly YakuInfo ChuupinRaoyui = new("Chuupin Raoyui", 5, 5);

    // Local yakuman
    public static readonly YakuInfo Daisharin = new("Daisharin", 13, 0, 1);
    public static readonly YakuInfo Daichikurin = new("Daichikurin", 13, 0, 1);
    public static readonly YakuInfo Daisuurin = new("Daisuurin", 13, 0, 1);
    public static readonly YakuInfo IshiNoUeNiMoSannen = new("Ishi no Ue ni mo Sannen", 13, 0, 1);
    public static readonly YakuInfo Daichisei = new("Daichisei", 13, 0, 2);
    public static readonly YakuInfo Suurenkou = new("Suurenkou", 13, 13, 1);
    public static readonly YakuInfo IsshokuSuujun = new("Isshoku Suujun", 13, 0, 1);
    public static readonly YakuInfo Hyakumangoku = new("Hyakumangoku", 13, 13, 1);
    public static readonly YakuInfo BeniKujaku = new("Beni Kujaku", 13, 13, 1);

    /// <summary>Dora, ura dora, red fives and Norths set aside: han, but not yaku (a hand needs a yaku besides them).</summary>
    public const string Dora = "Dora";
    public const string UraDora = "Ura Dora";
    public const string RedFive = "Red Five";

    /// <summary>Three players: a North set aside (nukidora).</summary>
    public const string NorthDora = "North Dora";

    /// <summary>The local yaku, each with the setting that turns it on, by what they are worth.</summary>
    public static IReadOnlyList<(LocalYaku Setting, YakuInfo Yaku)> Local { get; } =
    [
        (LocalYaku.TsubameGaeshi, TsubameGaeshi), (LocalYaku.Kanburi, Kanburi), (LocalYaku.ShiiaruRaotai, ShiiaruRaotai),
        (LocalYaku.Uumensai, Uumensai), (LocalYaku.Sanrenkou, Sanrenkou), (LocalYaku.IsshokuSanjun, IsshokuSanjun),
        (LocalYaku.IipinMooyue, IipinMooyue), (LocalYaku.ChuupinRaoyui, ChuupinRaoyui),
        (LocalYaku.Daisharin, Daisharin), (LocalYaku.Daichikurin, Daichikurin), (LocalYaku.Daisuurin, Daisuurin),
        (LocalYaku.IshiNoUeNiMoSannen, IshiNoUeNiMoSannen), (LocalYaku.Suurenkou, Suurenkou), (LocalYaku.IsshokuSuujun, IsshokuSuujun),
        (LocalYaku.Hyakumangoku, Hyakumangoku), (LocalYaku.BeniKujaku, BeniKujaku), (LocalYaku.Daichisei, Daichisei),
    ];

    /// <summary>The local yaku these rules play.</summary>
    public static IEnumerable<YakuInfo> LocalOf(JapaneseSettings settings) =>
        Local.Where(l => settings.LocalYaku.HasFlag(l.Setting)).Select(l => l.Yaku);

    /// <summary>Every yaku but the local ones, in the order a score lists them.</summary>
    public static IReadOnlyList<YakuInfo> All { get; } =
    [
        Riichi, DoubleRiichi, Ippatsu, MenzenTsumo, Pinfu, Iipeikou, Tanyao, SeatWind, RoundWind,
        WhiteDragon, GreenDragon, RedDragon, Haitei, Houtei, Rinshan, Chankan,
        Chiitoitsu, SanshokuDoujun, Ittsu, Chanta, Toitoi, Sanankou, SanshokuDoukou, Sankantsu, Honroutou, Shousangen,
        Honitsu, Junchan, Ryanpeikou, Chinitsu, Renhou,
        Kokushi, Kokushi13, Suuankou, SuuankouTanki, Daisangen, Shousuushii, Daisuushii, Tsuuiisou, Ryuuiisou,
        Chinroutou, Suukantsu, Chuuren, JunseiChuuren, Tenhou, Chiihou,
    ];
}
