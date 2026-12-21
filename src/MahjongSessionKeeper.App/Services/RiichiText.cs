using MahjongSessionKeeper.Domain.Rules.Japanese;
using MahjongSessionKeeper.Domain.Sessions;

namespace MahjongSessionKeeper.App.Services;

/// <summary>Wording for riichi scores: han and fu, the limit hands, draws.</summary>
public static class RiichiText
{
    /// <summary>"3 han 40 fu", "Mangan (5 han)", "Double yakuman".</summary>
    public static string HanFu(Lang L, RiichiValue value, JapaneseSettings settings)
    {
        var limit = RiichiPoints.Limit(value, settings);
        if (value.Yakuman > 0) return Yakuman(L, value.Yakuman);
        var hanFu = L.T($"{value.Han} han {value.Fu} fu", $"{value.Han}番{value.Fu}符", $"{value.Han}翻{value.Fu}符");
        var han = L.T($"{value.Han} han", $"{value.Han}番", $"{value.Han}翻");
        return limit switch
        {
            RiichiLimit.None => hanFu,
            RiichiLimit.Mangan when value.Han < 5 => $"{Limit(L, limit)} ({hanFu})",
            RiichiLimit.Yakuman => $"{L.T("Kazoe yakuman", "累計役滿", "数え役満")} ({han})",
            _ => Limit(L, limit) + " (" + han + ")",
        };
    }

    public static string Yakuman(Lang L, int count) => count switch
    {
        1 => L.T("Yakuman", "役滿", "役満"),
        2 => L.T("Double yakuman", "雙倍役滿", "ダブル役満"),
        3 => L.T("Triple yakuman", "三倍役滿", "トリプル役満"),
        _ => L.T($"{count}× yakuman", $"{count}倍役滿", $"{count}倍役満"),
    };

    public static string Limit(Lang L, RiichiLimit limit) => limit switch
    {
        RiichiLimit.Mangan => L.T("Mangan", "滿貫", "満貫"),
        RiichiLimit.Haneman => L.T("Haneman", "跳滿", "跳満"),
        RiichiLimit.Baiman => L.T("Baiman", "倍滿", "倍満"),
        RiichiLimit.Sanbaiman => L.T("Sanbaiman", "三倍滿", "三倍満"),
        RiichiLimit.Yakuman => L.T("Yakuman", "役滿", "役満"),
        _ => "",
    };

    /// <summary>The han and fu of a recorded win, when it is a riichi win.</summary>
    public static string? Of(Lang L, GameSession s, WinRecord w) =>
        w.HanFu is { } v && s.Settings is JapaneseSettings j ? HanFu(L, v, j) : null;

    /// <summary>A final result in points, from tenths: "+52.3", "−8.0".</summary>
    public static string Points(int tenths) =>
        (tenths > 0 ? "+" : tenths < 0 ? "−" : "") + (Math.Abs(tenths) / 10.0).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>"1 honba · 2 riichi sticks", or empty.</summary>
    public static string Table(Lang L, HandPosition p, int pot)
    {
        var parts = new List<string>();
        if (p.Honba > 0) parts.Add(L.T($"{p.Honba} honba", $"{p.Honba}本場", $"{p.Honba}本場"));
        if (pot > 0) parts.Add(L.T(pot == 1 ? "1 riichi stick" : $"{pot} riichi sticks", $"立直棒 {pot} 支", $"供託{pot}本"));
        return string.Join(" · ", parts);
    }
}
