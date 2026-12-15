using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MahjongSessionKeeper.Api.Sessions;
using MahjongSessionKeeper.Domain.Rules.ZungJung;
using MahjongSessionKeeper.Domain.Sessions;
using Microsoft.Extensions.DependencyInjection;

namespace MahjongSessionKeeper.Api.Tests;

public sealed class ApiTests : IDisposable
{
    private readonly List<ApiFactory> factories = [];
    private readonly ApiFactory factory;

    public ApiTests() => factory = Factory();

    public void Dispose()
    {
        foreach (var f in factories) f.Dispose();
    }

    private ApiFactory Factory(params (string Key, string Value)[] settings)
    {
        var f = new ApiFactory { ExtraSettings = settings.ToDictionary(s => s.Key, s => (string?)s.Value) };
        factories.Add(f);
        return f;
    }

    private static readonly JsonSerializerOptions Json = SessionSnapshot.JsonOptions;

    private static SessionSnapshot NewSnapshot(int hands = 1)
    {
        var t = DateTimeOffset.UtcNow;
        var s = GameSession.Start(ZungJungSettings.Default, ["Ann", "Ben", "Cai", "Dee"], new Random(1), t);
        for (var i = 0; i < hands; i++) s = s.RecordWin(i % 4, true, null, 10, ["No Terminals"], t);
        return SessionSnapshot.From(s);
    }

    private static Task<HttpResponseMessage> Save(HttpClient client, SessionSnapshot snapshot) =>
        client.PutAsJsonAsync($"/api/sessions/{snapshot.Id}", snapshot, Json);

    [Fact]
    public async Task Health_needs_no_key()
    {
        var response = await factory.CreateClient().GetAsync("/api/health");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("short")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAA0")] // 0 isn't in the alphabet
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAA")] // one too many
    public async Task Games_need_a_well_formed_key(string? key)
    {
        var client = factory.CreateClient();
        if (key is not null) client.DefaultRequestHeaders.Add(KeeperKeys.Header, key);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/sessions")).StatusCode);
        var snapshot = NewSnapshot();
        Assert.Equal(HttpStatusCode.Unauthorized, (await Save(client, snapshot)).StatusCode);
    }

    [Fact]
    public void Keys_are_read_forgivingly_and_stored_only_as_a_hash()
    {
        var key = KeeperKeys.New();
        var typed = string.Join('-', key.Chunk(4).Select(c => new string(c))).ToLowerInvariant();
        Assert.Equal(key, KeeperKeys.Normalize(typed));
        Assert.Equal(64, KeeperKeys.Hash(key).Length);
        Assert.DoesNotContain(key, KeeperKeys.Hash(key), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Game_is_saved_listed_and_read_back_with_its_key()
    {
        var key = KeeperKeys.New();
        var phone = factory.Keeper(key);
        var snapshot = NewSnapshot(hands: 2);

        var put = await Save(phone, snapshot);
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        var saved = await put.Content.ReadFromJsonAsync<JsonElement>();
        var expires = saved.GetProperty("expiresAt").GetDateTimeOffset();
        Assert.InRange(expires - DateTimeOffset.UtcNow, TimeSpan.FromDays(59.9), TimeSpan.FromDays(60.1));

        // Another phone with the same key (typed in with dashes) sees it too.
        var otherPhone = factory.Keeper(string.Join('-', key.Chunk(4).Select(c => new string(c))));
        var list = await otherPhone.GetFromJsonAsync<JsonElement>("/api/sessions");
        var summary = Assert.Single(list.EnumerateArray());
        Assert.Equal(2, summary.GetProperty("handsPlayed").GetInt32());
        Assert.False(summary.TryGetProperty("ownerKeyHash", out _));

        var document = await otherPhone.GetFromJsonAsync<JsonElement>($"/api/sessions/{snapshot.Id}");
        Assert.False(document.TryGetProperty("ownerKeyHash", out _));
        var restored = JsonSerializer.Deserialize<SessionSnapshot>(document.GetProperty("snapshot").GetRawText(), Json)!.ToSession();
        Assert.Equal(snapshot.ToSession().Scores.ToArray(), restored.Scores.ToArray());
    }

    [Fact]
    public async Task Another_key_can_neither_see_nor_change_a_game()
    {
        var ann = factory.Keeper();
        var eve = factory.Keeper();
        var snapshot = NewSnapshot();
        (await Save(ann, snapshot)).EnsureSuccessStatusCode();

        Assert.Empty((await eve.GetFromJsonAsync<JsonElement>("/api/sessions")).EnumerateArray());
        Assert.Equal(HttpStatusCode.NotFound, (await eve.GetAsync($"/api/sessions/{snapshot.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Save(eve, snapshot)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await eve.PostAsync($"/api/sessions/{snapshot.Id}/share-code", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await eve.DeleteAsync($"/api/sessions/{snapshot.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await ann.GetAsync($"/api/sessions/{snapshot.Id}")).StatusCode); // still there

        Assert.Equal(HttpStatusCode.NoContent, (await ann.DeleteAsync($"/api/sessions/{snapshot.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await ann.GetAsync($"/api/sessions/{snapshot.Id}")).StatusCode);
    }

    [Fact]
    public async Task Nothing_but_a_hash_of_the_key_is_stored()
    {
        var key = KeeperKeys.New();
        var snapshot = NewSnapshot();
        (await Save(factory.Keeper(key), snapshot)).EnsureSuccessStatusCode();
        var stored = string.Concat(Directory.EnumerateFiles(Path.Combine(factory.DataDirectory, "sessions")).Select(File.ReadAllText));
        Assert.DoesNotContain(key, stored);
        Assert.Contains(KeeperKeys.Hash(key), stored);
        Assert.Contains("\"ttl\":5184000", stored);
    }

    [Fact]
    public async Task Invalid_game_is_rejected()
    {
        var phone = factory.Keeper();
        var snapshot = NewSnapshot();

        var badPayments = snapshot with { Hands = [snapshot.Hands[0] with { Deltas = [1, 1, 1, 1] }] };
        Assert.Equal(HttpStatusCode.BadRequest, (await Save(phone, badPayments)).StatusCode);

        Assert.Equal(HttpStatusCode.BadRequest, (await phone.PutAsJsonAsync($"/api/sessions/{Guid.NewGuid()}", snapshot, Json)).StatusCode);

        var tooLong = NewSnapshot(hands: 1);
        tooLong = tooLong with { Hands = [.. Enumerable.Repeat(tooLong.Hands[0], 501)] };
        Assert.Equal(HttpStatusCode.BadRequest, (await Save(phone, tooLong)).StatusCode);
    }

    [Fact]
    public async Task One_address_can_only_start_so_many_games()
    {
        var f = Factory(("Keepers:NewGamesPerHour", "3"));
        var phone = f.Keeper();
        for (var i = 0; i < 3; i++) Assert.Equal(HttpStatusCode.OK, (await Save(phone, NewSnapshot())).StatusCode);
        var refused = await Save(f.Keeper(), NewSnapshot()); // a new key doesn't help
        Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
        Assert.True(refused.Headers.Contains("Retry-After"));
    }

    [Fact]
    public async Task A_game_can_only_be_saved_so_often()
    {
        var f = Factory(("Keepers:SavesPerMinutePerGame", "4"));
        var phone = f.Keeper();
        var snapshot = NewSnapshot();
        for (var i = 0; i < 4; i++) Assert.Equal(HttpStatusCode.OK, (await Save(phone, snapshot)).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await Save(phone, snapshot)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Save(phone, NewSnapshot())).StatusCode); // other games are fine
    }

    [Fact]
    public async Task Past_the_limit_for_everyone_the_server_says_it_is_busy()
    {
        var f = Factory(("Keepers:SavesPerMinuteInAll", "3"));
        for (var i = 0; i < 3; i++) Assert.Equal(HttpStatusCode.OK, (await Save(f.Keeper(), NewSnapshot())).StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await Save(f.Keeper(), NewSnapshot())).StatusCode);
    }

    [Fact]
    public async Task One_address_can_only_call_so_often()
    {
        var f = Factory(("Keepers:RequestsPerMinute", "5"));
        var phone = f.Keeper();
        for (var i = 0; i < 5; i++) Assert.Equal(HttpStatusCode.OK, (await phone.GetAsync("/api/sessions")).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await phone.GetAsync("/api/sessions")).StatusCode);
    }

    [Fact]
    public async Task Games_survive_a_restart_until_they_expire()
    {
        var phone = factory.Keeper();
        var snapshot = NewSnapshot();
        (await Save(phone, snapshot)).EnsureSuccessStatusCode();

        // A second app over the same folder: a restarted server.
        var dir = factory.DataDirectory;
        using var restarted = new ApiFactory();
        var store = restarted.WithWebHostBuilder(b => b.UseSetting("Storage:Directory", dir))
            .Services.GetRequiredService<ISessionStore>();
        var kept = await store.GetAsync(snapshot.Id, CancellationToken.None);
        Assert.NotNull(kept);

        // Expired (as Cosmos DB's time to live would remove it): gone after the next restart.
        await store.SaveAsync(kept! with { UpdatedAt = DateTimeOffset.UtcNow.AddDays(-61) }, CancellationToken.None);
        using var again = new ApiFactory();
        var later = again.WithWebHostBuilder(b => b.UseSetting("Storage:Directory", dir)).Services.GetRequiredService<ISessionStore>();
        Assert.Null(await later.GetAsync(snapshot.Id, CancellationToken.None));
    }

    [Fact]
    public async Task Cors_allows_the_github_pages_site_only()
    {
        var client = factory.CreateClient();
        async Task<string?> Preflight(string origin)
        {
            var request = new HttpRequestMessage(HttpMethod.Options, "/api/sessions");
            request.Headers.Add("Origin", origin);
            request.Headers.Add("Access-Control-Request-Method", "PUT");
            request.Headers.Add("Access-Control-Request-Headers", "content-type,x-keeper-key");
            var response = await client.SendAsync(request);
            return response.Headers.TryGetValues("Access-Control-Allow-Origin", out var v) ? v.Single() : null;
        }

        Assert.Equal("https://alexpung.github.io", await Preflight("https://alexpung.github.io"));
        Assert.Null(await Preflight("https://evil.example"));
    }
}
