using System.Collections.Concurrent;
using System.Text.Json;
using MahjongSessionKeeper.Api.Hosting;
using MahjongSessionKeeper.Domain.Sessions;
using MahjongSessionKeeper.Domain.Tournaments;
using Microsoft.Extensions.Options;

namespace MahjongSessionKeeper.Api.Sessions;

/// <summary>
/// A saved game: the hash of the keeper key it was saved with (see <see cref="KeeperKeys"/>), the code guests
/// use to watch it (see <see cref="ShareCodes"/>), and how many seconds after <see cref="UpdatedAt"/> the
/// database removes it (<see cref="Ttl"/>, Cosmos DB's time to live). Nothing about who the players are
/// besides the names typed in for the game. A tournament's table (<see cref="Tournament"/>) has no owner key: it is
/// changed only through the tournament.
/// </summary>
public sealed record SessionDocument(Guid Id, string? OwnerKeyHash, DateTimeOffset UpdatedAt, SessionSnapshot Snapshot,
    string? ShareCode = null, int? Ttl = null, IReadOnlyList<string?>? Seats = null, IReadOnlyList<TableCall>? Calls = null,
    Guid? Tournament = null, JudgeWanted? JudgeWanted = null)
{
    /// <summary>Who holds each seat: the hash of the guest key of the phone that claimed it (see <see cref="TableSeats"/>), or null.</summary>
    public string? SeatHolder(int seat) => Seats is { } s && seat >= 0 && seat < s.Count ? s[seat] : null;

    /// <summary>The seat this guest key holds, or null.</summary>
    public int? SeatOf(string? guestHash)
    {
        if (guestHash is null || Seats is null) return null;
        for (var i = 0; i < Seats.Count; i++)
            if (Seats[i] == guestHash) return i;
        return null;
    }

    /// <summary>When the database removes it (or would, were time to live off on the container).</summary>
    public DateTimeOffset ExpiresAt => UpdatedAt.AddSeconds(Ttl ?? 0);

    public bool IsExpired(DateTimeOffset now) => Ttl is null || now >= ExpiresAt;
}

/// <summary>What a player's phone declares.</summary>
public enum TableCallKind
{
    Riichi,
    /// <summary>A win, with the hand and its score (<see cref="TableCall.Win"/>).</summary>
    Win,
    /// <summary>Ready or not at a draw the scorekeeper called (<see cref="TableCall.Ready"/>).</summary>
    Tenpai,
}

/// <summary>Something a player declared from their own phone, for the scorekeeper's phone to record.</summary>
/// <param name="Hand">How many hands had been recorded when it was declared: it counts only in that hand.</param>
public sealed record TableCall(Guid Id, int Seat, int Hand, DateTimeOffset At, TableCallKind Kind = TableCallKind.Riichi,
    WinDeclaration? Win = null, bool Ready = false);

public interface ISessionStore
{
    /// <summary>The games kept with one key and changed since <paramref name="since"/>, newest first.</summary>
    Task<IReadOnlyList<SessionDocument>> ListAsync(string ownerKeyHash, DateTimeOffset since, CancellationToken cancellationToken);
    Task<SessionDocument?> GetAsync(Guid id, CancellationToken cancellationToken);
    Task<SessionDocument?> FindByShareCodeAsync(string code, CancellationToken cancellationToken);
    Task SaveAsync(SessionDocument document, CancellationToken cancellationToken);
    Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken);
}

/// <summary>
/// Keeps sessions in memory and writes each one to a JSON file, so they survive restarts.
/// Used when no database is configured: for running locally and for tests. One instance only.
/// </summary>
public sealed class FileSessionStore : ISessionStore
{
    private readonly ConcurrentDictionary<Guid, SessionDocument> sessions = new();
    private readonly SemaphoreSlim writeLock = new(1, 1);
    private readonly string folder;

    public FileSessionStore(IOptions<StorageOptions> options, TimeProvider clock, ILogger<FileSessionStore> log)
    {
        folder = Path.Combine(Path.GetFullPath(options.Value.Directory), "sessions");
        Directory.CreateDirectory(folder);
        foreach (var file in Directory.EnumerateFiles(folder, "*.json"))
        {
            try
            {
                var document = JsonSerializer.Deserialize<SessionDocument>(File.ReadAllText(file), SessionSnapshot.JsonOptions);
                // Like Cosmos DB's time to live: gone once expired (and anything saved before games expired).
                if (document is null || document.IsExpired(clock.GetUtcNow())) File.Delete(file);
                else sessions[document.Id] = document;
            }
            catch (Exception e) when (e is JsonException or IOException)
            {
                log.LogWarning(e, "Skipped unreadable session file {File}", file);
            }
        }
    }

    public Task<IReadOnlyList<SessionDocument>> ListAsync(string ownerKeyHash, DateTimeOffset since, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<SessionDocument>>(
            [.. sessions.Values.Where(s => s.OwnerKeyHash == ownerKeyHash && s.UpdatedAt >= since).OrderByDescending(s => s.UpdatedAt)]);

    public Task<SessionDocument?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        Task.FromResult(sessions.GetValueOrDefault(id));

    public Task<SessionDocument?> FindByShareCodeAsync(string code, CancellationToken cancellationToken) =>
        Task.FromResult(sessions.Values.FirstOrDefault(s => s.ShareCode == code));

    public async Task SaveAsync(SessionDocument document, CancellationToken cancellationToken)
    {
        await writeLock.WaitAsync(cancellationToken);
        try
        {
            var path = PathFor(document.Id);
            var temp = path + ".tmp";
            await File.WriteAllTextAsync(temp, JsonSerializer.Serialize(document, SessionSnapshot.JsonOptions), cancellationToken);
            File.Move(temp, path, overwrite: true);
            sessions[document.Id] = document;
        }
        finally
        {
            writeLock.Release();
        }
    }

    public async Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        await writeLock.WaitAsync(cancellationToken);
        try
        {
            File.Delete(PathFor(id));
            return sessions.TryRemove(id, out _);
        }
        finally
        {
            writeLock.Release();
        }
    }

    private string PathFor(Guid id) => Path.Combine(folder, $"{id:N}.json");
}
