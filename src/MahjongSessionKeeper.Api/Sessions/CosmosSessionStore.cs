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
/// Keeps each session, with its winning hands, as one item in an Azure Cosmos DB container
/// partitioned by <c>/id</c>. The item is the <see cref="SessionDocument"/> as the API sends it.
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

    public async Task<IReadOnlyList<SessionDocument>> ListAsync(DateTimeOffset since, CancellationToken cancellationToken)
    {
        var sessions = await GetContainerAsync(cancellationToken);
        // Dates are stored as ISO 8601 text in UTC, which sorts and compares like the dates themselves.
        var query = new QueryDefinition($"SELECT TOP {MaxListed} * FROM c WHERE c.updatedAt >= @since ORDER BY c.updatedAt DESC")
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

    /// <summary>The item id: the session id as System.Text.Json writes it.</summary>
    private static string Key(Guid id) => id.ToString("D");

    private async Task<Container> GetContainerAsync(CancellationToken cancellationToken)
    {
        if (container is not null) return container;
        await setupLock.WaitAsync(cancellationToken);
        try
        {
            if (container is not null) return container;
            if (options.CanCreateContainer)
            {
                Database database = await client.CreateDatabaseIfNotExistsAsync(options.Database, cancellationToken: cancellationToken);
                await database.CreateContainerIfNotExistsAsync(new ContainerProperties(options.Container, "/id"), cancellationToken: cancellationToken);
                log.LogInformation("Using Cosmos DB container {Database}/{Container}", options.Database, options.Container);
            }
            return container = client.GetContainer(options.Database, options.Container);
        }
        finally
        {
            setupLock.Release();
        }
    }
}
