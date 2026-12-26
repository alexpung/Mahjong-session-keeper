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
/// <param name="JudgePhones">The phones to notify when a table calls a judge.</param>
/// <param name="Snapshot">The tournament, under the path the container leaves out of its index.</param>
public sealed record TournamentDocument(Guid Id, string OrganizerKeyHash, string TournamentCode, string JudgeCode, IReadOnlyList<string> EntryCodes,
    DateTimeOffset UpdatedAt, int Ttl, TournamentContent Snapshot, IReadOnlyList<JudgePhone>? JudgePhones = null)
{
    public bool IsExpired(DateTimeOffset now) => now >= ExpiresAt;

    public DateTimeOffset ExpiresAt => UpdatedAt.AddSeconds(Ttl);

    public bool Has(string code) => TournamentCode == code || JudgeCode == code || EntryCodes.Contains(code);

    /// <summary>A plan further ahead than this doesn't keep a tournament: a year typed wrong would keep it for ever.</summary>
    private const int MostDaysAhead = 180;

    /// <summary>The time until the last day in its schedule: one set up weeks ahead mustn't be gone before it is played.</summary>
    private static int WaitSeconds(Tournament t, DateTimeOffset now)
    {
        if (t.IsOver) return 0;
        var last = t.Rules.Schedule.Breaks.Select(b => b.Until).Append(t.Rules.Schedule.StartsAt).Max() ?? now;
        return (int)Math.Clamp((last - now).TotalSeconds, 0, TimeSpan.FromDays(MostDaysAhead).TotalSeconds);
    }

    /// <param name="keepSeconds">How long it is kept after this change, or after the last day it is planned for.</param>
    public TournamentDocument With(Tournament tournament, DateTimeOffset now, int keepSeconds) => this with
    {
        Ttl = keepSeconds + WaitSeconds(tournament, now),
        Snapshot = new(tournament),
        EntryCodes = [.. tournament.Players.SelectMany(p => p.UsedCode is { } used ? new[] { p.Code, used } : [p.Code])],
        UpdatedAt = now,
    };
}

public sealed record TournamentContent(Tournament Tournament);

/// <summary>A phone that gets notifications (see <see cref="WebPush"/>).</summary>
/// <param name="Organizer">It has the organizer's key, not the judge code: a new judge code leaves it be.</param>
public sealed record JudgePhone(string Endpoint, string P256dh, string Auth, string Language, bool Organizer);

/// <summary>A tournament's logo as it is saved: apart from the tournament, which is saved again with every change.</summary>
/// <param name="ExpiresAt">When the database removes it: no later than the tournament.</param>
public sealed record SavedLogo(TournamentLogo Logo, DateTimeOffset ExpiresAt);

public interface ITournamentStore
{
    Task<IReadOnlyList<TournamentDocument>> ListAsync(string organizerKeyHash, CancellationToken ct);
    Task<TournamentDocument?> GetAsync(Guid id, CancellationToken ct);

    /// <summary>The tournament with this code: its own, its judges' or one of its players'.</summary>
    Task<TournamentDocument?> FindAsync(string code, CancellationToken ct);
    Task SaveAsync(TournamentDocument document, CancellationToken ct);
    Task DeleteAsync(Guid id, CancellationToken ct);

    Task<SavedLogo?> GetLogoAsync(Guid tournament, CancellationToken ct);

    /// <summary>Saves a tournament's logo in place of the one it had.</summary>
    Task SaveLogoAsync(Guid tournament, SavedLogo logo, int keepSeconds, CancellationToken ct);
    Task DeleteLogoAsync(Guid tournament, CancellationToken ct);

    /// <summary>The server's key for notifications: the one kept, or this one from now on when there is none yet.</summary>
    Task<string> KeepPushKeyAsync(Func<string> make, CancellationToken ct);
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
        // The logos of tournaments that have expired.
        foreach (var file in Directory.EnumerateFiles(folder, "*.logo"))
            if (Guid.TryParse(Path.GetFileNameWithoutExtension(file), out var id) && !tournaments.ContainsKey(id)) File.Delete(file);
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

    public async Task<string> KeepPushKeyAsync(Func<string> make, CancellationToken ct)
    {
        var path = Path.Combine(folder, "push-key.txt");
        if (!File.Exists(path)) await File.WriteAllTextAsync(path, make(), ct);
        return await File.ReadAllTextAsync(path, ct);
    }

    public async Task<SavedLogo?> GetLogoAsync(Guid tournament, CancellationToken ct) =>
        File.Exists(LogoPathFor(tournament)) ? JsonSerializer.Deserialize<SavedLogo>(await File.ReadAllTextAsync(LogoPathFor(tournament), ct), SessionSnapshot.JsonOptions) : null;

    public async Task SaveLogoAsync(Guid tournament, SavedLogo logo, int keepSeconds, CancellationToken ct)
    {
        var path = LogoPathFor(tournament);
        await File.WriteAllTextAsync(path + ".tmp", JsonSerializer.Serialize(logo, SessionSnapshot.JsonOptions), ct);
        File.Move(path + ".tmp", path, overwrite: true);
    }

    public Task DeleteLogoAsync(Guid tournament, CancellationToken ct)
    {
        File.Delete(LogoPathFor(tournament));
        return Task.CompletedTask;
    }

    private string LogoPathFor(Guid id) => Path.Combine(folder, $"{id:N}.logo");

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

    /// <summary>An item whose id is no Guid, so no request for a game or a tournament can reach it.</summary>
    private sealed record PushKeyItem(string Id, string PushKey);

    public async Task<string> KeepPushKeyAsync(Func<string> make, CancellationToken ct)
    {
        const string id = "push-key";
        var container = await games.GetContainerAsync(ct);
        try
        {
            return (await container.ReadItemAsync<PushKeyItem>(id, new PartitionKey(id), cancellationToken: ct)).Resource.PushKey;
        }
        catch (CosmosException e) when (e.StatusCode == System.Net.HttpStatusCode.NotFound) { }
        var made = make();
        try
        {
            await container.CreateItemAsync(new PushKeyItem(id, made), new PartitionKey(id), cancellationToken: ct);
            return made;
        }
        catch (CosmosException e) when (e.StatusCode == System.Net.HttpStatusCode.Conflict)
        {
            // Another copy of the server was first, during a deployment.
            return (await container.ReadItemAsync<PushKeyItem>(id, new PartitionKey(id), cancellationToken: ct)).Resource.PushKey;
        }
    }

    /// <summary>Also under an id that is no Guid. The picture is under the path the container leaves out of its index.</summary>
    private sealed record LogoItem(string Id, SavedLogo Snapshot, int Ttl);

    private static string LogoKey(Guid tournament) => $"logo-{tournament:D}";

    public async Task<SavedLogo?> GetLogoAsync(Guid tournament, CancellationToken ct)
    {
        var (container, id) = (await games.GetContainerAsync(ct), LogoKey(tournament));
        try
        {
            return (await container.ReadItemAsync<LogoItem>(id, new PartitionKey(id), cancellationToken: ct)).Resource.Snapshot;
        }
        catch (CosmosException e) when (e.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    public async Task SaveLogoAsync(Guid tournament, SavedLogo logo, int keepSeconds, CancellationToken ct) =>
        await (await games.GetContainerAsync(ct)).UpsertItemAsync(new LogoItem(LogoKey(tournament), logo, Math.Max(1, keepSeconds)), new PartitionKey(LogoKey(tournament)),
            new ItemRequestOptions { EnableContentResponseOnWrite = false }, ct);

    public async Task DeleteLogoAsync(Guid tournament, CancellationToken ct)
    {
        var (container, id) = (await games.GetContainerAsync(ct), LogoKey(tournament));
        try
        {
            await container.DeleteItemAsync<LogoItem>(id, new PartitionKey(id), cancellationToken: ct);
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
