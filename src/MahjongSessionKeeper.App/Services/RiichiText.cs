using MahjongSessionKeeper.Domain.Rules.Japanese;
using MahjongSessionKeeper.Domain.Sessions;
using Microsoft.AspNetCore.Components;

namespace MahjongSessionKeeper.App.Services;

/// <summary>Wording for riichi scores: han and fu, the limit hands, draws.</summary>
public static class RiichiText
{
    /// <summary>"3 han 40 fu", "Mangan (5 han)", "Double yakuman". With both languages, all the Chinese, then all the English.</summary>
    public static string HanFu(Lang L, RiichiValue value, JapaneseSettings settings)
    {
        var (en, zh, ja) = HanFuWords(value, settings);
        return L.T(en, zh, ja);
    }

    private static (string En, string Zh, string Ja) HanFuWords(RiichiValue value, JapaneseSettings settings)
    {
        var (name, worth) = Words(value, settings);
        if (name is not { } n) return worth!.Value;
        return worth is { } c ? (With(n.En, c.En), With(n.Zh, c.Zh), With(n.Ja, c.Ja)) : n;

        static string With(string limitName, string count) => limitName + " (" + count + ")";
    }

    /// <summary>The limit hand's name, if it is one, and the han and fu behind it (a yakuman has none).</summary>
    private static ((string En, string Zh, string Ja)? Name, (string En, string Zh, string Ja)? Worth) Words(RiichiValue value, JapaneseSettings settings)
    {
        if (value.Yakuman > 0) return (YakumanWords(value.Yakuman), null);
        var limit = RiichiPoints.Limit(value, settings);
        (string En, string Zh, string Ja) han = ($"{value.Han} han", $"{value.Han}番", $"{value.Han}翻");
        (string En, string Zh, string Ja) hanFu = ($"{han.En} {value.Fu} fu", $"{han.Zh}{value.Fu}符", $"{han.Ja}{value.Fu}符");
        if (limit == RiichiLimit.None) return (null, hanFu);
        return (limit == RiichiLimit.Yakuman ? ("Kazoe yakuman", "累計役滿", "数え役満") : LimitWords(limit),
            limit == RiichiLimit.Mangan && value.Han < 5 ? hanFu : han);
    }

    /// <param name="shortest">With both languages, only the Chinese.</param>
    public static string Yakuman(Lang L, int count, bool shortest = false)
    {
        var (en, zh, ja) = YakumanWords(count);
        return shortest && L.Mode == Language.Both ? zh : L.T(en, zh, ja);
    }

    /// <summary>What a yaku is worth, closed and open: "3 han, 2 open". 0 where that kind of hand can't have it.</summary>
    public static string YakuHan(Lang L, int closed, int open)
    {
        if (open == 0) return L.T($"{closed} han, closed only", $"{closed} 番（門前限定）", $"{closed}翻（門前限定）");
        if (closed == 0) return L.T($"{open} han, open only", $"{open} 番（副露限定）", $"{open}翻（副露限定）");
        if (open == closed) return L.T($"{closed} han", $"{closed} 番", $"{closed}翻");
        return L.T($"{closed} han, {open} open", $"{closed} 番（副露 {open} 番）", $"{closed}翻（鳴き{open}翻）");
    }

    private static (string En, string Zh, string Ja) YakumanWords(int count) => count switch
    {
        1 => ("Yakuman", "役滿", "役満"),
        2 => ("Double yakuman", "雙倍役滿", "ダブル役満"),
        3 => ("Triple yakuman", "三倍役滿", "トリプル役満"),
        _ => ($"{count}× yakuman", $"{count}倍役滿", $"{count}倍役満"),
    };

    public static string Limit(Lang L, RiichiLimit limit)
    {
        var (en, zh, ja) = LimitWords(limit);
        return L.T(en, zh, ja);
    }

    private static (string En, string Zh, string Ja) LimitWords(RiichiLimit limit) => limit switch
    {
        RiichiLimit.Mangan => ("Mangan", "滿貫", "満貫"),
        RiichiLimit.Haneman => ("Haneman", "跳滿", "跳満"),
        RiichiLimit.Baiman => ("Baiman", "倍滿", "倍満"),
        RiichiLimit.Sanbaiman => ("Sanbaiman", "三倍滿", "三倍満"),
        RiichiLimit.Yakuman => ("Yakuman", "役滿", "役満"),
        _ => ("", "", ""),
    };

    /// <summary>The han and fu of a recorded win, when it is a riichi win.</summary>
    public static string? Of(Lang L, GameSession s, WinRecord w) =>
        w.HanFu is { } v && s.Settings is JapaneseSettings j ? HanFu(L, v, j) : null;

    /// <summary>A riichi win's worth for the win screen: the limit's name when it has one, and the han and fu when they count.</summary>
    public static WinWorth? WorthOf(GameSession s, WinRecord w)
    {
        if (w.HanFu is not { } v || s.Settings is not JapaneseSettings j) return null;
        var (name, worth) = Words(v, j);
        return new WinWorth(name, worth, v.Yakuman > 0 || RiichiPoints.Limit(v, j) == RiichiLimit.Yakuman);
    }

    /// <summary>A final result in points, from tenths: "+52.3", "−8.0".</summary>
    public static string Points(int tenths) =>
        (tenths > 0 ? "+" : tenths < 0 ? "−" : "") + (Math.Abs(tenths) / 10.0).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>"1 honba · 2 riichi sticks", or empty.</summary>
    public static string Table(Lang L, HandPosition p, int pot)
    {
        var parts = new List<string>();
        if (p.Honba > 0) parts.Add(L.T($"{p.Honba} honba", $"{p.Honba}本場", $"{p.Honba}本場"));
        if (pot > 0) parts.Add(Sticks(L, pot));
        return string.Join(" · ", parts);
    }

    public static string Sticks(Lang L, int pot) =>
        L.T(pot == 1 ? "1 riichi stick" : $"{pot} riichi sticks", $"立直棒 {pot} 支", $"供託{pot}本");

    /// <summary>"3 chips from each player": what a win earns, on a tsumo or from the discarder.</summary>
    public static string ChipsPaid(Lang L, int chips, bool selfDrawn) => chips == 0 ? L.T("None", "無", "なし")
        : selfDrawn
            ? L.T($"{chips} from each player", $"每人 {chips} 枚", $"{chips}枚オール")
            : L.T($"{chips} from the discarder", $"出銃者 {chips} 枚", $"放銃者から{chips}枚");

    /// <summary>"3麻（ツモ損有）": how many play, and what a tsumo costs with three.</summary>
    public static string TableName(Lang L, RiichiTable table) => table switch
    {
        RiichiTable.ThreeTsumoLoss => L.T("Three players, with tsumo loss", "3麻（ツモ損有）", "3麻（ツモ損有）"),
        RiichiTable.ThreeNorthSplit => L.T("Three players, no tsumo loss", "3麻（ツモ損無）", "3麻（ツモ損無）"),
        _ => L.T("Four players", "4麻", "4麻"),
    };

    public static string PresetName(Lang L, RiichiPreset p) => p switch
    {
        RiichiPreset.Tenhou => L.T("Tenhou", "天鳳", "天鳳"),
        RiichiPreset.MahjongSoul => L.T("Mahjong Soul", "雀魂", "雀魂"),
        RiichiPreset.MLeague => L.T("M-League", "M聯賽", "Mリーグ"),
        RiichiPreset.Wrc => L.T("WRC", "WRC", "WRC"),
        _ => L.T("EMA", "EMA", "EMA"),
    };
}

/// <summary>What a riichi win was worth, in words: a limit hand's name (none below mangan), and its han and fu (none for a yakuman).</summary>
public record WinWorth((string En, string Zh, string Ja)? Name, (string En, string Zh, string Ja)? Count, bool IsYakuman);
