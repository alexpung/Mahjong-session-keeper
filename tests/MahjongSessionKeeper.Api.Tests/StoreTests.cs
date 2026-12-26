using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MahjongSessionKeeper.Api.Hosting;
using MahjongSessionKeeper.Api.Sessions;
using MahjongSessionKeeper.Domain.Rules;
using MahjongSessionKeeper.Domain.Rules.ZungJung;
using MahjongSessionKeeper.Domain.Rules.ZungJung.Scoring;
using MahjongSessionKeeper.Api.Tournaments;
using MahjongSessionKeeper.Domain.Sessions;
using MahjongSessionKeeper.Domain.Tournaments;
using MahjongSessionKeeper.Domain.Tiles;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.DependencyInjection;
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

    private static readonly string Ann = KeeperKeys.Hash(KeeperKeys.New());
    private static readonly string Ben = KeeperKeys.Hash(KeeperKeys.New());

    private static SessionDocument Document(DateTimeOffset updated, string? owner = null)
    {
        var snapshot = WithWinningHand(updated.AddHours(-1));
        return new SessionDocument(snapshot.Id, owner ?? Ann, updated, snapshot, Ttl: 60 * 24 * 60 * 60);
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
        var someoneElses = Document(T0.AddHours(-1), owner: Ben);
        foreach (var d in new[] { old, older, newest, exactlyOnTheLine, someoneElses }) await Store.SaveAsync(d, None);

        var listed = await Store.ListAsync(Ann, T0.AddDays(-7), None);

        Assert.Equal([newest.Id, older.Id, exactlyOnTheLine.Id], listed.Select(d => d.Id).ToArray());
        Assert.Equal([someoneElses.Id], (await Store.ListAsync(Ben, T0.AddDays(-7), None)).Select(d => d.Id).ToArray());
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
        store = new FileSessionStore(Options.Create(new StorageOptions { Directory = folder }), TimeProvider.System, NullLogger<FileSessionStore>.Instance);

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
    public async Task Keeps_tournaments_beside_the_games()
    {
        var tournaments = new CosmosTournamentStore(store!);
        var now = DateTimeOffset.UtcNow;
        var game = WithWinningHand(now);
        await store!.SaveAsync(new SessionDocument(game.Id, "keeper", now, game, "GAMECODE", 1000), default);
        var made = Tournament.Create("Cup", new TournamentRules { Game = SettingsSnapshot.From(ZungJungSettings.Default) }, EntryMode.NameList, new Random(1))
            .AddPlayers(["Ann"], () => "PLAYER22");
        var saved = new TournamentDocument(Guid.NewGuid(), "keeper", "CUPCODE2", "JUDGE222", [], now, 1000, new(made),
            [new("https://fcm.googleapis.com/x", "key", "auth", "Both", true)]).With(made, now, 1000);
        await tournaments.SaveAsync(saved, default);

        foreach (var code in new[] { "CUPCODE2", "JUDGE222", "PLAYER22" }) Assert.Equal(saved.Id, (await tournaments.FindAsync(code, default))?.Id);
        Assert.Null(await tournaments.FindAsync("GAMECODE", default));
        Assert.Equal("Ann", (await tournaments.GetAsync(saved.Id, default))!.Snapshot.Tournament.Players[0].Name);
        Assert.Equal(saved.JudgePhones, (await tournaments.GetAsync(saved.Id, default))!.JudgePhones);
        Assert.Equal("first", await tournaments.KeepPushKeyAsync(() => "first", default));
        Assert.Equal("first", await tournaments.KeepPushKeyAsync(() => "second", default));
        // The same key's games and tournaments share the container and never turn up in each other's lists.
        Assert.Equal(saved.Id, Assert.Single(await tournaments.ListAsync("keeper", default)).Id);
        Assert.Equal(game.Id, Assert.Single(await store.ListAsync("keeper", now.AddDays(-1), default)).Id);

        var logo = new SavedLogo(new("tag", "data:image/png;base64,AAAA"), now.AddDays(1));
        Assert.Null(await tournaments.GetLogoAsync(saved.Id, default));
        await tournaments.SaveLogoAsync(saved.Id, logo, 1000, default);
        Assert.Equal(logo, await tournaments.GetLogoAsync(saved.Id, default));
        await tournaments.DeleteLogoAsync(saved.Id, default);
        Assert.Null(await tournaments.GetLogoAsync(saved.Id, default));

        await tournaments.DeleteAsync(saved.Id, default);
        Assert.Null(await tournaments.GetAsync(saved.Id, default));
    }

    [CosmosFact]
    public async Task Api_keeps_sessions_in_cosmos_across_restarts()
    {
        var snapshot = WithWinningHand(DateTimeOffset.UtcNow);
        var settings = new Dictionary<string, string?>
        {
            ["Cosmos:ConnectionString"] = options.ConnectionString,
            ["Cosmos:Database"] = options.Database,
        };

        var key = KeeperKeys.New();
        using (var first = new ApiFactory { ExtraSettings = settings })
        {
            var client = first.Keeper(key);
            (await client.PutAsJsonAsync($"/api/sessions/{snapshot.Id}", snapshot, SessionSnapshot.JsonOptions)).EnsureSuccessStatusCode();
        }

        // A fresh app with an empty data folder: the game can only have come from the database.
        using var second = new ApiFactory { ExtraSettings = settings };
        var again = second.Keeper(key);
        var listed = await again.GetFromJsonAsync<JsonElement>("/api/sessions");
        Assert.Contains(listed.EnumerateArray(), s => s.GetProperty("id").GetGuid() == snapshot.Id);
        var document = await again.GetFromJsonAsync<KeptSession>($"/api/sessions/{snapshot.Id}", SessionSnapshot.JsonOptions);
        Assert.NotNull(document!.Snapshot.Hands![0].Hand);
        var stored = await second.Services.GetRequiredService<ISessionStore>().GetAsync(snapshot.Id, CancellationToken.None);
        Assert.Equal(KeeperKeys.Hash(key), stored!.OwnerKeyHash);
    }
}
