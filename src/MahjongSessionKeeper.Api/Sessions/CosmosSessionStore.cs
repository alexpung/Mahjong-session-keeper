using System.Net;
using System.Text.Json;
using Azure.Identity;
using MahjongSessionKeeper.Domain.Sessions;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.Options;

namespace MahjongSessionKeeper.Api.Sessions;

public sealed class CosmosOptions
{
    public const string Section = "Cosmos";

    /// <summary>Account address, e.g. https://name.documents.azure.com:443/. Signs in as the app's managed identity.</summary>
    public string? Endpoint { get; set; }

    /// <summary>Account key connection string, for the emulator or a local run. Takes precedence over <see cref="Endpoint"/>.</summary>
    public string? ConnectionString { get; set; }

    public string Database { get; set; } = "MahjongSessionKeeper";

    public string Container { get; set; } = "sessions";

    public bool IsConfigured => !string.IsNullOrWhiteSpace(Endpoint) || !string.IsNullOrWhiteSpace(ConnectionString);

    /// <summary>
    /// With a key the app may create the database and container itself. A managed identity can only
    /// read and write items, so in Azure the deployment (infra/main.bicep) creates them.
    /// </summary>
    public bool CanCreateContainer => !string.IsNullOrWhiteSpace(ConnectionString);
}

/// <summary>
/// Keeps each game, with its winning hands, as one item in an Azure Cosmos DB container partitioned by
/// <c>/id</c>. The item is the <see cref="SessionDocument"/>; its <c>ttl</c> has the database remove it
/// <see cref="KeeperOptions.KeepDays"/> after its last change, once time to live is on for the container.
/// </summary>
public sealed class CosmosSessionStore : ISessionStore
{
    private const int MaxListed = 100;

    private readonly CosmosClient client;
    private readonly CosmosOptions options;
    private readonly ILogger<CosmosSessionStore> log;
    private readonly SemaphoreSlim setupLock = new(1, 1);
    private Container? container;

    public CosmosSessionStore(CosmosClient client, IOptions<CosmosOptions> options, ILogger<CosmosSessionStore> log)
    {
        this.client = client;
        this.options = options.Value;
        this.log = log;
    }

    public static CosmosClient CreateClient(CosmosOptions options)
    {
        var clientOptions = new CosmosClientOptions
        {
            ApplicationName = "MahjongSessionKeeper",
            // One HTTPS port, works everywhere (and is all the emulator speaks); plenty for a few tables.
            ConnectionMode = ConnectionMode.Gateway,
            UseSystemTextJsonSerializerWithOptions = SessionSnapshot.JsonOptions,
        };
        return string.IsNullOrWhiteSpace(options.ConnectionString)
            ? new CosmosClient(options.Endpoint, new DefaultAzureCredential(), clientOptions)
            : new CosmosClient(options.ConnectionString, clientOptions);
    }

    public async Task<IReadOnlyList<SessionDocument>> ListAsync(string ownerKeyHash, DateTimeOffset since, CancellationToken cancellationToken)
    {
        var sessions = await GetContainerAsync(cancellationToken);
        // Dates are stored as ISO 8601 text in UTC, which sorts and compares like the dates themselves.
        var query = new QueryDefinition(
                $"SELECT TOP {MaxListed} * FROM c WHERE c.ownerKeyHash = @owner AND c.updatedAt >= @since ORDER BY c.updatedAt DESC")
            .WithParameter("@owner", ownerKeyHash)
            .WithParameter("@since", JsonSerializer.SerializeToElement(since.ToUniversalTime(), SessionSnapshot.JsonOptions).GetString());

        var found = new List<SessionDocument>();
        using var feed = sessions.GetItemQueryIterator<SessionDocument>(query);
        while (feed.HasMoreResults)
            found.AddRange(await feed.ReadNextAsync(cancellationToken));
        return found;
    }

    public async Task<SessionDocument?> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var sessions = await GetContainerAsync(cancellationToken);
        try
        {
            return (await sessions.ReadItemAsync<SessionDocument>(Key(id), new PartitionKey(Key(id)), cancellationToken: cancellationToken)).Resource;
        }
        catch (CosmosException e) when (e.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    public async Task<SessionDocument?> FindByShareCodeAsync(string code, CancellationToken cancellationToken)
    {
        var sessions = await GetContainerAsync(cancellationToken);
        var query = new QueryDefinition("SELECT TOP 1 * FROM c WHERE c.shareCode = @code").WithParameter("@code", code);
        using var feed = sessions.GetItemQueryIterator<SessionDocument>(query);
        while (feed.HasMoreResults)
        {
            var page = await feed.ReadNextAsync(cancellationToken);
            if (page.FirstOrDefault() is { } found) return found;
        }
        return null;
    }

    public async Task SaveAsync(SessionDocument document, CancellationToken cancellationToken)
    {
        var sessions = await GetContainerAsync(cancellationToken);
        await sessions.UpsertItemAsync(document, new PartitionKey(Key(document.Id)),
            new ItemRequestOptions { EnableContentResponseOnWrite = false }, cancellationToken);
    }

    public async Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        var sessions = await GetContainerAsync(cancellationToken);
        try
        {
            await sessions.DeleteItemAsync<SessionDocument>(Key(id), new PartitionKey(Key(id)), cancellationToken: cancellationToken);
            return true;
        }
        catch (CosmosException e) when (e.StatusCode == HttpStatusCode.NotFound)
        {
            return false;
        }
    }

    /// <summary>
    /// The container as infra/cosmos.bicep makes it: time to live on (each item says when it goes), and the
    /// game itself left out of the index, since nothing searches inside it (cheaper writes).
    /// </summary>
    /// <param name="indexSnapshot">False leaves the game itself (most of the bytes) out of the index, as only the
    /// top-level fields are queried. Some Cosmos DB emulators don't support that, so it can be left on.</param>
    public static ContainerProperties NewContainer(string name, bool indexSnapshot = false)
    {
        var properties = new ContainerProperties(name, "/id") { DefaultTimeToLive = -1 };
        if (!indexSnapshot) properties.IndexingPolicy.ExcludedPaths.Add(new ExcludedPath { Path = "/snapshot/*" });
        return properties;
    }

    private async Task WarnIfGamesNeverExpireAsync(Container games, CancellationToken cancellationToken)
    {
        try
        {
            var properties = (await games.ReadContainerAsync(cancellationToken: cancellationToken)).Resource;
            if (properties.DefaultTimeToLive is null)
                log.LogWarning("Time to live is off on Cosmos DB container {Container}, so old games are never removed. " +
                               "Turn it on (\"On (no default)\" or 60 days) in the container's Settings.", options.Container);
        }
        catch (CosmosException e)
        {
            log.LogInformation("Couldn't check the container's time to live ({Status}).", e.StatusCode);
        }
    }

    /// <summary>The item id: the session id as System.Text.Json writes it.</summary>
    private static string Key(Guid id) => id.ToString("D");

    internal async Task<Container> GetContainerAsync(CancellationToken cancellationToken)
    {
        if (container is not null) return container;
        await setupLock.WaitAsync(cancellationToken);
        try
        {
            if (container is not null) return container;
            if (options.CanCreateContainer)
            {
                Database database = await client.CreateDatabaseIfNotExistsAsync(options.Database, cancellationToken: cancellationToken);
                try
                {
                    await database.CreateContainerIfNotExistsAsync(NewContainer(options.Container), cancellationToken: cancellationToken);
                }
                catch (CosmosException e) when (e.StatusCode == System.Net.HttpStatusCode.BadRequest)
                {
                    log.LogInformation("This Cosmos DB doesn't take the indexing policy ({Message}); indexing everything.", e.Message.Split('\n')[0]);
                    await database.CreateContainerIfNotExistsAsync(NewContainer(options.Container, indexSnapshot: true), cancellationToken: cancellationToken);
                }
                log.LogInformation("Using Cosmos DB container {Database}/{Container}", options.Database, options.Container);
            }
            container = client.GetContainer(options.Database, options.Container);
            await WarnIfGamesNeverExpireAsync(container, cancellationToken);
            return container;
        }
        finally
        {
            setupLock.Release();
        }
    }
}
