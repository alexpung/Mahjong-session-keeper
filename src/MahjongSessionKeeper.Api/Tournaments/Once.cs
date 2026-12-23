using Microsoft.Extensions.Caching.Memory;

namespace MahjongSessionKeeper.Api.Tournaments;

/// <summary>
/// Does what a request asks for once, however often it is sent. A phone that loses its connection can't tell whether
/// its request arrived, so the person taps again; the app then sends the same id (<see cref="Header"/>), and a penalty
/// or five more minutes don't count twice.
/// </summary>
public sealed class Once : IDisposable
{
    public const string Header = "X-Request-Id";

    private static readonly TimeSpan RememberFor = TimeSpan.FromMinutes(10);
    private const int MaxIdLength = 64;

    // Each request's outcome: true once done. A refused one is forgotten, as it changed nothing.
    private readonly MemoryCache asked = new(new MemoryCacheOptions { SizeLimit = 20_000 });

    /// <summary>Runs <paramref name="act"/>, unless the same request has been done already: then the answer is false.</summary>
    /// <param name="who">Whose request it is: ids are only compared within what one phone sent.</param>
    public async Task<bool> RunAsync(HttpContext http, string who, Func<Task> act)
    {
        var id = http.Request.Headers[Header].ToString();
        if (id.Length is 0 or > MaxIdLength)
        {
            await act();
            return true;
        }

        var key = (who, id);
        var mine = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        while (true)
        {
            Task<bool>? other;
            lock (asked)
            {
                if (!asked.TryGetValue(key, out other))
                    asked.Set(key, mine.Task, new MemoryCacheEntryOptions { AbsoluteExpirationRelativeToNow = RememberFor, Size = 1 });
            }
            if (other is null) break;
            if (await other) return false;
        }

        try
        {
            await act();
            mine.SetResult(true);
            return true;
        }
        catch
        {
            asked.Remove(key);
            mine.SetResult(false);
            throw;
        }
    }

    public void Dispose() => asked.Dispose();
}
