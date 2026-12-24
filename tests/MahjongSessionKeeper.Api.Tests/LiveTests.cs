using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Channels;
using MahjongSessionKeeper.Api.Live;
using MahjongSessionKeeper.Api.Sessions;
using MahjongSessionKeeper.Domain.Rules.Japanese;
using MahjongSessionKeeper.Domain.Sessions;
using MahjongSessionKeeper.Domain.Tournaments;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;

namespace MahjongSessionKeeper.Api.Tests;

/// <summary>The live connection: who may follow what, and that news comes once the change can be read.</summary>
public sealed class LiveTests : IAsyncLifetime
{
    private static readonly JsonSerializerOptions Json = SessionSnapshot.JsonOptions;
    private ApiFactory factory = new();
    private readonly List<HubConnection> open = [];

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        foreach (var c in open) await c.DisposeAsync();
        factory.Dispose();
    }

    /// <summary>A page's connection, and the news it gets.</summary>
    private async Task<(HubConnection Hub, ChannelReader<(string Topic, int Table)> News)> Connect(string? origin = null)
    {
        var hub = new HubConnectionBuilder().WithUrl(new Uri(factory.Server.BaseAddress, LiveHub.Path), o =>
        {
            o.Transports = HttpTransportType.WebSockets;
            o.SkipNegotiation = true;
            o.WebSocketFactory = async (context, ct) =>
            {
                var client = factory.Server.CreateWebSocketClient();
                if (origin is not null) client.ConfigureRequest = r => r.Headers.Origin = origin;
                return await client.ConnectAsync(context.Uri, ct);
            };
        }).Build();
        var news = Channel.CreateUnbounded<(string, int)>();
        hub.On<string, int>(LiveSignals.Message, (topic, table) => news.Writer.TryWrite((topic, table)));
        await hub.StartAsync();
        open.Add(hub);
        return (hub, news.Reader);
    }

    private static async Task<(string Topic, int Table)> Next(ChannelReader<(string, int)> news)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        return await news.ReadAsync(limit.Token);
    }

    /// <summary>Nothing came: anything sent before this answer would have arrived before it.</summary>
    private static async Task Quiet(HubConnection hub, ChannelReader<(string, int)> news)
    {
        await hub.InvokeAsync("Unfollow", "");
        Assert.False(news.TryRead(out _));
    }

    private static HttpClient AsPhone(HttpClient client)
    {
        client.DefaultRequestHeaders.Add(TableSeats.Header, KeeperKeys.New());
        return client;
    }

    [Fact]
    public async Task Connections_and_what_they_ask_are_limited()
    {
        await factory.DisposeAsync();
        factory = new ApiFactory { ExtraSettings = new Dictionary<string, string?> { ["Live:ConnectionsPerAddress"] = "2", ["Live:MessagesPerMinute"] = "3" } };
        var (first, _) = await Connect();
        var (second, _) = await Connect();
        await Assert.ThrowsAnyAsync<Exception>(() => Connect());

        for (var i = 0; i < 3; i++) await second.InvokeAsync("Unfollow", "");
        var closed = new TaskCompletionSource();
        second.Closed += _ => { closed.TrySetResult(); return Task.CompletedTask; };
        await Assert.ThrowsAnyAsync<Exception>(() => second.InvokeAsync("Unfollow", "").WaitAsync(TimeSpan.FromSeconds(10)));
        await closed.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await first.InvokeAsync("Unfollow", ""); // others aren't affected

        // Its place is free again, once the server has noticed.
        for (var tries = 0; ; tries++)
            try
            {
                await Connect();
                break;
            }
            catch (Exception) when (tries < 50)
            {
                await Task.Delay(100);
            }
    }

    [Fact]
    public async Task Watchers_and_the_scorekeeper_hear_of_changes_at_a_table()
    {
        var key = KeeperKeys.New();
        var keeper = factory.Keeper(key);
        var game = GameSession.Start(JapaneseSettings.Default, ["Ann", "Ben", "Cai", "Dee"], new Random(1), DateTimeOffset.UtcNow);
        async Task<string> Save(GameSession s)
        {
            var saved = await keeper.PutAsJsonAsync($"/api/sessions/{s.Id}", SessionSnapshot.From(s), Json);
            Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
            return (await saved.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("shareCode").GetString()!;
        }
        var code = await Save(game);

        var (watcher, seen) = await Connect();
        var table = await watcher.InvokeAsync<string?>("FollowTable", code);
        Assert.NotNull(table);
        Assert.DoesNotContain(game.Id.ToString("N"), table, StringComparison.OrdinalIgnoreCase);
        var (phone, declared) = await Connect();
        Assert.Null(await phone.InvokeAsync<string?>("FollowGame", game.Id, KeeperKeys.New()));
        var calls = await phone.InvokeAsync<string?>("FollowGame", game.Id, key);
        Assert.NotNull(calls);

        // The keeper records something: the watchers hear, and what they then read is the new state.
        await Save(game = game.RecordDraw(DateTimeOffset.UtcNow));
        Assert.Equal((table, 0), await Next(seen));
        var guest = AsPhone(factory.CreateClient());
        Assert.Single((await guest.GetFromJsonAsync<GuestTable>($"/api/watch/{code}", Json))!.Snapshot.Hands!);
        await Quiet(phone, declared);

        // A player claims a seat: both hear.
        Assert.Equal(HttpStatusCode.OK, (await guest.PutAsJsonAsync($"/api/watch/{code}/seat", new { seat = 2 })).StatusCode);
        Assert.Equal((calls, 0), await Next(declared));
        Assert.Equal((table, 0), await Next(seen));

        // A player declares riichi and the keeper records the hand: the keeper hears that the call is gone.
        Assert.Equal(HttpStatusCode.OK, (await guest.PostAsJsonAsync($"/api/watch/{code}/riichi", new { hand = 1 })).StatusCode);
        Assert.Equal((calls, 0), await Next(declared));
        Assert.Equal((table, 0), await Next(seen));
        await Save(game = game.RecordDraw(DateTimeOffset.UtcNow));
        Assert.Equal((calls, 0), await Next(declared));
        Assert.Equal((table, 0), await Next(seen));

        // The code is replaced: the watchers hear, and find it gone. Nobody can follow the old one.
        await keeper.PostAsync($"/api/sessions/{game.Id}/share-code", null);
        Assert.Equal((table, 0), await Next(seen));
        Assert.Equal(HttpStatusCode.NotFound, (await guest.GetAsync($"/api/watch/{code}")).StatusCode);
        Assert.Null(await watcher.InvokeAsync<string?>("FollowTable", code));

        await watcher.InvokeAsync("Unfollow", table);
        await Save(game.RecordDraw(DateTimeOffset.UtcNow));
        await Quiet(watcher, seen);
    }

    [Fact]
    public async Task Everyone_at_a_tournament_hears_of_it_and_of_each_table_by_number()
    {
        var organizer = factory.Keeper();
        var id = Guid.NewGuid();
        var rules = new TournamentRules { Game = SettingsSnapshot.From(JapaneseSettings.Default), Rounds = 1 };
        var made = (await (await organizer.PutAsJsonAsync($"/api/tournaments/{id}", new TournamentSetup("Cup", rules, EntryMode.SharedCode), Json)).Content.ReadFromJsonAsync<OrganizerView>(Json))!;

        var (hub, news) = await Connect();
        Assert.Null(await hub.InvokeAsync<string?>("FollowTournament", made.JudgeCode)); // not the tournament's own code
        var topic = await hub.InvokeAsync<string?>("FollowTournament", made.Code);
        Assert.NotNull(topic);

        var phones = new Dictionary<int, HttpClient>();
        for (var i = 1; i <= 8; i++)
        {
            phones[i] = AsPhone(factory.CreateClient());
            await phones[i].PostAsJsonAsync("/api/tournament/enter", new EntryRequest(made.Code, $"P{i}"), Json);
            Assert.Equal((topic, 0), await Next(news));
        }
        async Task<OrganizerView> Do(OrganizerCommand c) => (await (await organizer.PostAsJsonAsync($"/api/tournaments/{id}", c, Json)).Content.ReadFromJsonAsync<OrganizerView>(Json))!;
        await Do(new(OrganizerAction.Pair));
        var view = await Do(new(OrganizerAction.StartRound));
        Assert.Equal((topic, 0), await Next(news));
        Assert.Equal((topic, 0), await Next(news));

        var second = view.Tournament.Current!.Tables[1];
        var table = await hub.InvokeAsync<string?>("FollowTable", second.Code);
        Assert.Equal(HttpStatusCode.NoContent, (await phones[second.Seats[0]].PostAsJsonAsync($"/api/tournament/{made.Code}/call", new PlayerCall(PlayerAction.Riichi, 0), Json)).StatusCode);
        Assert.Equal((table, 0), await Next(news));
        Assert.Equal((topic, 2), await Next(news));
        var live = (await phones[1].GetFromJsonAsync<TournamentView>($"/api/tournament/{made.Code}?live=true", Json))!.Live!;
        Assert.Equal(24000, live[1].Scores[0]);

        await organizer.DeleteAsync($"/api/tournaments/{id}");
        List<(string, int)> last = [await Next(news), await Next(news)];
        Assert.Contains((topic, 0), last);
    }

    [Fact]
    public async Task Wrong_codes_count_as_they_do_elsewhere()
    {
        var (hub, _) = await Connect();
        for (var i = 0; i < 10; i++) Assert.Null(await hub.InvokeAsync<string?>("FollowTable", "ABCD-234" + "23456789AB"[i]));
        Assert.Equal(HttpStatusCode.TooManyRequests, (await factory.CreateClient().GetAsync("/api/watch/ABCD-2345")).StatusCode);
    }

    [Fact]
    public async Task Only_our_own_sites_may_connect()
    {
        await Connect("https://alexpung.github.io");
        await Assert.ThrowsAnyAsync<Exception>(() => Connect("https://evil.example"));
    }
}
