using System.Collections.Concurrent;
using System.Text.Json;
using MahjongSessionKeeper.Api.Auth;
using MahjongSessionKeeper.Domain.Sessions;
using Microsoft.Extensions.Options;

namespace MahjongSessionKeeper.Api.Sessions;

/// <summary>A saved session, who keeps its score, and the code guests use to watch it (see <see cref="ShareCodes"/>).</summary>
public sealed record SessionDocument(Guid Id, string OwnerEmail, string OwnerName, DateTimeOffset UpdatedAt, SessionSnapshot Snapshot,
    string? ShareCode = null);

public interface ISessionStore
{
    /// <summary>Sessions changed since <paramref name="since"/>, newest first.</summary>
    Task<IReadOnlyList<SessionDocument>> ListAsync(DateTimeOffset since, CancellationToken cancellationToken);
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

    public FileSessionStore(IOptions<StorageOptions> options, ILogger<FileSessionStore> log)
    {
        folder = Path.Combine(Path.GetFullPath(options.Value.Directory), "sessions");
        Directory.CreateDirectory(folder);
        foreach (var file in Directory.EnumerateFiles(folder, "*.json"))
        {
            try
            {
                var document = JsonSerializer.Deserialize<SessionDocument>(File.ReadAllText(file), SessionSnapshot.JsonOptions);
                if (document is not null) sessions[document.Id] = document;
            }
            catch (Exception e) when (e is JsonException or IOException)
            {
                log.LogWarning(e, "Skipped unreadable session file {File}", file);
            }
        }
    }

    public Task<IReadOnlyList<SessionDocument>> ListAsync(DateTimeOffset since, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<SessionDocument>>(
            [.. sessions.Values.Where(s => s.UpdatedAt >= since).OrderByDescending(s => s.UpdatedAt)]);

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
