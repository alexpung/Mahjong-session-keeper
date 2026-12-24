using System.Buffers.Text;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using MahjongSessionKeeper.Api.Sessions;
using MahjongSessionKeeper.Api.Tournaments;
using MahjongSessionKeeper.Domain.Rules.Japanese;
using MahjongSessionKeeper.Domain.Sessions;
using MahjongSessionKeeper.Domain.Tournaments;
using Microsoft.Extensions.DependencyInjection;

namespace MahjongSessionKeeper.Api.Tests;

/// <summary>Notifications to judges' phones, up to the browser's maker.</summary>
public sealed class WebPushTests : IDisposable
{
    private static readonly JsonSerializerOptions Json = SessionSnapshot.JsonOptions;

    private sealed record Sent(Uri Address, string Authorization, byte[] Body);

    /// <summary>Stands in for the browser's maker.</summary>
    private sealed class Maker : HttpMessageHandler
    {
        public Channel<Sent> Messages { get; } = Channel.CreateUnbounded<Sent>();
        public HttpStatusCode Answer { get; set; } = HttpStatusCode.Created;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Assert.Equal("aes128gcm", request.Content!.Headers.ContentEncoding.Single());
            await Messages.Writer.WriteAsync(new(request.RequestUri!, request.Headers.GetValues("Authorization").Single(), await request.Content.ReadAsByteArrayAsync(ct)), ct);
            return new(Answer);
        }

        public async Task<Sent> Next()
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            return await Messages.Reader.ReadAsync(limit.Token);
        }
    }

    private readonly Maker maker = new();
    private readonly ApiFactory factory;
    private readonly HttpClient organizer;
    private readonly Guid id = Guid.NewGuid();

    public WebPushTests()
    {
        factory = new() { ExtraSettings = new Dictionary<string, string?> { ["Tournaments:AlertsPerTable"] = "6" }, TestServices = s => s.AddHttpClient(WebPush.Client).ConfigurePrimaryHttpMessageHandler(() => maker) };
        organizer = factory.Keeper();
    }

    public void Dispose() => factory.Dispose();

    private static byte[] Decode(string text) => Base64Url.DecodeFromChars(text);

    private static ECDiffieHellman Pair(string secret, string point) => ECDiffieHellman.Create(new ECParameters
    {
        Curve = ECCurve.NamedCurves.nistP256, D = Decode(secret), Q = new ECPoint { X = Decode(point)[1..33], Y = Decode(point)[33..] },
    });

    [Fact]
    public void Encrypts_as_the_example_in_RFC_8291()
    {
        using var server = Pair("yfWPiYE-n46HLnH0KqZOF1fJJU3MYrct3AELtAQ-oRw",
            "BP4z9KsN6nGRTbVYI_c7VJSPQTBtkgcy27mlmlMoZIIgDll6e3vCYLocInmYWAmS6TlzAC8wEqKK6PBru3jl7A8");
        var sent = WebPush.Encrypt(Encoding.UTF8.GetBytes("When I grow up, I want to be a watermelon"),
            Decode("BCVxsr7N_eNgVRqvHtD0zTZsEc6-VV-JvLexhqUzORcxaOzi6-AYWXvTBHm4bjyPjs7Vd8pZGH6SRpkNtoIAiw4"),
            Decode("BTBZMqHH6r4Tts7J_aSIgg"), server, Decode("DGv6ra1nlYgDCS1FRnbzlw"));
        Assert.Equal("DGv6ra1nlYgDCS1FRnbzlwAAEABBBP4z9KsN6nGRTbVYI_c7VJSPQTBtkgcy27mlmlMoZIIgDll6e3vCYLocInmYWAmS6TlzAC8wEqKK6PBru3jl7A_"
            + "yl95bQpu6cVPTpK4Mqgkf1CXztLVBSt2Ks3oZwbuwXPXLWyouBWLVWGNWQexSgSxsj_Qulcy4a-fN", Base64Url.EncodeToString(sent));
    }

    private const string Endpoint = "https://fcm.googleapis.com/fcm/send/abc";

    private static AlertRequest Browser(string endpoint = Endpoint) => new(endpoint,
        "BCVxsr7N_eNgVRqvHtD0zTZsEc6-VV-JvLexhqUzORcxaOzi6-AYWXvTBHm4bjyPjs7Vd8pZGH6SRpkNtoIAiw4", "BTBZMqHH6r4Tts7J_aSIgg", "Japanese");

    private HttpClient Phone(string? judge = null)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add(TableSeats.Header, KeeperKeys.New());
        if (judge is not null) client.DefaultRequestHeaders.Add(TournamentEndpoints.JudgeHeader, judge);
        return client;
    }

    private async Task<OrganizerView> Do(OrganizerCommand command) =>
        (await (await organizer.PostAsJsonAsync($"/api/tournaments/{id}", command, Json)).EnsureSuccessStatusCode().Content.ReadFromJsonAsync<OrganizerView>(Json))!;

    private async Task<(OrganizerView Made, HttpClient Player)> Playing()
    {
        var rules = new TournamentRules { Game = SettingsSnapshot.From(JapaneseSettings.Default), Rounds = 2 };
        var made = (await (await organizer.PutAsJsonAsync($"/api/tournaments/{id}", new TournamentSetup("Cup", rules, EntryMode.SharedCode), Json)).Content.ReadFromJsonAsync<OrganizerView>(Json))!;
        var player = Phone();
        foreach (var (name, i) in new[] { "Ann", "Ben", "Cai", "Dee" }.Select((n, i) => (n, i)))
            (await (i == 0 ? player : Phone()).PostAsJsonAsync("/api/tournament/enter", new EntryRequest(made.Code, name), Json)).EnsureSuccessStatusCode();
        await Do(new(OrganizerAction.Pair));
        await Do(new(OrganizerAction.StartRound));
        return (made, player);
    }

    private static Task<HttpResponseMessage> Ask(HttpClient phone, OrganizerView t, AlertRequest request) => phone.PostAsJsonAsync($"/api/tournament/{t.Code}/alerts", request, Json);

    private static async Task Call(HttpClient player, OrganizerView t, PlayerAction action = PlayerAction.CallJudge) =>
        (await player.PostAsJsonAsync($"/api/tournament/{t.Code}/call", new PlayerCall(action, 0), Json)).EnsureSuccessStatusCode();

    [Fact]
    public async Task A_call_reaches_the_judges_phone_signed_by_the_server()
    {
        var (t, player) = await Playing();
        var judge = Phone(t.JudgeCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await player.GetAsync($"/api/tournament/{t.Code}/alerts")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Ask(player, t, Browser())).StatusCode);
        var key = (await judge.GetFromJsonAsync<AlertKey>($"/api/tournament/{t.Code}/alerts", Json))!.Key;

        Assert.Equal(HttpStatusCode.NoContent, (await Ask(judge, t, Browser() with { Try = true })).StatusCode);
        await maker.Next(); // the one that shows that it works
        await Call(player, t);
        var sent = await maker.Next();
        Assert.Equal(new Uri(Endpoint), sent.Address);

        // "vapid t=<token>, k=<key>": the token is for this maker, and signed with the key browsers were given.
        var parts = sent.Authorization["vapid t=".Length..].Split(", k=");
        Assert.Equal(key, parts[1]);
        var token = parts[0].Split('.');
        Assert.Equal("https://fcm.googleapis.com", JsonDocument.Parse(Decode(token[1])).RootElement.GetProperty("aud").GetString());
        var point = Decode(key);
        using var check = ECDsa.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = new ECPoint { X = point[1..33], Y = point[33..] } });
        Assert.True(check.VerifyData(Encoding.ASCII.GetBytes($"{token[0]}.{token[1]}"), Decode(token[2]), HashAlgorithmName.SHA256));

        // Tapped twice at the table, it rings once; called again after an answer, it rings again.
        await Call(player, t);
        await judge.PostAsJsonAsync($"/api/tournament/{t.Code}/tables/1/judge", new JudgeCall(JudgeAction.Answer, 0), Json);
        await Call(player, t);
        await maker.Next();
        Assert.False(maker.Messages.Reader.TryRead(out _));
    }

    [Fact]
    public async Task Phones_that_are_gone_turned_off_or_no_longer_judges_are_not_called()
    {
        var (t, player) = await Playing();
        var judge = Phone(t.JudgeCode);
        async Task<int> Rung()
        {
            await Call(player, t, PlayerAction.CancelJudge);
            await Call(player, t);
            await Task.Delay(300);
            var n = 0;
            while (maker.Messages.Reader.TryRead(out _)) n++;
            return n;
        }

        await Ask(judge, t, Browser());
        await Ask(judge, t, Browser());
        await Ask(organizer, t, Browser(Endpoint + "-organizer"));
        Assert.Equal(2, await Rung());
        await Do(new(OrganizerAction.NewJudgeCode));
        Assert.Equal(1, await Rung()); // the organizer's stays
        maker.Answer = HttpStatusCode.Gone;
        Assert.Equal(1, await Rung());
        maker.Answer = HttpStatusCode.Created;
        Assert.Equal(0, await Rung());
        await Ask(organizer, t, Browser());
        Assert.Equal(1, await Rung());
        await Ask(organizer, t, Browser() with { On = false });
        Assert.Equal(0, await Rung());
    }

    [Theory]
    [InlineData("http://fcm.googleapis.com/x")]
    [InlineData("https://fcm.googleapis.com:8443/x")]
    [InlineData("https://localhost/x")]
    [InlineData("https://169.254.169.254/x")]
    [InlineData("https://evilpush.apple.com.example.org/x")]
    [InlineData("https://fcm.googleapis.com@example.org/x")]
    [InlineData("nonsense")]
    public async Task Only_browser_makers_are_sent_to(string address)
    {
        var (t, _) = await Playing();
        Assert.Equal(HttpStatusCode.BadRequest, (await Ask(Phone(t.JudgeCode), t, Browser(address))).StatusCode);
    }
}
