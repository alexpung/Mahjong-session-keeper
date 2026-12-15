using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using MahjongSessionKeeper.Api.Sessions;
using MahjongSessionKeeper.Domain.Rules.ZungJung;
using MahjongSessionKeeper.Domain.Sessions;

namespace MahjongSessionKeeper.Api.Tests;

/// <summary>Guests watch a table with its share code, without signing in, and can't guess or flood their way in.</summary>
public sealed class GuestTests : IDisposable
{
    private readonly List<ApiFactory> factories = [];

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

    private static async Task<HttpClient> SignedIn(ApiFactory factory, string email, string name)
    {
        var client = factory.CreateClient();
        var response = await client.PostAsJsonAsync("/api/auth/google", new { credential = $"google:{email}:{name}" });
        response.EnsureSuccessStatusCode();
        var token = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").GetString();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private static SessionSnapshot NewSnapshot()
    {
        var t = DateTimeOffset.UtcNow;
        var s = GameSession.Start(ZungJungSettings.Default, ["Ann", "Ben", "Cai", "Dee"], new Random(1), t)
            .RecordWin(0, true, null, 10, ["No Terminals"], t);
        return SessionSnapshot.From(s);
    }

    /// <summary>Saves a new session as Ann and returns its share code.</summary>
    private static async Task<(SessionSnapshot Snapshot, string Code, HttpClient Ann)> Shared(ApiFactory factory)
    {
        var ann = await SignedIn(factory, "ann@example.com", "Ann");
        var snapshot = NewSnapshot();
        var saved = await ann.PutAsJsonAsync($"/api/sessions/{snapshot.Id}", snapshot, SessionSnapshot.JsonOptions);
        saved.EnsureSuccessStatusCode();
        var code = (await saved.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("shareCode").GetString()!;
        return (snapshot, code, ann);
    }

    [Fact]
    public async Task Saving_gives_the_session_a_share_code_that_stays()
    {
        var f = Factory();
        var (snapshot, code, ann) = await Shared(f);

        Assert.Equal(code, ShareCodes.Normalize(code));
        var again = await ann.PutAsJsonAsync($"/api/sessions/{snapshot.Id}", snapshot, SessionSnapshot.JsonOptions);
        Assert.Equal(code, (await again.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("shareCode").GetString());
        var document = await ann.GetFromJsonAsync<JsonElement>($"/api/sessions/{snapshot.Id}");
        Assert.Equal(code, document.GetProperty("shareCode").GetString());
    }

    [Fact]
    public async Task A_guest_sees_the_table_but_not_who_keeps_it()
    {
        var f = Factory();
        var (snapshot, code, _) = await Shared(f);
        var guest = f.CreateClient();

        // Typed in lower case with the dash, as people do.
        var response = await guest.GetAsync($"/api/watch/{ShareCodes.Display(code).ToLowerInvariant()}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var text = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("ann@example.com", text);
        Assert.DoesNotContain(snapshot.Id.ToString(), text);
        Assert.DoesNotContain(code, text);
        var table = JsonSerializer.Deserialize<GuestTable>(text, SessionSnapshot.JsonOptions)!;
        var session = table.Snapshot.ToSession();
        Assert.Equal(["Ann", "Ben", "Cai", "Dee"], session.Players.ToArray());
        Assert.Single(session.Hands);
        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
    }

    [Fact]
    public async Task An_unchanged_table_answers_not_modified()
    {
        var f = Factory();
        var (_, code, _) = await Shared(f);
        var guest = f.CreateClient();
        var first = await guest.GetAsync($"/api/watch/{code}");
        var etag = first.Headers.ETag!;

        var request = new HttpRequestMessage(HttpMethod.Get, $"/api/watch/{code}");
        request.Headers.IfNoneMatch.Add(etag);
        var second = await guest.SendAsync(request);

        Assert.Equal(HttpStatusCode.NotModified, second.StatusCode);
    }

    [Theory]
    [InlineData("ABCD2345")]
    [InlineData("not-a-code")]
    [InlineData("ABCDEFGHJKMNPQRSTUVWXYZ23456789")]
    [InlineData("ABCD-234O")]
    public async Task Wrong_codes_find_nothing(string code)
    {
        var f = Factory();
        await Shared(f);
        var response = await f.CreateClient().GetAsync($"/api/watch/{Uri.EscapeDataString(code)}");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Guessing_shuts_the_guesser_out_even_for_the_right_code()
    {
        var f = Factory(("Guests:FailedCodesAllowed", "3"));
        var (_, code, _) = await Shared(f);
        var guest = f.CreateClient();

        for (var i = 0; i < 3; i++)
            Assert.Equal(HttpStatusCode.NotFound, (await guest.GetAsync($"/api/watch/{ShareCodes.New()}")).StatusCode);
        var locked = await guest.GetAsync($"/api/watch/{code}");

        Assert.Equal(HttpStatusCode.TooManyRequests, locked.StatusCode);
        Assert.True(locked.Headers.RetryAfter?.Delta > TimeSpan.Zero);
    }

    [Fact]
    public async Task Too_many_requests_from_one_address_are_refused()
    {
        var f = Factory(("Guests:RequestsPerMinute", "5"));
        var (_, code, _) = await Shared(f);
        var guest = f.CreateClient();

        for (var i = 0; i < 5; i++) Assert.Equal(HttpStatusCode.OK, (await guest.GetAsync($"/api/watch/{code}")).StatusCode);
        var refused = await guest.GetAsync($"/api/watch/{code}");

        Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
    }

    [Fact]
    public async Task The_database_is_asked_only_so_often_in_all()
    {
        var f = Factory(("Guests:LookupsPerMinute", "2"), ("Guests:FailedCodesAllowed", "100"));
        await Shared(f);
        var guest = f.CreateClient();

        await guest.GetAsync($"/api/watch/{ShareCodes.New()}");
        await guest.GetAsync($"/api/watch/{ShareCodes.New()}");
        var busy = await guest.GetAsync($"/api/watch/{ShareCodes.New()}");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, busy.StatusCode);
    }

    [Fact]
    public async Task The_keeper_can_replace_the_code_and_the_old_one_stops_working()
    {
        var f = Factory();
        var (snapshot, code, ann) = await Shared(f);
        var guest = f.CreateClient();
        Assert.Equal(HttpStatusCode.OK, (await guest.GetAsync($"/api/watch/{code}")).StatusCode);

        var ben = await SignedIn(f, "ben@example.com", "Ben");
        Assert.Equal(HttpStatusCode.Forbidden, (await ben.PostAsync($"/api/sessions/{snapshot.Id}/share-code", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await guest.PostAsync($"/api/sessions/{snapshot.Id}/share-code", null)).StatusCode);

        var replaced = await ann.PostAsync($"/api/sessions/{snapshot.Id}/share-code", null);
        var newCode = (await replaced.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("shareCode").GetString()!;

        Assert.NotEqual(code, newCode);
        Assert.Equal(HttpStatusCode.NotFound, (await guest.GetAsync($"/api/watch/{code}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await guest.GetAsync($"/api/watch/{newCode}")).StatusCode);
    }

    [Fact]
    public async Task A_removed_session_can_no_longer_be_watched()
    {
        var f = Factory();
        var (snapshot, code, ann) = await Shared(f);
        var guest = f.CreateClient();
        Assert.Equal(HttpStatusCode.OK, (await guest.GetAsync($"/api/watch/{code}")).StatusCode);

        await ann.DeleteAsync($"/api/sessions/{snapshot.Id}");

        Assert.Equal(HttpStatusCode.NotFound, (await guest.GetAsync($"/api/watch/{code}")).StatusCode);
    }

    [Fact]
    public async Task An_old_table_can_no_longer_be_watched()
    {
        var f = Factory(("Guests:ViewHours", "0"));
        var (_, code, _) = await Shared(f);
        await Task.Delay(20);

        Assert.Equal(HttpStatusCode.NotFound, (await f.CreateClient().GetAsync($"/api/watch/{code}")).StatusCode);
    }

    [Fact]
    public async Task Guests_cant_reach_anything_else()
    {
        var f = Factory();
        var (snapshot, _, _) = await Shared(f);
        var guest = f.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await guest.GetAsync($"/api/sessions/{snapshot.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await guest.PutAsJsonAsync("/api/watch/ABCD2345", snapshot, SessionSnapshot.JsonOptions)).StatusCode);
    }

    [Theory]
    [InlineData("abcd-2345", "ABCD2345")]
    [InlineData(" ABCD 2345 ", "ABCD2345")]
    [InlineData("ABCD234", null)]
    [InlineData("ABCD23456", null)]
    [InlineData("ABCD-23I5", null)]
    [InlineData("ＡBCD2345", null)]
    [InlineData("", null)]
    public void Codes_are_read_forgivingly_but_strictly(string input, string? expected) =>
        Assert.Equal(expected, ShareCodes.Normalize(input));
}
