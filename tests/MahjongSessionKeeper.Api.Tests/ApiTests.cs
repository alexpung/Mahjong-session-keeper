using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using MahjongSessionKeeper.Domain.Rules.ZungJung;
using MahjongSessionKeeper.Domain.Sessions;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;

namespace MahjongSessionKeeper.Api.Tests;

public sealed class ApiTests : IDisposable
{
    private readonly ApiFactory factory = new();

    public void Dispose() => factory.Dispose();

    private static readonly JsonSerializerOptions Json = SessionSnapshot.JsonOptions;

    private async Task<HttpClient> SignedIn(string email, string name = "Player")
    {
        var client = factory.CreateClient();
        var response = await client.PostAsJsonAsync("/api/auth/google", new { credential = $"google:{email}:{name}" });
        response.EnsureSuccessStatusCode();
        var token = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").GetString();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private static SessionSnapshot NewSnapshot(int hands = 1)
    {
        var t = DateTimeOffset.UtcNow;
        var s = GameSession.Start(ZungJungSettings.Default, ["Ann", "Ben", "Cai", "Dee"], new Random(1), t);
        for (var i = 0; i < hands; i++) s = s.RecordWin(i % 4, true, null, 10, ["No Terminals"], t);
        return SessionSnapshot.From(s);
    }

    [Fact]
    public async Task Health_needs_no_sign_in()
    {
        var response = await factory.CreateClient().GetAsync("/api/health");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("/api/me")]
    [InlineData("/api/sessions")]
    public async Task Everything_else_needs_sign_in(string path)
    {
        var response = await factory.CreateClient().GetAsync(path);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Allowed_account_signs_in_case_insensitively()
    {
        var client = await SignedIn("ben@example.com", "Ben");
        var me = await client.GetFromJsonAsync<JsonElement>("/api/me");
        Assert.Equal("ben@example.com", me.GetProperty("email").GetString());
        Assert.Equal("Ben", me.GetProperty("name").GetString());
    }

    [Fact]
    public async Task Account_not_on_the_list_is_refused()
    {
        var response = await factory.CreateClient().PostAsJsonAsync("/api/auth/google", new { credential = "google:eve@example.com:Eve" });
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Invalid_google_token_is_refused()
    {
        var response = await factory.CreateClient().PostAsJsonAsync("/api/auth/google", new { credential = "forged" });
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Made_up_bearer_token_is_refused()
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "not-a-token");
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/me")).StatusCode);
    }

    [Fact]
    public async Task Session_is_saved_listed_and_read_back()
    {
        var ann = await SignedIn("ann@example.com", "Ann");
        var snapshot = NewSnapshot(hands: 2);

        var put = await ann.PutAsJsonAsync($"/api/sessions/{snapshot.Id}", snapshot, Json);
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);

        var list = await ann.GetFromJsonAsync<JsonElement>("/api/sessions");
        var summary = Assert.Single(list.EnumerateArray());
        Assert.Equal("Ann", summary.GetProperty("ownerName").GetString());
        Assert.True(summary.GetProperty("mine").GetBoolean());
        Assert.Equal(2, summary.GetProperty("handsPlayed").GetInt32());

        var document = await ann.GetFromJsonAsync<JsonElement>($"/api/sessions/{snapshot.Id}");
        var restored = JsonSerializer.Deserialize<SessionSnapshot>(document.GetProperty("snapshot").GetRawText(), Json)!.ToSession();
        Assert.Equal(snapshot.ToSession().Scores.ToArray(), restored.Scores.ToArray());
    }

    [Fact]
    public async Task Only_the_owner_can_change_or_remove_a_session()
    {
        var ann = await SignedIn("ann@example.com", "Ann");
        var ben = await SignedIn("ben@example.com", "Ben");
        var snapshot = NewSnapshot();
        (await ann.PutAsJsonAsync($"/api/sessions/{snapshot.Id}", snapshot, Json)).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.OK, (await ben.GetAsync($"/api/sessions/{snapshot.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await ben.PutAsJsonAsync($"/api/sessions/{snapshot.Id}", snapshot, Json)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await ben.DeleteAsync($"/api/sessions/{snapshot.Id}")).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await ann.DeleteAsync($"/api/sessions/{snapshot.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await ann.GetAsync($"/api/sessions/{snapshot.Id}")).StatusCode);
    }

    [Fact]
    public async Task Invalid_session_is_rejected()
    {
        var ann = await SignedIn("ann@example.com");
        var snapshot = NewSnapshot();

        var badPayments = snapshot with { Hands = [snapshot.Hands[0] with { Deltas = [1, 1, 1, 1] }] };
        Assert.Equal(HttpStatusCode.BadRequest, (await ann.PutAsJsonAsync($"/api/sessions/{snapshot.Id}", badPayments, Json)).StatusCode);

        Assert.Equal(HttpStatusCode.BadRequest, (await ann.PutAsJsonAsync($"/api/sessions/{Guid.NewGuid()}", snapshot, Json)).StatusCode);

        var tooLong = NewSnapshot(hands: 1);
        tooLong = tooLong with { Hands = [.. Enumerable.Repeat(tooLong.Hands[0], 501)] };
        Assert.Equal(HttpStatusCode.BadRequest, (await ann.PutAsJsonAsync($"/api/sessions/{tooLong.Id}", tooLong, Json)).StatusCode);
    }

    [Fact]
    public async Task Sessions_survive_a_restart()
    {
        var ann = await SignedIn("ann@example.com");
        var snapshot = NewSnapshot();
        (await ann.PutAsJsonAsync($"/api/sessions/{snapshot.Id}", snapshot, Json)).EnsureSuccessStatusCode();

        // A second app over the same folder: a restarted server.
        var dir = factory.DataDirectory;
        using var restarted = new ApiFactory();
        var store = restarted.WithWebHostBuilder(b => b.UseSetting("Storage:Directory", dir))
            .Services.GetRequiredService<MahjongSessionKeeper.Api.Sessions.ISessionStore>();
        Assert.NotNull(await store.GetAsync(snapshot.Id, CancellationToken.None));
    }

    [Fact]
    public async Task Cors_allows_the_github_pages_site_only()
    {
        var client = factory.CreateClient();
        async Task<string?> Preflight(string origin)
        {
            var request = new HttpRequestMessage(HttpMethod.Options, "/api/sessions");
            request.Headers.Add("Origin", origin);
            request.Headers.Add("Access-Control-Request-Method", "GET");
            request.Headers.Add("Access-Control-Request-Headers", "authorization");
            var response = await client.SendAsync(request);
            return response.Headers.TryGetValues("Access-Control-Allow-Origin", out var v) ? v.Single() : null;
        }

        Assert.Equal("https://alexpung.github.io", await Preflight("https://alexpung.github.io"));
        Assert.Null(await Preflight("https://evil.example"));
    }

    [Fact]
    public async Task Display_hears_updates_live()
    {
        var ann = await SignedIn("ann@example.com", "Ann");
        var display = await SignedIn("ben@example.com", "Ben");
        var token = display.DefaultRequestHeaders.Authorization!.Parameter;

        var snapshot = NewSnapshot();
        (await ann.PutAsJsonAsync($"/api/sessions/{snapshot.Id}", snapshot, Json)).EnsureSuccessStatusCode();

        var server = factory.Server;
        await using var connection = new HubConnectionBuilder()
            .WithUrl(new Uri(server.BaseAddress, "hubs/sessions"), o =>
            {
                o.HttpMessageHandlerFactory = _ => server.CreateHandler();
                o.Transports = HttpTransportType.LongPolling;
                o.AccessTokenProvider = () => Task.FromResult<string?>(token);
            })
            .AddJsonProtocol(o => o.PayloadSerializerOptions = Json)
            .Build();

        var updated = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        var listChanged = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        connection.On<JsonElement>("SessionUpdated", d => updated.TrySetResult(d));
        connection.On("SessionsChanged", () => listChanged.TrySetResult());
        await connection.StartAsync();
        await connection.InvokeAsync("Watch", snapshot.Id, (Guid?)null);

        var next = SessionSnapshot.From(snapshot.ToSession().RecordDraw(DateTimeOffset.UtcNow));
        (await ann.PutAsJsonAsync($"/api/sessions/{snapshot.Id}", next, Json)).EnsureSuccessStatusCode();

        var document = await updated.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await listChanged.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(2, document.GetProperty("snapshot").GetProperty("hands").GetArrayLength());
    }

    [Fact]
    public async Task Hub_refuses_connections_without_sign_in()
    {
        var server = factory.Server;
        await using var connection = new HubConnectionBuilder()
            .WithUrl(new Uri(server.BaseAddress, "hubs/sessions"), o =>
            {
                o.HttpMessageHandlerFactory = _ => server.CreateHandler();
                o.Transports = HttpTransportType.LongPolling;
            })
            .Build();
        var error = await Assert.ThrowsAsync<HttpRequestException>(() => connection.StartAsync());
        Assert.Equal(HttpStatusCode.Unauthorized, error.StatusCode);
    }
}

public sealed class AllowListTests
{
    [Fact]
    public void Removing_an_address_locks_the_account_out()
    {
        var options = new MutableOptions { CurrentValue = new() { AllowedEmails = "ann@example.com;ben@example.com" } };
        var list = new MahjongSessionKeeper.Api.Auth.AllowList(options);
        Assert.True(list.IsAllowed("BEN@example.com"));

        options.CurrentValue = new() { AllowedEmails = "ann@example.com" };
        Assert.False(list.IsAllowed("ben@example.com"));
        Assert.False(list.IsAllowed(""));
    }

    [Fact]
    public void Empty_list_fails_closed()
    {
        var list = new MahjongSessionKeeper.Api.Auth.AllowList(new MutableOptions { CurrentValue = new() });
        Assert.False(list.IsConfigured);
        Assert.False(list.IsAllowed("ann@example.com"));
    }

    private sealed class MutableOptions : Microsoft.Extensions.Options.IOptionsMonitor<MahjongSessionKeeper.Api.Auth.AuthOptions>
    {
        public MahjongSessionKeeper.Api.Auth.AuthOptions CurrentValue { get; set; } = new();
        public MahjongSessionKeeper.Api.Auth.AuthOptions Get(string? name) => CurrentValue;
        public IDisposable? OnChange(Action<MahjongSessionKeeper.Api.Auth.AuthOptions, string?> listener) => null;
    }
}
