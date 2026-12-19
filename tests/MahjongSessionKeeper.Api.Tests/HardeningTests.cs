using System.Net;
using System.Net.Http.Json;
using MahjongSessionKeeper.Api.Hosting;
using MahjongSessionKeeper.Api.Sessions;
using MahjongSessionKeeper.Domain.Rules.ZungJung;
using MahjongSessionKeeper.Domain.Sessions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace MahjongSessionKeeper.Api.Tests;

/// <summary>Limits that hold behind Cloudflare, Turnstile on new games, and a cap on reads for everyone.</summary>
public sealed class HardeningTests : IDisposable
{
    private readonly List<ApiFactory> factories = [];

    public void Dispose()
    {
        foreach (var f in factories) f.Dispose();
    }

    private ApiFactory Factory(Action<IServiceCollection>? services, params (string Key, string Value)[] settings)
    {
        var f = new ApiFactory { ExtraSettings = settings.ToDictionary(s => s.Key, s => (string?)s.Value), TestServices = services };
        factories.Add(f);
        return f;
    }

    private static SessionSnapshot NewSnapshot()
    {
        var t = DateTimeOffset.UtcNow;
        return SessionSnapshot.From(GameSession.Start(ZungJungSettings.Default, ["Ann", "Ben", "Cai", "Dee"], new Random(1), t));
    }

    private static HttpContext Request(string remote, string? cfConnectingIp = null)
    {
        var http = new DefaultHttpContext();
        http.Connection.RemoteIpAddress = IPAddress.Parse(remote);
        if (cfConnectingIp is not null) http.Request.Headers[ClientAddress.CloudflareHeader] = cfConnectingIp;
        return http;
    }

    [Fact]
    public void Behind_cloudflare_the_player_is_counted_not_the_proxy()
    {
        Assert.Equal("203.0.113.7", ClientAddress.Key(Request("172.70.1.2", "203.0.113.7")));
        Assert.Equal("2001:db8:1:2::", ClientAddress.Key(Request("2606:4700::1", "2001:db8:1:2:aaaa:bbbb:cccc:dddd")));
    }

    [Fact]
    public void The_cloudflare_header_is_ignored_from_anyone_else()
    {
        Assert.Equal("198.51.100.9", ClientAddress.Key(Request("198.51.100.9", "203.0.113.7")));
        Assert.Equal("198.51.100.9", ClientAddress.Key(Request("::ffff:198.51.100.9", "203.0.113.7")));
        Assert.Equal("172.70.1.2", ClientAddress.Key(Request("172.70.1.2", "not an address")));
    }

    [Fact]
    public void Wrong_codes_count_per_ipv6_56()
    {
        var a = Request("2001:db8:1:2201::1");
        var b = Request("2001:db8:1:22ff::1");
        Assert.Equal(GuestGuard.LockoutKey(a), GuestGuard.LockoutKey(b));
        Assert.NotEqual(GuestGuard.ClientKey(a), GuestGuard.ClientKey(b));
        Assert.Equal("2001:db8:1:2200::", GuestGuard.LockoutKey(a));
    }

    private sealed class FakeTurnstile : ITurnstile
    {
        public bool IsEnabled => true;
        public int Calls;

        public Task<bool> VerifyAsync(string? token, string? remoteIp, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Calls);
            return Task.FromResult(token == "good");
        }
    }

    [Fact]
    public async Task With_turnstile_a_new_game_needs_a_token_but_later_saves_do_not()
    {
        var turnstile = new FakeTurnstile();
        var f = Factory(s => s.AddSingleton<ITurnstile>(turnstile));
        var phone = f.Keeper();
        var snapshot = NewSnapshot();

        var none = await phone.PutAsJsonAsync($"/api/sessions/{snapshot.Id}", snapshot, SessionSnapshot.JsonOptions);
        Assert.Equal(HttpStatusCode.PreconditionRequired, none.StatusCode);

        var bad = new HttpRequestMessage(HttpMethod.Put, $"/api/sessions/{snapshot.Id}") { Content = JsonContent.Create(snapshot, options: SessionSnapshot.JsonOptions) };
        bad.Headers.Add(CloudflareTurnstile.Header, "forged");
        Assert.Equal(HttpStatusCode.PreconditionRequired, (await phone.SendAsync(bad)).StatusCode);

        var good = new HttpRequestMessage(HttpMethod.Put, $"/api/sessions/{snapshot.Id}") { Content = JsonContent.Create(snapshot, options: SessionSnapshot.JsonOptions) };
        good.Headers.Add(CloudflareTurnstile.Header, "good");
        Assert.Equal(HttpStatusCode.OK, (await phone.SendAsync(good)).StatusCode);

        var calls = turnstile.Calls;
        var again = await phone.PutAsJsonAsync($"/api/sessions/{snapshot.Id}", snapshot, SessionSnapshot.JsonOptions);
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Equal(calls, turnstile.Calls);
    }

    [Fact]
    public async Task Without_a_secret_turnstile_is_off()
    {
        var f = Factory(null);
        var snapshot = NewSnapshot();
        var saved = await f.Keeper().PutAsJsonAsync($"/api/sessions/{snapshot.Id}", snapshot, SessionSnapshot.JsonOptions);
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
    }

    [Fact]
    public async Task Past_the_read_limit_for_everyone_the_server_says_it_is_busy()
    {
        var f = Factory(null, ("Keepers:ReadsPerMinuteInAll", "3"));
        for (var i = 0; i < 3; i++) Assert.Equal(HttpStatusCode.OK, (await f.Keeper().GetAsync("/api/sessions")).StatusCode);
        var busy = await f.Keeper().GetAsync($"/api/sessions/{Guid.NewGuid()}");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, busy.StatusCode);
        Assert.True(busy.Headers.Contains("Retry-After"));
    }

    [Fact]
    public async Task Huge_payments_are_a_bad_request_not_a_crash()
    {
        var f = Factory(null);
        var t = DateTimeOffset.UtcNow;
        var snapshot = SessionSnapshot.From(GameSession.Start(ZungJungSettings.Default, ["Ann", "Ben", "Cai", "Dee"], new Random(1), t)
            .RecordWin(0, true, null, 10, ["No Terminals"], t));
        snapshot = snapshot with { Hands = [snapshot.Hands[0] with { Deltas = [int.MaxValue, int.MaxValue, 2, 0] }] };
        var saved = await f.Keeper().PutAsJsonAsync($"/api/sessions/{snapshot.Id}", snapshot, SessionSnapshot.JsonOptions);
        Assert.Equal(HttpStatusCode.BadRequest, saved.StatusCode);
    }

    [Fact]
    public async Task Cors_lets_the_app_send_a_turnstile_token()
    {
        var f = Factory(null, ("Cors:AllowedOrigins", "https://mjkeeper.win"));
        var preflight = new HttpRequestMessage(HttpMethod.Options, "/api/sessions/" + Guid.NewGuid());
        preflight.Headers.Add("Origin", "https://mjkeeper.win");
        preflight.Headers.Add("Access-Control-Request-Method", "PUT");
        preflight.Headers.Add("Access-Control-Request-Headers", "content-type,x-keeper-key,x-turnstile-token");
        var response = await f.CreateClient().SendAsync(preflight);
        Assert.Equal("https://mjkeeper.win", response.Headers.GetValues("Access-Control-Allow-Origin").Single());
        Assert.Contains("x-turnstile-token", string.Join(",", response.Headers.GetValues("Access-Control-Allow-Headers")).ToLowerInvariant());
    }
}
