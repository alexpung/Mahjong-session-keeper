using MahjongSessionKeeper.Domain.Rules.Japanese;
using MahjongSessionKeeper.Domain.Rules.Japanese.Scoring;

namespace MahjongSessionKeeper.App.Services;

/// <summary>The local yaku in words: what each needs and what it is worth.</summary>
public static class LocalYakuText
{
    /// <summary>The app's own short wording of each one's condition, by its recorded name.</summary>
    public static IReadOnlyDictionary<string, (string English, string Chinese, string Japanese)> Descriptions { get; } = new Dictionary<string, (string, string, string)>
    {
        ["Tsubame Gaeshi"] = ("Won on the discard another player declares riichi with.", "和別家宣告立直時打出的牌。", "他家のリーチ宣言牌でロン和了。"),
        ["Kanburi"] = ("Won on the tile another player discards right after a kong.", "和別家開槓補牌後打出的牌。", "他家がカンをした直後の捨て牌でロン和了。"),
        ["Shiiaru Raotai"] = ("Four called sets and a wait on the pair. A concealed kong breaks it.", "四組全部副露，單騎聽牌和牌。有暗槓則不計。", "4面子すべてを鳴いて裸単騎で和了。暗槓があると付きません。"),
        ["Uumensai"] = ("Characters, Dots, Bamboo, winds and dragons all in one hand.", "手牌齊備萬子、筒子、索子、風牌及三元牌。", "萬子・筒子・索子・風牌・三元牌をすべて使う。"),
        ["Sanrenkou"] = ("Pungs or kongs of three numbers in a row in one suit.", "同一花色三組數字相連的刻子或槓。", "同じ色で数の連続する刻子（槓子）3組。"),
        ["Isshoku Sanjun"] = ("Three identical chows (same suit, same numbers). Counts instead of Iipeikou.", "三組完全相同的順子。取代一盃口。", "同じ順子3組（同じ色・同じ数）。一盃口の代わりに数えます。"),
        ["Iipin Mooyue"] = ("Self-drawn on the last tile of the wall, and it is the 1 Dots. Counts instead of Haitei.", "摸牌牆最後一張自摸，而且是一筒。取代海底摸月。", "山の最後の牌の一筒でツモ和了。海底摸月の代わりに数えます。"),
        ["Chuupin Raoyui"] = ("Won on the last discard of the hand, and it is the 9 Dots. Counts instead of Houtei.", "和最後一張打出的牌，而且是九筒。取代河底撈魚。", "最後の捨て牌の九筒でロン和了。河底撈魚の代わりに数えます。"),
        ["Daisharin"] = ("The pairs 2 to 8 of Dots, closed.", "門前筒子二至八各一對。", "門前で筒子の二〜八を2枚ずつ。"),
        ["Daichikurin"] = ("The pairs 2 to 8 of Bamboo, closed.", "門前索子二至八各一對。", "門前で索子の二〜八を2枚ずつ。"),
        ["Daisuurin"] = ("The pairs 2 to 8 of Characters, closed.", "門前萬子二至八各一對。", "門前で萬子の二〜八を2枚ずつ。"),
        ["Ishi no Ue ni mo Sannen"] = ("Double riichi, then a win on the last tile of the wall or the last discard.", "雙立直後，以海底摸月或河底撈魚和牌。", "ダブル立直をして、海底摸月か河底撈魚で和了。"),
        ["Daichisei"] = ("Seven pairs, one of each wind and dragon. Counts instead of Tsuuiisou.", "七種字牌各一對的七對子。取代字一色。", "字牌7種の七対子。字一色の代わりに数えます。"),
        ["Suurenkou"] = ("Pungs or kongs of four numbers in a row in one suit.", "同一花色四組數字相連的刻子或槓。", "同じ色で数の連続する刻子（槓子）4組。"),
        ["Isshoku Suujun"] = ("Four identical chows, closed.", "門前四組完全相同的順子。", "門前で同じ順子4組。"),
        ["Hyakumangoku"] = ("Only Characters, whose numbers add up to 100 or more. All four tiles of a kong count.", "全手萬子，數字總和達 100 或以上。槓的四張牌都計算。", "萬子だけで、数の合計が100以上。槓子は4枚とも数えます。"),
        ["Beni Kujaku"] = ("Four pungs or kongs and a pair of only the 1, 5, 7 and 9 Bamboo and the Red Dragon.", "只用索子一、五、七、九及紅中組成四組刻子（或槓）加雀頭。", "索子の一・五・七・九と中だけで、刻子（槓子）4組と雀頭。"),
    };

    /// <summary>"3 han, 2 open", "Yakuman, closed only".</summary>
    public static string Worth(Lang L, YakuInfo y, bool doubleYakuman)
    {
        if (!y.IsYakuman) return RiichiText.YakuHan(L, y.ClosedHan, y.OpenHan);
        return RiichiText.Yakuman(L, doubleYakuman ? y.Yakuman : 1);
    }

    /// <summary>The local yaku played, those worth the same together.</summary>
    public static IReadOnlyList<Rule> Rules(Lang L, JapaneseSettings settings) =>
    [
        .. RiichiYaku.LocalOf(settings).GroupBy(y => Worth(L, y, settings.DoubleYakuman)).Select(g => new Rule(TournamentText.Plain(g.Key), L.H(
            string.Join(", ", g.Select(y => y.Name)),
            string.Join("、", g.Select(y => Translations.Chinese(y.Name))),
            string.Join("、", g.Select(y => Translations.Japanese(y.Name)))))),
    ];
}
