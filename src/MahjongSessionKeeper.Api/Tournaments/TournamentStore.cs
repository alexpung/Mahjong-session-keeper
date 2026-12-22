using System.Collections.Concurrent;
using System.Text.Json;
using MahjongSessionKeeper.Api.Hosting;
using MahjongSessionKeeper.Api.Sessions;
using MahjongSessionKeeper.Domain.Sessions;
using MahjongSessionKeeper.Domain.Tournaments;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.Options;

namespace MahjongSessionKeeper.Api.Tournaments;

/// <summary>
/// A saved tournament. It lives in the same container as the games, so its searchable fields have names no game has:
/// the games' queries never find it, nor its queries a game. The games at its tables are saved like any other
/// (<see cref="SessionDocument.Tournament"/> points back here), without an owner key.
/// </summary>
/// <param name="EntryCodes">Every player's own code, and the one they entered with, to find the tournament by any of them.</param>
/// <param name="Snapshot">The tournament, under the path the container leaves out of its index.</param>
public sealed record TournamentDocument(Guid Id, string OrganizerKeyHash, string TournamentCode, string JudgeCode, IReadOnlyList<string> EntryCodes,
    DateTimeOffset UpdatedAt, int Ttl, TournamentContent Snapshot)
{
    public bool IsExpired(DateTimeOffset now) => now >= ExpiresAt;

    public DateTimeOffset ExpiresAt => UpdatedAt.AddSeconds(Ttl);

    public bool Has(string code) => TournamentCode == code || JudgeCode == code || EntryCodes.Contains(code);

    public TournamentDocument With(Tournament tournament, DateTimeOffset now) => this with
    {
        Snapshot = new(tournament),
        EntryCodes = [.. tournament.Players.SelectMany(p => p.UsedCode is { } used ? new[] { p.Code, used } : [p.Code])],
        UpdatedAt = now,
    };
}

public sealed record TournamentContent(Tournament Tournament);

public interface ITournamentStore
{
    Task<IReadOnlyList<TournamentDocument>> ListAsync(string organizerKeyHash, CancellationToken ct);
    Task<TournamentDocument?> GetAsync(Guid id, CancellationToken ct);

    /// <summary>The tournament with this code: its own, its judges' or one of its players'.</summary>
    Task<TournamentDocument?> FindAsync(string code, CancellationToken ct);
    Task SaveAsync(TournamentDocument document, CancellationToken ct);
    Task DeleteAsync(Guid id, CancellationToken ct);
}

/// <summary>Tournaments in JSON files, for running locally and for tests; see <see cref="FileSessionStore"/>.</summary>
public sealed class FileTournamentStore : ITournamentStore
{
    private readonly ConcurrentDictionary<Guid, TournamentDocument> tournaments = new();
    private readonly string folder;

    public FileTournamentStore(IOptions<StorageOptions> options, TimeProvider clock, ILogger<FileTournamentStore> log)
    {
        folder = Path.Combine(Path.GetFullPath(options.Value.Directory), "tournaments");
        Directory.CreateDirectory(folder);
        foreach (var file in Directory.EnumerateFiles(folder, "*.json"))
        {
            try
            {
                var document = JsonSerializer.Deserialize<TournamentDocument>(File.ReadAllText(file), SessionSnapshot.JsonOptions);
                if (document is null || document.IsExpired(clock.GetUtcNow())) File.Delete(file);
                else tournaments[document.Id] = document;
            }
            catch (Exception e) when (e is JsonException or IOException)
            {
                log.LogWarning(e, "Skipped unreadable tournament file {File}", file);
            }
        }
    }

    public Task<IReadOnlyList<TournamentDocument>> ListAsync(string organizerKeyHash, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<TournamentDocument>>(
            [.. tournaments.Values.Where(t => t.OrganizerKeyHash == organizerKeyHash).OrderByDescending(t => t.UpdatedAt)]);

    public Task<TournamentDocument?> GetAsync(Guid id, CancellationToken ct) => Task.FromResult(tournaments.GetValueOrDefault(id));

    public Task<TournamentDocument?> FindAsync(string code, CancellationToken ct) => Task.FromResult(tournaments.Values.FirstOrDefault(t => t.Has(code)));

    // Called with the tournament's lock held, so one file is never written twice at once.
    public async Task SaveAsync(TournamentDocument document, CancellationToken ct)
    {
        var path = PathFor(document.Id);
        await File.WriteAllTextAsync(path + ".tmp", JsonSerializer.Serialize(document, SessionSnapshot.JsonOptions), ct);
        File.Move(path + ".tmp", path, overwrite: true);
        tournaments[document.Id] = document;
    }

    public Task DeleteAsync(Guid id, CancellationToken ct)
    {
        File.Delete(PathFor(id));
        tournaments.TryRemove(id, out _);
        return Task.CompletedTask;
    }

    private string PathFor(Guid id) => Path.Combine(folder, $"{id:N}.json");
}

/// <summary>Tournaments in the games' Cosmos DB container; see <see cref="CosmosSessionStore"/>.</summary>
public sealed class CosmosTournamentStore(CosmosSessionStore games) : ITournamentStore
{
    private const int MaxListed = 50;

    public Task<IReadOnlyList<TournamentDocument>> ListAsync(string organizerKeyHash, CancellationToken ct) =>
        QueryAsync(new QueryDefinition($"SELECT TOP {MaxListed} * FROM c WHERE c.organizerKeyHash = @owner ORDER BY c.updatedAt DESC")
            .WithParameter("@owner", organizerKeyHash), ct);

    public async Task<TournamentDocument?> GetAsync(Guid id, CancellationToken ct)
    {
        var container = await games.GetContainerAsync(ct);
        try
        {
            return (await container.ReadItemAsync<TournamentDocument>(Key(id), new PartitionKey(Key(id)), cancellationToken: ct)).Resource;
        }
        catch (CosmosException e) when (e.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    public async Task<TournamentDocument?> FindAsync(string code, CancellationToken ct) =>
        (await QueryAsync(new QueryDefinition(
            "SELECT TOP 1 * FROM c WHERE c.tournamentCode = @code OR c.judgeCode = @code OR ARRAY_CONTAINS(c.entryCodes, @code)")
            .WithParameter("@code", code), ct)).FirstOrDefault();

    public async Task SaveAsync(TournamentDocument document, CancellationToken ct) =>
        await (await games.GetContainerAsync(ct)).UpsertItemAsync(document, new PartitionKey(Key(document.Id)),
            new ItemRequestOptions { EnableContentResponseOnWrite = false }, ct);

    public async Task DeleteAsync(Guid id, CancellationToken ct)
    {
        var container = await games.GetContainerAsync(ct);
        try
        {
            await container.DeleteItemAsync<TournamentDocument>(Key(id), new PartitionKey(Key(id)), cancellationToken: ct);
        }
        catch (CosmosException e) when (e.StatusCode == System.Net.HttpStatusCode.NotFound) { }
    }

    private async Task<IReadOnlyList<TournamentDocument>> QueryAsync(QueryDefinition query, CancellationToken ct)
    {
        var found = new List<TournamentDocument>();
        using var feed = (await games.GetContainerAsync(ct)).GetItemQueryIterator<TournamentDocument>(query);
        while (feed.HasMoreResults) found.AddRange(await feed.ReadNextAsync(ct));
        return found;
    }

    private static string Key(Guid id) => id.ToString("D");
}
