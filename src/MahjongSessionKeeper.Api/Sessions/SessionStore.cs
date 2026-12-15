using System.Collections.Concurrent;
using System.Text.Json;
using MahjongSessionKeeper.Api.Auth;
using MahjongSessionKeeper.Domain.Sessions;
using Microsoft.Extensions.Options;

namespace MahjongSessionKeeper.Api.Sessions;

/// <summary>A saved session and who keeps its score.</summary>
public sealed record SessionDocument(Guid Id, string OwnerEmail, string OwnerName, DateTimeOffset UpdatedAt, SessionSnapshot Snapshot);

public interface ISessionStore
{
    IReadOnlyList<SessionDocument> List();
    SessionDocument? Get(Guid id);
    Task SaveAsync(SessionDocument document, CancellationToken cancellationToken);
    Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken);
}

/// <summary>
/// Keeps sessions in memory and writes each one to a JSON file, so they survive restarts.
/// Plenty for a few tables; one instance only.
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

    public IReadOnlyList<SessionDocument> List() => [.. sessions.Values.OrderByDescending(s => s.UpdatedAt)];

    public SessionDocument? Get(Guid id) => sessions.GetValueOrDefault(id);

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
