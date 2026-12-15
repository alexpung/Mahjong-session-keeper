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
}

/// <summary>
/// The display language, kept per device. Text is written in English in the code and looked up in
/// <see cref="ZhText"/>; anything without a translation (player names, say) shows as it is.
/// </summary>
public sealed class Lang(IJSRuntime js)
{
    private const string StorageKey = "msk.language";

    public Language Mode { get; private set; } = Language.English;

    public event Action? Changed;

    public bool ShowsChinese => Mode != Language.English;

    public async Task InitializeAsync()
    {
        try
        {
            var stored = await js.InvokeAsync<string?>("localStorage.getItem", StorageKey);
            if (Enum.TryParse<Language>(stored, out var mode) && Enum.IsDefined(mode))
            {
                Mode = mode;
            }
            else
            {
                // First visit: follow the browser.
                var browser = await js.InvokeAsync<string?>("eval", "navigator.language") ?? "";
                Mode = browser.StartsWith("zh", StringComparison.OrdinalIgnoreCase) ? Language.Chinese : Language.English;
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

    private ValueTask ApplyToPageAsync() =>
        js.InvokeVoidAsync("document.documentElement.setAttribute", "lang", Mode == Language.English ? "en" : "zh-Hant");

    /// <summary>The Chinese for an English text, or the text itself when there's none.</summary>
    public static string Zh(string english) => ZhText.Translate(english) ?? english;

    /// <summary>Plain text in the current language: for attributes, options and titles.</summary>
    public string T(string english) => Pick(Zh(english), english);

    /// <summary>Plain text from separate English and Chinese wordings.</summary>
    public string T(string english, string chinese) => Pick(chinese, english);

    /// <summary>
    /// Markup in the current language. With both languages the English follows the Chinese in a
    /// quieter style.
    /// </summary>
    public MarkupString H(string english) => H(english, Zh(english));

    public MarkupString H(string english, string chinese) => Mode switch
    {
        Language.English => new(WebUtility.HtmlEncode(english)),
        Language.Chinese => new($"<span lang=\"zh-Hant\">{WebUtility.HtmlEncode(chinese)}</span>"),
        _ when chinese == english => new(WebUtility.HtmlEncode(english)),
        _ => new($"<span lang=\"zh-Hant\">{WebUtility.HtmlEncode(chinese)}</span> <span class=\"en2\" lang=\"en\">{WebUtility.HtmlEncode(english)}</span>"),
    };

    private string Pick(string chinese, string english) => Mode switch
    {
        Language.English => english,
        Language.Chinese => chinese,
        _ => chinese == english ? english : $"{chinese} {english}",
    };

    // ---- Wording shared by several pages ----

    public static string WindChar(Wind wind) => "東南西北"[(int)wind].ToString();

    public string WindName(Wind wind) => T(wind.ToString(), WindChar(wind));

    /// <summary>A seat's wind in a badge: 東 in Chinese, E in English.</summary>
    public string WindMark(Wind wind) => Mode == Language.English ? wind.ToString()[..1] : WindChar(wind);

    /// <summary>"East 1" / 東一局: the round's wind and the hand within it, for hand <paramref name="index"/> (0-based).</summary>
    public string Round(int index) => T(RoundEnglish(index), RoundChinese(index));

    public MarkupString RoundMarkup(int index) => H(RoundEnglish(index), RoundChinese(index));

    private static string RoundEnglish(int index) =>
        $"{(Wind)(index / GameSession.PlayerCount % GameSession.PlayerCount)} {index % GameSession.PlayerCount + 1}";

    private static string RoundChinese(int index) =>
        $"{WindChar((Wind)(index / GameSession.PlayerCount % GameSession.PlayerCount))}{"一二三四"[index % GameSession.PlayerCount]}局";

    public string TileName(Tile? tile) => tile is not { } t ? T("Unknown tile") : T(t.Name, TileChinese(t));

    public static string TileChinese(Tile t) => t.Suit switch
    {
        Suit.Characters => $"{Numeral(t.Rank)}萬",
        Suit.Dots => $"{Numeral(t.Rank)}筒",
        Suit.Bamboo => $"{Numeral(t.Rank)}索",
        Suit.Wind => $"{WindChar((Wind)(t.Rank - 1))}風",
        _ => t.Rank switch { 1 => "白板", 2 => "發財", _ => "紅中" },
    };

    private static char Numeral(int n) => "一二三四五六七八九"[n - 1];

    /// <summary>A date and time such as "Tue 15 Dec, 19:30" or 12月15日（二）19:30.</summary>
    public string When(DateTimeOffset at)
    {
        var local = at.ToLocalTime();
        return Mode == Language.English
            ? local.ToString("ddd d MMM, HH:mm", System.Globalization.CultureInfo.InvariantCulture)
            : $"{local.Month}月{local.Day}日（{"日一二三四五六"[(int)local.DayOfWeek]}）{local:HH:mm}";
    }
}
