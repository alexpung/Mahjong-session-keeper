namespace MahjongSessionKeeper.Api.Sessions;

/// <summary>
/// One change to a saved game at a time. The players' phones and the scorekeeper's each read the game, change
/// their part and save it, and after a draw several do so in the same second: without this, one would overwrite
/// another's. Works within one instance of the API, which is how it is hosted.
/// Every game has a lock of its own, there only while someone uses it: nobody waits for changes to another game.
/// </summary>
public sealed class SessionLocks
{
    private readonly Dictionary<Guid, Gate> gates = [];

    /// <summary>Waits for the game's turn; dispose the result to let the next one in.</summary>
    public async Task<IDisposable> EnterAsync(Guid id, CancellationToken ct)
    {
        Gate? gate;
        lock (gates)
        {
            if (!gates.TryGetValue(id, out gate)) gates[id] = gate = new Gate();
            gate.Users++;
        }
        try
        {
            await gate.Turn.WaitAsync(ct);
        }
        catch
        {
            Leave(id, gate);
            throw;
        }
        return new Turn(this, id, gate);
    }

    private void Leave(Guid id, Gate gate)
    {
        lock (gates)
        {
            if (--gate.Users > 0) return;
            gates.Remove(id);
        }
        gate.Turn.Dispose();
    }

    private sealed class Gate
    {
        public readonly SemaphoreSlim Turn = new(1, 1);

        /// <summary>Those who have the turn or wait for it.</summary>
        public int Users;
    }

    private sealed class Turn(SessionLocks locks, Guid id, Gate gate) : IDisposable
    {
        public void Dispose()
        {
            gate.Turn.Release();
            locks.Leave(id, gate);
        }
    }
}
