using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using MahjongSessionKeeper.Api.Auth;
using MahjongSessionKeeper.Api.Sessions;
using MahjongSessionKeeper.Domain.Rules;
using MahjongSessionKeeper.Domain.Rules.ZungJung;
using MahjongSessionKeeper.Domain.Rules.ZungJung.Scoring;
using MahjongSessionKeeper.Domain.Sessions;
using MahjongSessionKeeper.Domain.Tiles;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace MahjongSessionKeeper.Api.Tests;

/// <summary>
/// Runs only when COSMOS_TEST_CONNECTION_STRING points at a Cosmos DB account or the emulator, e.g.
/// <c>docker run -p 8081:8081 mcr.microsoft.com/cosmosdb/linux/azure-cosmos-emulator:vnext-preview</c> and
/// <c>AccountEndpoint=http://localhost:8081/;AccountKey=C2y6yDjf5/R+ob0N8A7Cgv30VRDJIWEHLM+4QDU5DE2nQ9nDuVTqobD4b8mGGyPMbIZnqyMsEcaGQy67XIw/Jw==</c>
/// (the emulator's published key).
/// </summary>
public sealed class CosmosFactAttribute : FactAttribute
{
    public static string? ConnectionString => Environment.GetEnvironmentVariable("COSMOS_TEST_CONNECTION_STRING") is { Length: > 0 } s ? s : null;

    public CosmosFactAttribute()
    {
        if (ConnectionString is null) Skip = "Set COSMOS_TEST_CONNECTION_STRING to run the Cosmos DB tests.";
    }
}

/// <summary>What every session store must do, whichever kind it is.</summary>
public abstract class StoreContract
{
    protected static readonly DateTimeOffset T0 = new(2026, 12, 15, 19, 0, 0, TimeSpan.Zero);

    protected abstract ISessionStore Store { get; }

    private static readonly CancellationToken None = CancellationToken.None;

    /// <summary>A session whose one hand was won with a photographed hand, as the phone saves it.</summary>
    internal static SessionSnapshot WithWinningHand(DateTimeOffset at)
    {
        var hand = new WinningHand(Tile.ParseMany("234m345p66s777z"), [Meld.Pung(Tile.Parse("5s"))],
            Tile.Parse("7z"), SelfDrawn: false, Wind.South);
        var score = ZungJungScorer.Score(hand, ZungJungSettings.Default);
        var session = GameSession.Start(ZungJungSettings.Default, ["Ann", "Ben", "Cai", "Dee"], new Random(3), at)
            .RecordWin(1, false, 2, score.Value!.Value, score.Patterns.Select(p => p.Name), at.AddMinutes(5), WinDetails.From(hand, score));
        return SessionSnapshot.From(session);
    }

    private static SessionDocument Document(DateTimeOffset updated, string owner = "ann@example.com")
    {
        var snapshot = WithWinningHand(updated.AddHours(-1));
        return new SessionDocument(snapshot.Id, owner, "Ann", updated, snapshot);
    }

    private static string Json(object value) => JsonSerializer.Serialize(value, SessionSnapshot.JsonOptions);

    protected async Task Keeps_a_session_with_its_winning_hand()
    {
        var saved = Document(T0);
        await Store.SaveAsync(saved, None);

        var read = await Store.GetAsync(saved.Id, None);

        Assert.NotNull(read);
        Assert.Equal(Json(saved), Json(read));
        var win = Assert.IsType<WinRecord>(read.Snapshot.ToSession().Hands.Single());
        Assert.NotNull(win.Details);
        Assert.Equal("7z", win.Details.WinningTile.ToString());
        Assert.Single(win.Details.Melds);
    }

    protected async Task Saving_again_replaces_the_session()
    {
        var first = Document(T0);
        await Store.SaveAsync(first, None);
        var later = first with { UpdatedAt = T0.AddMinutes(3), Snapshot = SessionSnapshot.From(first.Snapshot.ToSession().RecordDraw(T0.AddMinutes(3))) };
        await Store.SaveAsync(later, None);

        var read = await Store.GetAsync(first.Id, None);

        Assert.Equal(2, read!.Snapshot.Hands!.Count);
        Assert.Equal(T0.AddMinutes(3), read.UpdatedAt);
    }

    protected async Task Lists_recent_sessions_newest_first()
    {
        var old = Document(T0.AddDays(-8));
        var older = Document(T0.AddHours(-2));
        var newest = Document(T0.AddMilliseconds(-1500));
        var exactlyOnTheLine = Document(T0.AddDays(-7));
        foreach (var d in new[] { old, older, newest, exactlyOnTheLine }) await Store.SaveAsync(d, None);

        var listed = await Store.ListAsync(T0.AddDays(-7), None);

        Assert.Equal([newest.Id, older.Id, exactlyOnTheLine.Id], listed.Select(d => d.Id).ToArray());
    }

    protected async Task Finds_a_session_by_its_share_code()
    {
        var shared = Document(T0) with { ShareCode = "ABCD2345" };
        await Store.SaveAsync(shared, None);
        await Store.SaveAsync(Document(T0.AddMinutes(1)) with { ShareCode = "WXYZ6789" }, None);
        await Store.SaveAsync(Document(T0.AddMinutes(2)), None);

        Assert.Equal(shared.Id, (await Store.FindByShareCodeAsync("ABCD2345", None))?.Id);
        Assert.Null(await Store.FindByShareCodeAsync("ABCD2346", None));
        Assert.Null(await Store.FindByShareCodeAsync("abcd2345", None));
    }

    protected async Task Removes_a_session()
    {
        var saved = Document(T0);
        await Store.SaveAsync(saved, None);

        Assert.True(await Store.DeleteAsync(saved.Id, None));
        Assert.False(await Store.DeleteAsync(saved.Id, None));
        Assert.Null(await Store.GetAsync(saved.Id, None));
        Assert.Null(await Store.GetAsync(Guid.NewGuid(), None));
    }
}

public sealed class FileStoreTests : StoreContract, IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "msk-store-tests", Guid.NewGuid().ToString("N"));
    private readonly FileSessionStore store;

    public FileStoreTests() =>
        store = new FileSessionStore(Options.Create(new StorageOptions { Directory = folder }), NullLogger<FileSessionStore>.Instance);

    protected override ISessionStore Store => store;

    public void Dispose()
    {
        try { Directory.Delete(folder, recursive: true); } catch (IOException) { }
    }

    [Fact] public Task Keeps_a_session_with_its_winning_hand_() => Keeps_a_session_with_its_winning_hand();
    [Fact] public Task Saving_again_replaces_the_session_() => Saving_again_replaces_the_session();
    [Fact] public Task Lists_recent_sessions_newest_first_() => Lists_recent_sessions_newest_first();
    [Fact] public Task Removes_a_session_() => Removes_a_session();
    [Fact] public Task Finds_a_session_by_its_share_code_() => Finds_a_session_by_its_share_code();
}

/// <summary>The same checks against Cosmos DB, each test class in a database of its own that is removed afterwards.</summary>
public sealed class CosmosStoreTests : StoreContract, IAsyncLifetime
{
    private readonly CosmosOptions options = new()
    {
        ConnectionString = CosmosFactAttribute.ConnectionString,
        Database = "msk-tests-" + Guid.NewGuid().ToString("N")[..12],
    };

    private CosmosClient? client;
    private CosmosSessionStore? store;

    protected override ISessionStore Store => store!;

    public Task InitializeAsync()
    {
        if (options.ConnectionString is null) return Task.CompletedTask;
        client = CosmosSessionStore.CreateClient(options);
        store = new CosmosSessionStore(client, Options.Create(options), NullLogger<CosmosSessionStore>.Instance);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        if (client is null) return;
        try { await client.GetDatabase(options.Database).DeleteAsync(); }
        catch (CosmosException e) when (e.StatusCode == HttpStatusCode.NotFound) { }
        client.Dispose();
    }

    [CosmosFact] public Task Keeps_a_session_with_its_winning_hand_() => Keeps_a_session_with_its_winning_hand();
    [CosmosFact] public Task Saving_again_replaces_the_session_() => Saving_again_replaces_the_session();
    [CosmosFact] public Task Lists_recent_sessions_newest_first_() => Lists_recent_sessions_newest_first();
    [CosmosFact] public Task Removes_a_session_() => Removes_a_session();
    [CosmosFact] public Task Finds_a_session_by_its_share_code_() => Finds_a_session_by_its_share_code();

    [CosmosFact]
    public async Task Api_keeps_sessions_in_cosmos_across_restarts()
    {
        var snapshot = WithWinningHand(DateTimeOffset.UtcNow);
        var settings = new Dictionary<string, string?>
        {
            ["Cosmos:ConnectionString"] = options.ConnectionString,
            ["Cosmos:Database"] = options.Database,
        };

        using (var first = new ApiFactory { ExtraSettings = settings })
        {
            var client = await SignIn(first);
            (await client.PutAsJsonAsync($"/api/sessions/{snapshot.Id}", snapshot, SessionSnapshot.JsonOptions)).EnsureSuccessStatusCode();
        }

        // A fresh app with an empty data folder: the session can only have come from the database.
        using var second = new ApiFactory { ExtraSettings = settings };
        var again = await SignIn(second);
        var listed = await again.GetFromJsonAsync<JsonElement>("/api/sessions");
        Assert.Contains(listed.EnumerateArray(), s => s.GetProperty("id").GetGuid() == snapshot.Id);
        var document = await again.GetFromJsonAsync<SessionDocument>($"/api/sessions/{snapshot.Id}", SessionSnapshot.JsonOptions);
        Assert.Equal("ann@example.com", document!.OwnerEmail);
        Assert.NotNull(document.Snapshot.Hands![0].Hand);
    }

    private static async Task<HttpClient> SignIn(ApiFactory factory)
    {
        var client = factory.CreateClient();
        var response = await client.PostAsJsonAsync("/api/auth/google", new { credential = "google:ann@example.com:Ann" });
        response.EnsureSuccessStatusCode();
        var token = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").GetString();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }
}
