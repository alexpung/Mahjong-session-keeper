using MahjongSessionKeeper.Domain.Rules;
using MahjongSessionKeeper.Domain.Rules.Japanese;
using MahjongSessionKeeper.Domain.Rules.Japanese.Scoring;
using MahjongSessionKeeper.Domain.Rules.ZungJung;
using MahjongSessionKeeper.Domain.Rules.ZungJung.Scoring;
using MahjongSessionKeeper.Domain.Sessions;
using Microsoft.JSInterop;

namespace MahjongSessionKeeper.App.Services;

/// <summary>
/// Spoken calls. Riichi tables, in Japanese: "リーチ！" when a player declares riichi, and on the win screen
/// each yaku in turn, then the limit ("満貫です！"). Zung Jung tables, in Cantonese: each pattern on the win
/// screen. The clips were generated with elevenlabs.io, most Japanese ones on its free plan, which asks for
/// that credit wherever they are used: see <see cref="Credit"/>.
/// </summary>
public sealed class VoiceCalls(IJSRuntime js) : IAsyncDisposable
{
    /// <summary>The credit the free plan asks for, shown wherever the voice plays.</summary>
    public const string Credit = "Voice: elevenlabs.io";

    /// <summary>A short breath between two calls (the clips themselves are trimmed tight).</summary>
    private const int GapMs = 60;

    /// <summary>The most dora with a clip of its own ("ドラ13"); past it, "ドラたくさん".</summary>
    public const int MaxDoraCall = 13;

    /// <summary>The most sets with a clip of their own ("番牌四組"): a hand has no more than four.</summary>
    private const int MaxSetsCall = 4;

    private const string Folder = "audio/ja/";
    private const string ZungJungFolder = "audio/yue/";

    /// <summary>Bumped when the clips change, so phones don't keep playing cached old ones.</summary>
    private const string Version = "?v=3";
    private const string Riichi = "riichi";

    // Every yaku with a clip: the file is the name in lower case, words joined by "-".
    private static readonly HashSet<string> Yaku = new(
        RiichiYaku.All.Concat(RiichiYaku.Local.Select(l => l.Yaku)).Select(y => y.Name)
            .Append(RiichiYaku.NagashiMangan.Name), StringComparer.OrdinalIgnoreCase);

    // Every Zung Jung pattern has a clip, named the same way.
    private static readonly HashSet<string> ZungJungNames = new(
        ZungJungPatterns.All.Select(p => p.Name).Append(ZungJungPatterns.ChickenHand), StringComparer.OrdinalIgnoreCase);

    private IJSObjectReference? module;

    /// <summary>Whether wins are called out under these rules.</summary>
    public static bool Speaks(RulesetSettings settings) => settings is JapaneseSettings or ZungJungSettings;

    /// <summary>
    /// The clips for a Zung Jung win: its patterns in the order they are listed, Value Honor with its number of sets
    /// when there is more than one ("番牌兩組"). For a riichi win: its yaku in the order they are listed, then all the dora added up (dora, ura,
    /// red fives and Norths: "ドラ3"), then the limit. Empty otherwise.
    /// </summary>
    public static IReadOnlyList<string> ForWin(GameSession session, WinRecord win)
    {
        if (session.Settings is ZungJungSettings)
        {
            var patterns = win.Details?.Patterns.Select(p => (p.Name, p.Count)) ?? win.Patterns.Select(Parse);
            return [.. patterns.Where(p => ZungJungNames.Contains(p.Name)).DistinctBy(p => p.Name)
                .Select(p => ZungJungFolder + ZungJungFile(p.Name, p.Count) + Version)];
        }
        if (session.Settings is not JapaneseSettings rules) return [];
        var named = win.Details?.Patterns.Select(p => (p.Name, Count: p.Number == RiichiScore.DoraKind ? p.Count : 1)).ToList()
                    ?? win.Patterns.Select(Parse).ToList();
        var clips = named.Select(p => p.Name).Where(Yaku.Contains).Distinct().Select(Clip).ToList();
        var dora = named.Where(p => DoraNames.Contains(p.Name)).Sum(p => p.Count);
        if (dora > 0) clips.Add(Folder + "dora-" + (dora > MaxDoraCall ? "many" : dora.ToString(System.Globalization.CultureInfo.InvariantCulture)) + ".mp3");
        if (win.HanFu is { } value)
        {
            var limit = value.Yakuman > 0 ? RiichiLimit.Yakuman : RiichiPoints.Limit(value, rules);
            if (limit != RiichiLimit.None) clips.Add(Folder + "limit-" + limit.ToString().ToLowerInvariant() + ".mp3");
        }
        return [.. clips.Select(c => c + Version)];
    }

    private static readonly HashSet<string> DoraNames = [RiichiYaku.Dora, RiichiYaku.UraDora, RiichiYaku.RedFive, RiichiYaku.NorthDora];

    /// <summary>A recorded name, "Dora ×2", as the name and how many.</summary>
    private static (string Name, int Count) Parse(string recorded)
    {
        var parts = recorded.Split(" ×");
        return (parts[0], parts.Length > 1 && int.TryParse(parts[1], out var n) ? n : 1);
    }

    private static string Clip(string yaku) => Folder + yaku switch
    {
        _ when yaku == RiichiYaku.Kokushi13.Name => "kokushi-13-wait",
        _ => yaku.ToLowerInvariant().Replace(' ', '-'),
    } + ".mp3";

    /// <summary>A Zung Jung pattern's file: "value-honor.mp3" for one set, "value-honor-2.mp3" to "-4" for more.</summary>
    private static string ZungJungFile(string pattern, int sets) =>
        pattern.ToLowerInvariant().Replace(' ', '-') + (sets > 1 ? $"-{Math.Min(sets, MaxSetsCall)}" : "") + ".mp3";

    /// <summary>Calls the win's yaku and limit, or its patterns, starting after delaySeconds. False when the browser keeps sound off.</summary>
    public async Task<bool> PlayWinAsync(GameSession session, WinRecord win, double delaySeconds)
    {
        var clips = ForWin(session, win);
        return clips.Count == 0 || await PlayAsync(clips, (int)(delaySeconds * 1000));
    }

    /// <summary>"リーチ！"</summary>
    public Task<bool> PlayRiichiAsync() => PlayAsync([Folder + Riichi + ".mp3" + Version], 0);

    /// <summary>Fetches the riichi call ahead, so it plays the moment it is declared.</summary>
    public async Task PreloadRiichiAsync()
    {
        try
        {
            await (await Module()).InvokeVoidAsync("preload", new[] { Folder + Riichi + ".mp3" + Version });
        }
        catch (JSException) { }
    }

    /// <summary>True when sound can play now: the page has been tapped since it loaded.</summary>
    public async Task<bool> ReadyAsync()
    {
        try
        {
            return await (await Module()).InvokeAsync<bool>("ready");
        }
        catch (JSException)
        {
            return false;
        }
    }

    /// <summary>Turns sound on, from a tap; answers whether it is on.</summary>
    public async Task<bool> TurnOnAsync()
    {
        try
        {
            return await (await Module()).InvokeAsync<bool>("turnOn");
        }
        catch (JSException)
        {
            return false;
        }
    }

    public async Task StopAsync()
    {
        if (module is null) return;
        try
        {
            await module.InvokeVoidAsync("stop");
        }
        catch (JSException) { }
        catch (JSDisconnectedException) { }
    }

    private async Task<bool> PlayAsync(IReadOnlyList<string> clips, int delayMs)
    {
        try
        {
            return await (await Module()).InvokeAsync<bool>("play", clips, GapMs, delayMs);
        }
        catch (JSException)
        {
            return false;
        }
    }

    private async Task<IJSObjectReference> Module() =>
        module ??= await js.InvokeAsync<IJSObjectReference>("import", "./js/voice.js");

    public async ValueTask DisposeAsync()
    {
        if (module is null) return;
        try
        {
            await module.DisposeAsync();
        }
        catch (JSDisconnectedException) { }
    }
}
