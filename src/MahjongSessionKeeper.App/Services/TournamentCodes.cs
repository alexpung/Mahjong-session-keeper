using System.Text.Json;
using Microsoft.JSInterop;

namespace MahjongSessionKeeper.App.Services;

/// <summary>
/// The tournaments this phone entered, newest first, with the judge code where it is a judge's phone: to find the way
/// back after closing the page. Kept in local storage.
/// </summary>
public sealed class TournamentCodes(IJSRuntime js)
{
    private const string StorageKey = "msk.tournaments";
    private const int MaxKept = 8;

    public sealed record Entry(string Code, string Name, string? JudgeCode = null);

    private List<Entry>? entries;

    public async Task<IReadOnlyList<Entry>> AllAsync()
    {
        if (entries is not null) return entries;
        try
        {
            var json = await js.InvokeAsync<string?>("localStorage.getItem", StorageKey);
            entries = json is null ? [] : JsonSerializer.Deserialize<List<Entry>>(json) ?? [];
        }
        catch (Exception e) when (e is JSException or JsonException)
        {
            entries = [];
        }
        return entries;
    }

    public async Task<string?> JudgeCodeAsync(string code) => (await AllAsync()).FirstOrDefault(e => e.Code == code)?.JudgeCode;

    /// <summary>Remembers a tournament; a judge's phone stays one when its owner also enters as a player.</summary>
    public async Task KeepAsync(string code, string name, string? judgeCode = null)
    {
        await AllAsync();
        judgeCode ??= entries!.FirstOrDefault(e => e.Code == code)?.JudgeCode;
        entries = [new(code, name, judgeCode), .. entries!.Where(e => e.Code != code).Take(MaxKept - 1)];
        await WriteAsync();
    }

    public async Task ForgetAsync(string code)
    {
        await AllAsync();
        entries!.RemoveAll(e => e.Code == code);
        await WriteAsync();
    }

    private async Task WriteAsync()
    {
        try
        {
            await js.InvokeVoidAsync("localStorage.setItem", StorageKey, JsonSerializer.Serialize(entries));
        }
        catch (JSException) { } // storage blocked: kept for this visit
    }
}
