using MahjongSessionKeeper.App.Forms;
using MahjongSessionKeeper.Domain.Rules;
using MahjongSessionKeeper.Domain.Rules.Custom;
using MahjongSessionKeeper.Domain.Rules.Japanese;
using MahjongSessionKeeper.Domain.Rules.ZungJung;
using MahjongSessionKeeper.Domain.Rules.ZungJung.Scoring;
using MahjongSessionKeeper.Domain.Tournaments;
using Microsoft.AspNetCore.Components;

namespace MahjongSessionKeeper.App.Services;

/// <summary>One rule of a table: what it is about and how it is played. Without a name, a sentence of its own.</summary>
public readonly record struct Rule(MarkupString? Name, MarkupString Value);

/// <param name="Written">The organizer's own words, a line each.</param>
public sealed record RuleGroup(MarkupString Title, IReadOnlyList<Rule> Rules, bool Written = false);

/// <summary>Every setting of a game in words, for the players.</summary>
public static class RulesText
{
    /// <summary>"Japanese (Riichi) · EMA": the ruleset, and the preset when the settings are exactly that.</summary>
    public static MarkupString Title(Lang L, RulesetSettings settings)
    {
        if (settings is CustomSettings own) return TournamentText.Plain(own.Name);
        var name = L.H(Rulesets.Get(settings.Kind).Name);
        if (settings is not JapaneseSettings j) return name;
        var preset = JapaneseForm.PresetOf(j) is { } p ? TournamentText.Plain(RiichiText.PresetName(L, p)) : L.H("custom rules", "自訂規則", "カスタムルール");
        var three = j.ThreePlayers ? L.H("three players", "三人", "3麻").Value + " · " : "";
        return new($"{name.Value} · {three}{preset.Value}");
    }

    /// <summary>The rules in groups; a tournament's own rules come first.</summary>
    /// <param name="screen">For a screen nobody can scroll: long texts are cut into parts that fit.</param>
    public static IReadOnlyList<RuleGroup> Groups(Lang L, RulesetSettings settings, TournamentRules? tournament = null, bool screen = false)
    {
        var game = settings switch
        {
            JapaneseSettings j => Riichi(L, j),
            ZungJungSettings z => ZungJung(L, z),
            CustomSettings c => Custom(L, c, screen),
            _ => [],
        };
        return tournament is null ? game
            : [new(L.H("Tournament", "賽制", "大会"), [.. TournamentText.Summary(L, tournament).Select(line => new Rule(null, line))]), .. game];
    }

    private static IReadOnlyList<RuleGroup> Custom(Lang L, CustomSettings s, bool screen)
    {
        List<Rule> points = [];
        if (s.StartingScore != 0) points.Add(new(L.H("Starting score", "起始分數", "開始時の点数"), Number(s.StartingScore)));
        points.Add(new(L.H("Final scores", "最終分數", "最終得点"), L.H("Entered by a judge after the game", "牌局後由裁判輸入", "対局後に審判が入力")));

        points.Add(new(L.H("Tied on points", "同分", "同点"), s.SplitTies ? L.H("They share the place", "名次相同", "同順位") : L.H("The seat that dealt first is ahead", "先做莊者名次較前", "起家に近い方が上位")));

        var parts = screen ? ScreenParts(s.Description) : s.Description.Length == 0 ? [] : [s.Description.Split('\n')];
        List<RuleGroup> groups = [];
        for (var i = 0; i < parts.Count; i++)
        {
            var of = parts.Count > 1 ? $" {i + 1}/{parts.Count}" : "";
            groups.Add(new(L.H("How it is played" + of, "玩法" + of, "遊び方" + of), [.. parts[i].Select(line => new Rule(null, TournamentText.Plain(line.TrimEnd())))], Written: true));
        }
        if (groups.Count == 0) groups.Add(new(L.H("How it is played", "玩法", "遊び方"), [new(null, L.H("Ask the organizer for the rules.", "請向主辦查詢規則。", "ルールは主催者に確認してください。"))]));
        return [.. groups, new(L.H("Points", "點數", "点数"), points)];
    }

    /// <summary>What fits beside the entry code on the big screen, the smaller of its two places.</summary>
    private const int ScreenLines = 11;
    private const int ScreenWidth = 58;

    /// <summary>A text in parts of at most <see cref="ScreenLines"/> lines as the screen breaks them.</summary>
    public static IReadOnlyList<IReadOnlyList<string>> ScreenParts(string text)
    {
        List<IReadOnlyList<string>> parts = [];
        List<string> part = [];
        var used = 0;
        foreach (var line in text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).SelectMany(Pieces))
        {
            var lines = (Width(line) + ScreenWidth - 1) / ScreenWidth;
            if (used + lines > ScreenLines && part.Count > 0)
            {
                parts.Add(part);
                (part, used) = ([], 0);
            }
            part.Add(line);
            used += lines;
        }
        if (part.Count > 0) parts.Add(part);
        return parts;
    }

    /// <summary>A paragraph too long for one part, cut after a sentence or a word.</summary>
    private static IEnumerable<string> Pieces(string line)
    {
        const int most = ScreenWidth * (ScreenLines - 1);
        while (Width(line) > most)
        {
            var (end, width) = (0, 0);
            while (width + Wide(line[end]) <= most) width += Wide(line[end++]);
            var sentence = line.LastIndexOfAny(['.', '。', '！', '？', '!', '?', ';', '；'], end - 1) + 1;
            var cut = sentence > end / 2 ? sentence : line.LastIndexOf(' ', end - 1) is var space && space > end / 2 ? space : end;
            if (char.IsLowSurrogate(line[cut])) cut--;
            yield return line[..cut].TrimEnd();
            line = line[cut..].TrimStart();
        }
        if (line.Length > 0) yield return line;
    }

    private static int Width(string text) => text.Sum(Wide);

    /// <summary>Chinese and Japanese characters are twice as wide as Latin ones.</summary>
    private static int Wide(char c) => c >= '\u2E80' && !char.IsLowSurrogate(c) ? 2 : 1;

    private static RuleGroup[] Riichi(Lang L, JapaneseSettings s)
    {
        List<Rule> game = [new(L.H("Players", "人數", "人数"), s.ThreePlayers ? L.H("Three", "三人", "3人") : L.H("Four", "四人", "4人")), Length(L, s)];
        if (s.Length is RoundLimit)
        {
            game.Add(new(L.H("Extra round if nobody has enough points", "無人達標時延長", "延長（西入など）"), s.PlayOnUntilReturnScore
                ? L.H($"Yes, until someone has {s.TargetScore:N0} and the dealer loses the deal", $"有，直至有人達到 {s.TargetScore:N0} 點而莊家下莊", $"あり（{s.TargetScore:N0}点に届き、親が流れるまで）")
                : No(L)));
            game.Add(new(L.H("Last dealer in first place wins or is ready", "最後一局莊家排第一並和牌或聽牌", "オーラスの親がトップで和了・聴牌"), !s.DealerMayEndInLead
                ? L.H("Play goes on", "繼續打", "続行")
                : s.PlayOnUntilReturnScore
                    ? L.H($"Game ends, with {s.TargetScore:N0} or more, in the extra round too", $"達 {s.TargetScore:N0} 點即結束，延長圈亦然", $"{s.TargetScore:N0}点以上なら終了（延長戦の親も）")
                    : L.H("Game ends", "對局結束", "終了（アガリやめ）")));
        }
        game.Add(BelowZero(L, s));
        game.Add(new(L.H("Riichi with less than 1,000 points", "不足 1,000 點時立直", "1,000点未満でのリーチ"), s.AllowNegativeScores ? Allowed(L) : NotAllowed(L)));

        List<Rule> points =
        [
            new(L.H("Starting points", "起始點數", "持ち点"), Number(s.StartingScore)),
            new(L.H("Return score", "返點", "返し点"), Number(s.ReturnScore)),
        ];
        if (s.Oka != 0) points.Add(new(L.H("Oka, to first place", "頭名獎勵", "オカ（トップへ）"), TournamentText.Plain(RiichiText.Points(s.Oka / 100))));
        points.Add(new(s.ThreePlayers ? L.H("Uma, 1st to 3rd", "順位點（第一至第三）", "ウマ（1位～3位）") : L.H("Uma, 1st to 4th", "順位點（第一至第四）", "ウマ（1位～4位）"), s.UmaLarge == 0 && s.UmaSmall == 0 ? None(L)
            : TournamentText.Plain(s.ThreePlayers ? $"+{s.UmaLarge} / 0 / −{s.UmaLarge}" : $"+{s.UmaLarge} / +{s.UmaSmall} / −{s.UmaSmall} / −{s.UmaLarge}")));
        points.Add(new(L.H("Tied on points", "同分", "同点"), s.SplitTies
            ? L.H("They share the place and the uma", "名次相同，平分順位點", "同順位とし、ウマを分け合う")
            : L.H("The seat that dealt first is ahead", "先做莊者名次較前", "起家に近い方が上位")));
        points.Add(new(L.H("Riichi sticks left at the end", "終局時剩餘的立直棒", "終局時の供託"), s.LeftoverSticksToFirst
            ? L.H("Go to first place", "歸頭名", "トップへ")
            : L.H("Go to nobody", "不歸任何人", "誰にも入らない")));

        return
        [
            new(L.H("The game", "對局", "対局"), game),
            new(L.H("Points", "點數", "点数"), points),
            new(L.H("Scoring a hand", "手牌計分", "和了の計算"),
            [
                new(L.H("Red fives", "赤五", "赤ドラ"), s.RedFives switch
                {
                    0 => None(L),
                    2 when s.ThreePlayers => L.H("2: a 5 Dots and a 5 Bamboo", "2 隻：五筒及五索各一", "2枚（五筒・五索 各1枚）"),
                    4 when s.ThreePlayers => L.H("4: two 5 Dots and two 5 Bamboo", "4 隻：五筒及五索各二", "4枚（五筒・五索 各2枚）"),
                    3 => L.H("3, one in each suit", "3 隻，每門一隻", "3枚（各色1枚）"),
                    4 => L.H("4, two of them 5 Dots", "4 隻，其中兩隻五筒", "4枚（赤五筒2枚）"),
                    var n => L.H($"{n}", $"{n} 隻", $"{n}枚"),
                }),
                .. !s.ThreePlayers ? Array.Empty<Rule>() :
                [
                    new(L.H("North", "北", "北"), L.H("Set aside: a dora each. A set of them in the hand has no value", "可拔出，每張計一隻寶牌；留在手中作刻子則無役", "抜きドラ（1枚につきドラ1）。手牌の刻子はオタ風")),
                    new(L.H("Tiles left out, and calls", "不用的牌及鳴牌", "使わない牌・鳴き"), L.H("No 2 to 8 Characters, no chi", "不用二至八萬，不可吃牌", "二萬～八萬なし、チーなし")),
                ],
                new(L.H("Tanyao with an open hand (kuitan)", "副露斷么九（食斷）", "喰いタン"), YesNo(L, s.OpenTanyao)),
                new(L.H("4 han 30 fu and 3 han 60 fu", "4 番 30 符及 3 番 60 符", "4翻30符・3翻60符"), s.KiriageMangan
                    ? L.H("Mangan (kiriage)", "滿貫（切上滿貫）", "満貫（切り上げ）")
                    : L.H("Counted as they are", "照計，不切上", "切り上げなし")),
                new(L.H("13 han or more", "13 番或以上", "13翻以上"), s.KazoeYakuman
                    ? L.H("Yakuman (kazoe)", "役滿（累計役滿）", "数え役満")
                    : L.H("Sanbaiman", "三倍滿", "三倍満")),
                new(L.H("Double yakuman for special waits", "特殊聽牌雙倍役滿", "特殊待ちのダブル役満"), YesNo(L, s.DoubleYakuman)),
                new(L.H("Several yakuman in one hand", "同一手牌有多個役滿", "役満の複合"), s.StackYakuman
                    ? L.H("Add up", "可疊加", "あり")
                    : L.H("Only the highest counts", "只計最高一個", "なし（最高の1つだけ）")),
                new(L.H("Pao: feeding the last set of a yakuman", "包牌：打出役滿的最後一組", "包（責任払い）"), Pao(L, s)),
                new(L.H("Renhou", "人和", "人和"), s.Renhou ? L.H("Mangan", "滿貫", "満貫") : NotPlayed(L)),
                new(L.H("Pair of your seat and round wind", "連風牌對子", "連風牌の雀頭"), s.DoubleWindPairFourFu ? L.H("4 fu", "4 符", "4符") : L.H("2 fu", "2 符", "2符")),
            ]),
            .. s.LocalYaku == LocalYaku.None ? Array.Empty<RuleGroup>() : [new(L.H("Local yaku", "地方役", "ローカル役"), LocalYakuText.Rules(L, s))],
            .. s.Chips is not { } chips ? Array.Empty<RuleGroup>() : [new(L.H("Chips (shuugi)", "祝儀", "チップ（祝儀）"), Chips(L, s, chips))],
            new(L.H("Wins and draws", "和牌與流局", "和了と流局"),
            [
                new(s.ThreePlayers ? L.H("Both others win on one discard", "一炮雙響", "ダブロン") : L.H("Two or three win on one discard", "一炮多響", "ダブロン・トリロン"), s.MultipleRon switch
                {
                    MultipleRon.HeadBump => L.H("Only the first in turn (head bump)", "截和：只有首位和牌", "頭ハネ（1人のみ）"),
                    MultipleRon.AllWin => L.H("All win; honba and sticks to the first in turn", "全部和牌，本場及立直棒歸首位", "全員和了・積み棒と供託は上家取り"),
                    MultipleRon.AllWinHonbaEach => L.H("All win, with honba for each; sticks to the first in turn", "全部和牌，各收本場，立直棒歸首位", "全員和了・本場は全員、供託は上家取り"),
                    _ => L.H("All win, with honba for each and own riichi stick back", "全部和牌，各收本場，取回自己的立直棒", "全員和了・本場は全員、自分のリーチ棒は戻る"),
                }),
                .. s.ThreePlayers || s.MultipleRon == MultipleRon.HeadBump ? Array.Empty<Rule>() :
                [
                    new(L.H("Three win on one discard", "三家和", "三家和"), s.ThreeRonsAbort ? L.H("Abortive draw", "途中流局", "途中流局") : L.H("All win", "全部和牌", "全員和了")),
                ],
                .. !s.ThreePlayers ? Array.Empty<Rule>() :
                [
                    new(L.H("Tsumo", "自摸", "ツモ"), s.Table == RiichiTable.ThreeTsumoLoss
                        ? L.H("Tsumo loss: nobody pays the missing North player's share", "有自摸損：無人代付北家的份", "ツモ損有：北家の分は誰も払わない")
                        : L.H("No tsumo loss: the two who pay split the missing North player's share", "無自摸損：北家的份由付點的兩家平分", "ツモ損無：北家の分は2人で折半")),
                ],
                new(L.H("Honba", "本場", "本場"), s.ThreePlayers ? HonbaText(L, s.HonbaRon, s.HonbaTsumo) : L.H($"{s.HonbaRon} each", $"每本場 {s.HonbaRon} 點", $"1本場{s.HonbaRon}点")),
                new(L.H("Not ready at a draw", "流局時沒有聽牌", "ノーテン罰符"), L.H($"{s.NotenPayment:N0} in all", $"合共 {s.NotenPayment:N0} 點", $"場に{s.NotenPayment:N0}点")),
                new(L.H("Nagashi mangan", "流局滿貫", "流し満貫"), !s.NagashiMangan ? NotPlayed(L) : s.NagashiAsWin
                    ? L.H("Counts as a mangan tsumo", "當滿貫自摸和牌", "満貫ツモ和了扱い")
                    : L.H("Paid a mangan, still a draw", "收滿貫，仍當流局", "流局扱い・満貫払い")),
                new(L.H("Abortive draws", "途中流局", "途中流局"), s.AbortiveDraws
                    ? s.ThreePlayers ? L.H("Nine terminals, four kans", "九種九牌、四槓散了", "九種九牌・四槓散了") : L.H("Nine terminals, four winds, four riichi, four kans", "九種九牌、四風連打、四家立直、四槓散了", "九種九牌・四風連打・四家立直・四槓散了")
                    : NotPlayed(L)),
            ]),
        ];
    }

    private static Rule[] Chips(Lang L, JapaneseSettings s, ChipRules c) =>
    [
        new(L.H("Ippatsu", "一發", "一発"), L.H("1 chip", "1 枚", "1枚")),
        new(L.H("Ura dora", "裏寶牌", "裏ドラ"), L.H("1 chip each", "每張 1 枚", "1つにつき1枚")),
        .. s.RedFives == 0 ? Array.Empty<Rule>() : [new(L.H("Red fives", "赤五", "赤ドラ"), RedFiveChipsText(L, c.RedFives))],
        new(L.H("Yakuman", "役滿", "役満"), YakumanChips(L, c.YakumanRon, c.YakumanTsumo)),
        .. !s.KazoeYakuman || c is { YakumanRon: 0, YakumanTsumo: 0 } ? Array.Empty<Rule>() :
            [new(L.H("Kazoe yakuman", "累計役滿", "数え役満"), c.Kazoe ? L.H("Earns yakuman chips", "計役滿祝儀", "役満祝儀あり") : L.H("No yakuman chips", "不計役滿祝儀", "役満祝儀なし"))],
        new(L.H("Taking a player below zero", "令玩家跌穿零", "トビ賞"), c.Bust == 0 ? None(L) : BustChips(L, c.Bust)),
        new(L.H("Who pays", "誰付", "支払い"), L.H("The discarder; on a tsumo, each player in full", "出銃者；自摸則每人各付全數", "放銃者。ツモは全員が同じ枚数")),
        new(L.H("Each chip in the result", "每枚計入結果", "1枚の価値"), ChipWorth(L, c.Value)),
    ];

    public static MarkupString RedFiveChipsText(Lang L, RedFiveChips red) => red switch
    {
        RedFiveChips.None => None(L),
        RedFiveChips.ClosedHand => L.H("1 chip each, closed hand only", "每張 1 枚，限門前", "1枚ずつ（門前のみ）"),
        _ => L.H("1 chip each, open hands too", "每張 1 枚，副露亦計", "1枚ずつ（鳴きあり）"),
    };

    public static MarkupString YakumanChips(Lang L, int ron, int tsumo) => ron == 0 && tsumo == 0 ? None(L)
        : L.H($"{ron} on a ron, {tsumo} from each on a tsumo", $"榮和 {ron} 枚，自摸每人 {tsumo} 枚", $"ロン{ron}枚・ツモ{tsumo}枚オール");

    public static MarkupString BustChips(Lang L, int chips) =>
        L.H(chips == 1 ? "1 chip to the winner" : $"{chips} chips to the winner", $"付和牌者 {chips} 枚", $"和了者へ{chips}枚");

    public static MarkupString ChipWorth(Lang L, int points) => points == 0
        ? L.H("Counted only, not in the result", "只計數目，不計入結果", "枚数のみ（結果に含めない）")
        : L.H($"{points:N0} points", $"{points:N0} 點", $"{points:N0}点");

    /// <summary>"300 on a ron, 100 from each on a tsumo", for each honba.</summary>
    public static MarkupString HonbaText(Lang L, int ron, int tsumo) =>
        L.H($"{ron:N0} on a ron, {tsumo:N0} from each on a tsumo", $"榮和 {ron:N0} 點，自摸每人 {tsumo:N0} 點", $"ロン{ron:N0}点・ツモ{tsumo:N0}点ずつ");

    /// <summary>"Daisangen, daisuushii: liable for that yakuman and all honba".</summary>
    private static MarkupString Pao(Lang L, JapaneseSettings s)
    {
        if (s.Pao == PaoRule.None) return NotPlayed(L);
        var (en, zh, ja) = s.PaoFourKans ? ("Daisangen, daisuushii, suukantsu", "大三元、大四喜、四槓子", "大三元・大四喜・四槓子") : ("Daisangen, daisuushii", "大三元、大四喜", "大三元・大四喜");
        var whole = s.Pao == PaoRule.WholeHand;
        return s.PaoPaysHonba
            ? L.H($"{en}: liable for {(whole ? "the whole hand" : "that yakuman")} and the honba", $"{zh}：負責{(whole ? "整手牌" : "該役滿")}及本場", $"{ja}：{(whole ? "手牌全体" : "その役満")}と積み棒を負担")
            : L.H($"{en}: liable for {(whole ? "the whole hand" : "that yakuman")}, honba as usual", $"{zh}：負責{(whole ? "整手牌" : "該役滿")}，本場照常付", $"{ja}：{(whole ? "手牌全体" : "その役満")}を負担、積み棒は通常どおり");
    }

    private static RuleGroup[] ZungJung(Lang L, ZungJungSettings s) =>
    [
        new(L.H("The game", "對局", "対局"),
        [
            Length(L, s),
            new(L.H("Starting chips", "起始籌碼", "持ち点"), Number(s.StartingScore)),
            BelowZero(L, s),
            new(L.H("Tied on chips at the end", "終局時同分", "終局時に同点"), s.SplitTies ? L.H("They share the place", "名次相同", "同順位") : L.H("The seat that dealt first is ahead", "先做莊者名次較前", "起家に近い方が上位")),
        ]),
        new(L.H("Payment", "付分", "支払い"),
        [
            new(L.H("Self-drawn win", "自摸", "ツモ和了"), L.H("Everyone pays the hand value", "三家各付全數", "3人とも全額を支払う")),
            new(L.H("Win on a discard", "食出銃", "ロン和了"), s.DiscardPayout == DiscardPayout.EveryonePaysSame
                ? L.H("Everyone pays the hand value", "三家各付全數", "3人とも全額を支払う")
                : L.H($"Everyone pays up to {s.DiscardCap}; the discarder pays the rest for all", $"每家最多付 {s.DiscardCap} 分，餘數全由出銃者付", $"各自{s.DiscardCap}点まで、超えた分は放銃者がまとめて支払う")),
        ]),
        new(L.H("Scoring a hand", "手牌計分", "和了の計算"),
        [
            new(L.H("Chicken hand (no patterns)", "雞和（沒有番種）", "雞和（役なしの和了）"), s.ChickenHandValue switch
            {
                null => NotAllowed(L),
                1 => L.H("1 point", "1 分", "1点"),
                var v => L.H($"{v} points", $"{v} 分", $"{v}点"),
            }),
            new(L.H("Most without a limit pattern", "沒有滿貫番種時的上限", "役満なしの上限"), L.H($"{ZungJungScorer.Limit} points", $"{ZungJungScorer.Limit} 分", $"{ZungJungScorer.Limit}点")),
            new(L.H("With a limit pattern", "有滿貫番種時", "役満があるとき"), L.H("Only the highest one counts", "只計最高的一個", "一番高い1つだけを数える")),
        ]),
    ];

    private static Rule Length(Lang L, RulesetSettings s) => new(L.H("Length", "長度", "長さ"), s.Length switch
    {
        TimeLimit t => TournamentText.Length(L, t.Minutes),
        RoundLimit { Rounds: var n } when s is JapaneseSettings => n switch
        {
            JapaneseSettings.EastOnly => L.H("East round only", "東風戰", "東風戦"),
            JapaneseSettings.EastSouth => L.H("East and South", "東南戰", "東南戦"),
            _ => L.H($"{n} rounds", $"{n} 圈", $"{n}場"),
        },
        RoundLimit r => L.H(RoundLimit.Describe(r.Rounds)),
        _ => default,
    });

    private static Rule BelowZero(Lang L, RulesetSettings s) => new(L.H("A player goes below zero", "有玩家跌穿零", "持ち点がマイナス"), s.AllowNegativeScores
        ? L.H("Play goes on", "繼續打", "続行")
        : L.H("Game ends", "對局結束", "終了（トビ）"));

    private static MarkupString Number(int n) => new(n.ToString("N0"));
    private static MarkupString YesNo(Lang L, bool on) => on ? L.H("Yes", "有", "あり") : No(L);
    private static MarkupString No(Lang L) => L.H("No", "無", "なし");
    private static MarkupString None(Lang L) => L.H("None", "無", "なし");
    private static MarkupString NotPlayed(Lang L) => L.H("Not played", "不採用", "なし");
    private static MarkupString Allowed(Lang L) => L.H("Allowed", "可以", "可");
    private static MarkupString NotAllowed(Lang L) => L.H("Not allowed", "不可以", "不可");
}
