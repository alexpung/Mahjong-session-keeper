namespace MahjongSessionKeeper.Api.Sessions;

/// <summary>
/// One change to a saved game at a time. The players' phones and the scorekeeper's each read the game, change
/// their part and save it, and after a draw several do so in the same second: without this, one would overwrite
/// another's. Works within one instance of the API, which is how it is hosted.
/// </summary>
public sealed class SessionLocks : IDisposable
{
    // A fixed set shared between games: two that land on the same one just wait for each other briefly.
    private readonly SemaphoreSlim[] gates = [.. Enumerable.Range(0, 64).Select(_ => new SemaphoreSlim(1, 1))];

    /// <summary>Waits for the game's turn; dispose the result to let the next one in.</summary>
    public async Task<IDisposable> EnterAsync(Guid id, CancellationToken ct)
    {
        var gate = gates[(uint)id.GetHashCode() % gates.Length];
        await gate.WaitAsync(ct);
        return new Turn(gate);
    }

    public void Dispose()
    {
        foreach (var gate in gates) gate.Dispose();
    }

    private sealed class Turn(SemaphoreSlim gate) : IDisposable
    {
        public void Dispose() => gate.Release();
    }
}
