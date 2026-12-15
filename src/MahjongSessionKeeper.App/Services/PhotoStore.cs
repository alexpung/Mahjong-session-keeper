using Microsoft.JSInterop;

namespace MahjongSessionKeeper.App.Services;

/// <summary>One photo to share: which hand, the winner's folder, its file name and the caption stamped under it.</summary>
public sealed record PhotoItem(int Hand, string Folder, string Name, string Title, string Detail);

/// <summary>
/// The photos of captured hands, kept on this phone only (wwwroot/js/photos.js, IndexedDB): never uploaded.
/// Shared at the end of a game through the phone's share sheet, or downloaded as a ZIP.
/// </summary>
public sealed class PhotoStore(IJSRuntime js)
{
    /// <summary>Photos are kept on the phone this long, like the cloud copy of a game.</summary>
    public const int KeepDays = 60;

    private Task<IJSObjectReference>? module;
    private IJSObjectReference? loaded;

    private async Task<IJSObjectReference> ModuleAsync() =>
        loaded ??= await (module ??= js.InvokeAsync<IJSObjectReference>("import", "./js/photos.js").AsTask());

    /// <summary>Keeps the photo shown at <paramref name="url"/> (a blob: URL) for a hand. Never throws.</summary>
    public async Task SaveAsync(Guid game, int hand, string url)
    {
        try { await (await ModuleAsync()).InvokeVoidAsync("save", game.ToString(), hand, url); }
        catch (JSException) { } // no IndexedDB (private browsing): the game goes on without the photo
    }

    public async Task RemoveAsync(Guid game, int hand)
    {
        try { await (await ModuleAsync()).InvokeVoidAsync("remove", game.ToString(), hand); }
        catch (JSException) { }
    }

    public async Task RemoveGameAsync(Guid game)
    {
        try { await (await ModuleAsync()).InvokeVoidAsync("removeGame", game.ToString()); }
        catch (JSException) { }
    }

    /// <summary>The hands of a game that have photos.</summary>
    public async Task<int[]> HandsAsync(Guid game)
    {
        try { return await (await ModuleAsync()).InvokeAsync<int[]>("hands", game.ToString()); }
        catch (JSException) { return []; }
    }

    public async Task PruneAsync()
    {
        try { await (await ModuleAsync()).InvokeVoidAsync("prune", KeepDays); }
        catch (JSException) { }
    }

    public sealed record Prepared(int Count, bool CanShare);

    /// <summary>Reads and captions the photos, ready for <see cref="ShareAsync"/>.</summary>
    public async Task<Prepared> PrepareAsync(Guid game, IEnumerable<PhotoItem> items) =>
        await (await ModuleAsync()).InvokeAsync<Prepared>("prepare", game.ToString(), items);

    /// <summary>
    /// Opens the share sheet with one winner's photos (or all with null). Must run straight from a tap, so it
    /// calls into the already loaded module before anything else. "shared", "cancelled" or "failed: …".
    /// </summary>
    public ValueTask<string> ShareAsync(string? folder, string title) =>
        loaded is { } m ? m.InvokeAsync<string>("share", folder, title) : ValueTask.FromResult("failed: not ready");

    public ValueTask DownloadAsync(string? folder) =>
        loaded is { } m ? m.InvokeVoidAsync("download", folder) : ValueTask.CompletedTask;

    public ValueTask DownloadZipAsync(string name) =>
        loaded is { } m ? m.InvokeVoidAsync("downloadZip", name) : ValueTask.CompletedTask;
}
