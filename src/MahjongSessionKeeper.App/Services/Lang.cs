using System.Net;
using MahjongSessionKeeper.Domain.Sessions;
using MahjongSessionKeeper.Domain.Tiles;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace MahjongSessionKeeper.App.Services;

public enum Language
{
    English,

    /// <summary>Traditional Chinese.</summary>
    Chinese,

    /// <summary>Traditional Chinese with the English beside it.</summary>
    Both,

    /// <summary>Japanese. Zung Jung pattern names stay in Chinese.</summary>
    Japanese,
}

/// <summary>
/// The display language, kept per device. Text is written in English in the code: either with its
/// Chinese and Japanese beside it (<c>L.H(english, chinese, japanese)</c>), or looked up in
/// <see cref="Translations"/>. Anything without a translation (player names, say) shows as it is.
/// </summary>
public sealed class Lang(IJSRuntime js)
{
    private const string StorageKey = "msk.language";

    public Language Mode { get; private set; } = Language.English;

    public event Action? Changed;

    /// <summary>True when the text is Chinese or Japanese: full-width punctuation, kanji for winds.</summary>
    public bool IsCjk => Mode != Language.English;

    /// <summary>The value for the page's lang attribute and CSS class: en, zh-Hant or ja.</summary>
    public string Tag => Mode switch
    {
        Language.English => "en",
        Language.Japanese => "ja",
        _ => "zh-Hant",
    };

    /// <summary>The address of a public page in this language (<see cref="PublicPages"/>), for links.</summary>
    public string Link(string page) => PublicPages.Address(page, Mode);

    /// <summary>
    /// The language picked on this device; without one, the language of the address opened (/zh, /ja), then the browser's.
    /// The script in index.html hides the text sent with the page by the same order: change both together.
    /// </summary>
    /// <param name="address">The address opened, relative to the app's root.</param>
    public async Task InitializeAsync(string address)
    {
        try
        {
            var stored = await js.InvokeAsync<string?>("localStorage.getItem", StorageKey);
            if (Enum.TryParse<Language>(stored, out var mode) && Enum.IsDefined(mode))
            {
                Mode = mode;
            }
            else if (PublicPages.LanguageOf(address) is { } asked)
            {
                Mode = asked;
                // Kept, so a game started from here stays in this language.
                await js.InvokeVoidAsync("localStorage.setItem", StorageKey, asked.ToString());
            }
            else
            {
                // First visit: follow the browser.
                await using var module = await js.InvokeAsync<IJSObjectReference>("import", "./js/browser.js");
                var browser = await module.InvokeAsync<string?>("language") ?? "";
                Mode = browser.StartsWith("zh", StringComparison.OrdinalIgnoreCase) ? Language.Chinese
                    : browser.StartsWith("ja", StringComparison.OrdinalIgnoreCase) ? Language.Japanese
                    : Language.English;
            }
            await ApplyToPageAsync();
        }
        catch (JSException)
        {
            // No storage (private mode): English it is.
        }
    }

    public async Task SetAsync(Language mode)
    {
        if (mode == Mode) return;
        Mode = mode;
        Changed?.Invoke();
        try
        {
            await js.InvokeVoidAsync("localStorage.setItem", StorageKey, mode.ToString());
            await ApplyToPageAsync();
        }
        catch (JSException) { }
    }

    private ValueTask ApplyToPageAsync() => js.InvokeVoidAsync("document.documentElement.setAttribute", "lang", Tag);

    /// <summary>The Chinese for an English text, or the text itself when there's none.</summary>
    public static string Zh(string english) => Translations.Chinese(english) ?? english;

    /// <summary>The Japanese for an English text, or the text itself when there's none.</summary>
    public static string Ja(string english) => Translations.Japanese(english) ?? english;

    /// <summary>Plain text in the current language: for attributes, options and titles.</summary>
    public string T(string english) => Mode switch
    {
        Language.English => english,
        Language.Japanese => Ja(english),
        _ => T(english, Zh(english), ""),
    };

    /// <summary>Plain text from separate English, Chinese and Japanese wordings.</summary>
    public string T(string english, string chinese, string japanese) => Mode switch
    {
        Language.English => english,
        Language.Chinese => chinese,
        Language.Japanese => japanese,
        _ => chinese == english ? english : $"{chinese} {english}",
    };

    /// <summary>
    /// Markup in the current language. With both languages the English follows the Chinese in a
    /// quieter style. In Japanese a pattern name is the Chinese one, in the Japanese font like the rest.
    /// </summary>
    public MarkupString H(string english) => H(english, Zh(english), Ja(english));

    public MarkupString H(string english, string chinese, string japanese) => Mode switch
    {
        Language.English => new(WebUtility.HtmlEncode(english)),
        Language.Chinese => Span("zh-Hant", chinese),
        Language.Japanese => Span("ja", japanese),
        _ when chinese == english => new(WebUtility.HtmlEncode(english)),
        _ => new($"{Span("zh-Hant", chinese).Value} <span class=\"en2\" lang=\"en\">{WebUtility.HtmlEncode(english)}</span>"),
    };

    private static MarkupString Span(string lang, string text) => new($"<span lang=\"{lang}\">{WebUtility.HtmlEncode(text)}</span>");

    // ---- Wording shared by several pages ----

    public static string WindChar(Wind wind) => "東南西北"[(int)wind].ToString();

    public string WindName(Wind wind) => T(wind.ToString(), WindChar(wind), WindChar(wind));

    /// <summary>A seat's wind in a badge: 東 in Chinese and Japanese, E in English.</summary>
    public string WindMark(Wind wind) => IsCjk ? WindChar(wind) : wind.ToString()[..1];

    /// <summary>A seat's wind as a word: "East seat", 東家, 東家.</summary>
    public string Seat(Wind wind) => T($"{wind} seat", $"{WindChar(wind)}家", $"{WindChar(wind)}家");

    /// <summary>"East 1" / 東一局 / 東1局: the round's wind and the hand within it, with the honba in riichi ("East 2, 1 honba" / 東二局 1本場).</summary>
    public string Round(HandPosition p) => T(RoundEnglish(p), RoundChinese(p), RoundJapanese(p));

    public MarkupString RoundMarkup(HandPosition p) => H(RoundEnglish(p), RoundChinese(p), RoundJapanese(p));

    /// <summary>Hand <paramref name="index"/> (0-based) of a session, as <see cref="Round(HandPosition)"/>.</summary>
    public string Round(GameSession s, int index) => Round(s.PositionOf(index));

    public MarkupString RoundMarkup(GameSession s, int index) => RoundMarkup(s.PositionOf(index));

    private static string RoundEnglish(HandPosition p) => $"{p.RoundWind} {p.Dealer + 1}{(p.Honba > 0 ? $", {p.Honba} honba" : "")}";

    private static string RoundChinese(HandPosition p) => $"{WindChar(p.RoundWind)}{"一二三四"[p.Dealer]}局{(p.Honba > 0 ? $" {p.Honba}本場" : "")}";

    private static string RoundJapanese(HandPosition p) => $"{WindChar(p.RoundWind)}{p.Dealer + 1}局{(p.Honba > 0 ? $" {p.Honba}本場" : "")}";

    public string TileName(Tile? tile) =>
        tile is not { } t ? T("Unknown tile", "未知的牌", "不明な牌") : T(t.Name, TileChinese(t), TileJapanese(t));

    public static string TileChinese(Tile t) => t.Suit switch
    {
        Suit.Characters => $"{Numeral(t.Rank)}萬",
        Suit.Dots => $"{Numeral(t.Rank)}筒",
        Suit.Bamboo => $"{Numeral(t.Rank)}索",
        Suit.Wind => $"{WindChar((Wind)(t.Rank - 1))}風",
        _ => t.Rank switch { 1 => "白板", 2 => "發財", _ => "紅中" },
    };

    /// <summary>A tile as Japanese players write it: 一萬, 五筒, 九索, 東, 白, 發, 中.</summary>
    public static string TileJapanese(Tile t) => t.Suit switch
    {
        Suit.Characters => $"{Numeral(t.Rank)}萬",
        Suit.Dots => $"{Numeral(t.Rank)}筒",
        Suit.Bamboo => $"{Numeral(t.Rank)}索",
        Suit.Wind => WindChar((Wind)(t.Rank - 1)),
        _ => t.Rank switch { 1 => "白", 2 => "發", _ => "中" },
    };

    private static char Numeral(int n) => "一二三四五六七八九"[n - 1];

    /// <summary>A date and time such as "Tue 15 Dec, 19:30", 12月15日（二）19:30 or 12月15日（火）19:30.</summary>
    public string When(DateTimeOffset at)
    {
        var local = at.ToLocalTime();
        var weekdays = Mode == Language.Japanese ? "日月火水木金土" : "日一二三四五六";
        return Mode == Language.English
            ? local.ToString("ddd d MMM, HH:mm", System.Globalization.CultureInfo.InvariantCulture)
            : $"{local.Month}月{local.Day}日（{weekdays[(int)local.DayOfWeek]}）{local:HH:mm}";
    }
}
