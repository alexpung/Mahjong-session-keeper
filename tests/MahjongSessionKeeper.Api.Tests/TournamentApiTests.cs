using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MahjongSessionKeeper.Api.Sessions;
using MahjongSessionKeeper.Api.Tournaments;
using MahjongSessionKeeper.Domain.Rules.Japanese;
using MahjongSessionKeeper.Domain.Rules.ZungJung;
using MahjongSessionKeeper.Domain.Sessions;
using MahjongSessionKeeper.Domain.Tournaments;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace MahjongSessionKeeper.Api.Tests;

/// <summary>A tournament from entry to results: who may do what, and what the tables record.</summary>
public sealed class TournamentApiTests : IDisposable
{
    private static readonly JsonSerializerOptions Json = SessionSnapshot.JsonOptions;
    private readonly ApiFactory factory = new();
    private readonly HttpClient organizer;
    private readonly Guid id = Guid.NewGuid();

    public TournamentApiTests() => organizer = factory.Keeper();

    public void Dispose() => factory.Dispose();

    private static TournamentRules Rules(bool zungJung = false) => new()
    {
        Game = SettingsSnapshot.From(zungJung ? ZungJungSettings.Default : JapaneseSettings.Default), Rounds = 2, RoundMinutes = 60,
    };

    private HttpClient Phone(string? judge = null)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add(TableSeats.Header, KeeperKeys.New());
        if (judge is not null) client.DefaultRequestHeaders.Add(TournamentEndpoints.JudgeHeader, judge);
        return client;
    }

    private async Task<OrganizerView> Create(EntryMode mode, TournamentRules? rules = null)
    {
        var made = await organizer.PutAsJsonAsync($"/api/tournaments/{id}", new TournamentSetup("Winter Cup", rules ?? Rules(), mode), Json);
        Assert.Equal(HttpStatusCode.OK, made.StatusCode);
        return (await made.Content.ReadFromJsonAsync<OrganizerView>(Json))!;
    }

    private Task<HttpResponseMessage> Send(OrganizerCommand command) => organizer.PostAsJsonAsync($"/api/tournaments/{id}", command, Json);

    private async Task<OrganizerView> Do(OrganizerCommand command)
    {
        var answer = await Send(command);
        Assert.True(answer.IsSuccessStatusCode, await answer.Content.ReadAsStringAsync());
        return (await answer.Content.ReadFromJsonAsync<OrganizerView>(Json))!;
    }

    private static async Task<(HttpStatusCode Status, EntryAnswer? Answer)> Enter(HttpClient phone, string code, string? name = null)
    {
        var answer = await phone.PostAsJsonAsync("/api/tournament/enter", new EntryRequest(code, name), Json);
        return (answer.StatusCode, answer.IsSuccessStatusCode ? await answer.Content.ReadFromJsonAsync<EntryAnswer>(Json) : null);
    }

    private static async Task<TournamentView> View(HttpClient phone, string code, bool live = false) =>
        (await phone.GetFromJsonAsync<TournamentView>($"/api/tournament/{code}{(live ? "?live=true" : "")}", Json))!;

    private static Task<HttpResponseMessage> Call(HttpClient phone, string code, PlayerCall call) => phone.PostAsJsonAsync($"/api/tournament/{code}/call", call, Json);

    private static Task<HttpResponseMessage> Judge(HttpClient judge, string code, JudgeCall call, int table = 1) =>
        judge.PostAsJsonAsync($"/api/tournament/{code}/tables/{table}/judge", call, Json);

    /// <summary>Four players on their phones at a table being played; the phones by seat.</summary>
    private async Task<(string Code, string JudgeCode, HttpClient[] Seats)> Playing(TournamentRules? rules = null)
    {
        var made = await Create(EntryMode.SharedCode, rules);
        var phones = new Dictionary<int, HttpClient>();
        foreach (var name in new[] { "Ann", "Ben", "Cai", "Dee" })
        {
            var phone = Phone();
            Assert.Equal(EntryKind.Player, (await Enter(phone, made.Code, name)).Answer!.Kind);
            phones[(await View(phone, made.Code)).Me!.Value] = phone;
        }
        await Do(new(OrganizerAction.Pair));
        var view = await Do(new(OrganizerAction.StartRound));
        return (made.Code, made.JudgeCode, [.. view.Tournament.Current!.Tables[0].Seats.Select(p => phones[p])]);
    }

    private static WinDeclaration Mangan(int? from) => new() { SelfDrawn = from is null, Discarder = from, Han = 5, Fu = 30, Patterns = [] };

    private static async Task<GameSession> Table(HttpClient phone, string code) => (await View(phone, code)).Table!.ToSession();

    private static TournamentRules American() => Rules() with
    {
        Game = new() { Ruleset = Domain.Rules.RulesetKind.Custom, Rounds = 1, CustomName = "American Mahjong", CustomDescription = "Use the 2026 card." },
    };

    /// <summary>A tournament on a server with other limits than usual.</summary>
    private static async Task<(ApiFactory Factory, HttpClient Organizer, OrganizerView View, Guid Id)> Strict(params (string Key, string Value)[] settings)
    {
        var strict = new ApiFactory { ExtraSettings = settings.ToDictionary(s => "Tournaments:" + s.Key, s => (string?)s.Value) };
        var keeper = strict.Keeper();
        var id = Guid.NewGuid();
        var made = await keeper.PutAsJsonAsync($"/api/tournaments/{id}", new TournamentSetup("Cup", Rules(), EntryMode.SharedCode), Json);
        return (strict, keeper, (await made.Content.ReadFromJsonAsync<OrganizerView>(Json))!, id);
    }

    [Fact]
    public async Task The_organizer_decides_a_tie_at_the_cut()
    {
        await Create(EntryMode.NameList, Rules(zungJung: true) with { Format = TournamentFormat.Elimination, OutPerRound = 4 });
        await Do(new(OrganizerAction.AddPlayers, Text: string.Join('\n', Enumerable.Range(1, 8).Select(i => $"P{i}"))));
        await Do(new(OrganizerAction.Pair));
        await Do(new(OrganizerAction.StartRound));
        // Nobody played a hand: all 8 are level, for 4 places.
        var over = await Do(new(OrganizerAction.FinishRound, On: true));
        Assert.Equal((8, 4), (over.Tournament.OpenTie!.Players.Count, over.Tournament.OpenTie.Places));
        Assert.Equal(HttpStatusCode.Conflict, (await Send(new(OrganizerAction.Pair))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Send(new(OrganizerAction.DecideTie))).StatusCode);
        await Do(new(OrganizerAction.DecideTie, Several: [5, 6, 7, 8]));
        Assert.NotNull((await Do(new(OrganizerAction.UndoTieDecision))).Tournament.OpenTie);
        await Do(new(OrganizerAction.DecideTie, Several: [2, 4, 6, 8]));
        var final = await Do(new(OrganizerAction.Pair));
        Assert.True(final.Tournament.Current!.Final);
        Assert.Equal([2, 4, 6, 8], final.Tournament.Current.Tables[0].Seats.Order());
    }

    [Fact]
    public async Task The_organizer_lets_each_player_in()
    {
        var made = await organizer.PutAsJsonAsync($"/api/tournaments/{id}", new TournamentSetup("Cup", Rules(), EntryMode.SharedCode, ApproveEntries: true), Json);
        var code = (await made.Content.ReadFromJsonAsync<OrganizerView>(Json))!.Code;
        var (ann, ben, fake) = (Phone(), Phone(), Phone());
        Assert.Equal(EntryKind.Tournament, (await Enter(ann, code, "Anne")).Answer!.Kind);
        await Enter(ben, code, "Ben");
        await Enter(fake, code, "Nobody");
        Assert.Equal(HttpStatusCode.Conflict, (await Enter(fake, code, "ben")).Status); // someone else asked for it
        await Enter(ann, code, "Ann"); // a slip corrected: one request, under the new name

        var seen = await View(ann, code);
        Assert.Equal("Ann", seen.WaitingAs);
        Assert.Null(seen.Me);
        Assert.Empty(seen.Tournament.Players);
        Assert.Empty(seen.Tournament.Waiting);
        Assert.Null((await View(Phone(), code)).WaitingAs);

        var waiting = (await organizer.GetFromJsonAsync<OrganizerView>($"/api/tournaments/{id}", Json))!.Tournament.Waiting;
        Assert.Equal(["Ann", "Ben", "Nobody"], waiting.Select(w => w.Name).Order());
        Assert.All(waiting, w => Assert.Equal("", w.Phone));
        int Id(string name) => waiting.Single(w => w.Name == name).Id;
        await Do(new(OrganizerAction.TurnAway, Several: [Id("Nobody")]));
        var after = await Do(new(OrganizerAction.LetIn, Several: [Id("Ann"), Id("Ben")]));
        Assert.Empty(after.Tournament.Waiting);
        Assert.Equal(["Ann", "Ben"], after.Tournament.Players.Select(p => p.Name).Order());
        Assert.Equal(after.Tournament.Players.Single(p => p.Name == "Ann").Id, (await View(ann, code)).Me);
        Assert.Null((await View(fake, code)).WaitingAs);
        Assert.Equal(EntryKind.Player, (await Enter(ann, code, "Ann")).Answer!.Kind);

        await Do(new(OrganizerAction.ApproveEntries, On: false));
        Assert.Equal(EntryKind.Player, (await Enter(fake, code, "Cai")).Answer!.Kind);
        var fewer = await Do(new(OrganizerAction.RemoveSeveral, Several: [.. after.Tournament.Players.Select(p => p.Id)]));
        Assert.Equal("Cai", Assert.Single(fewer.Tournament.Players).Name);
    }

    [Fact]
    public async Task A_tournament_cannot_take_the_id_of_a_game()
    {
        var game = SessionSnapshot.From(GameSession.Start(ZungJungSettings.Default, ["Ann", "Ben", "Cai", "Dee"], new Random(1), DateTimeOffset.UtcNow));
        await factory.Keeper().PutAsJsonAsync($"/api/sessions/{game.Id}", game, Json);
        var answer = await organizer.PutAsJsonAsync($"/api/tournaments/{game.Id}", new TournamentSetup("Cup", Rules(), EntryMode.SharedCode), Json);
        Assert.Equal(HttpStatusCode.Conflict, answer.StatusCode);
    }

    [Fact]
    public async Task The_owner_can_take_down_any_tournament_with_the_right_key_only()
    {
        var (code, _, seats) = await Playing();
        async Task<HttpStatusCode> Delete(ApiFactory f, string tournament, string? key)
        {
            var client = f.CreateClient();
            if (key is not null) client.DefaultRequestHeaders.Add(OwnerEndpoints.Header, key);
            return (await client.DeleteAsync($"/api/owner/tournaments/{tournament}")).StatusCode;
        }
        Assert.Equal(HttpStatusCode.NotFound, await Delete(factory, code, "")); // no key is set on this server
        Assert.NotNull((await View(seats[0], code)).Table);

        var key = KeeperKeys.New();
        using var owned = new ApiFactory { ExtraSettings = new Dictionary<string, string?> { ["Owner:Key"] = key } };
        var made = await (await owned.Keeper().PutAsJsonAsync($"/api/tournaments/{id}", new TournamentSetup("Cup", Rules(), EntryMode.SharedCode), Json)).Content.ReadFromJsonAsync<OrganizerView>(Json);
        Assert.Equal(HttpStatusCode.Forbidden, await Delete(owned, made!.Code, null));
        Assert.Equal(HttpStatusCode.Forbidden, await Delete(owned, made.Code, KeeperKeys.New()));
        Assert.Equal(HttpStatusCode.NotFound, await Delete(owned, "AAAA2222", key));
        Assert.Equal(HttpStatusCode.NotFound, await Delete(owned, made.JudgeCode, key)); // only the tournament's own code
        Assert.Equal(HttpStatusCode.OK, (await owned.CreateClient().GetAsync($"/api/tournament/{made.Code}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, await Delete(owned, made.Code, key));
        Assert.Equal(HttpStatusCode.NotFound, (await owned.CreateClient().GetAsync($"/api/tournament/{made.Code}")).StatusCode);

        for (var i = 0; i < 8; i++) await Delete(owned, made.Code, KeeperKeys.New());
        Assert.Equal(HttpStatusCode.TooManyRequests, await Delete(owned, made.Code, key));
    }

    [Fact]
    public async Task New_tournaments_and_new_games_have_limits_of_their_own()
    {
        using var strict = new ApiFactory { ExtraSettings = new Dictionary<string, string?> { ["Keepers:NewTournamentsPerHour"] = "2" } };
        async Task<HttpStatusCode> Make() =>
            (await strict.Keeper().PutAsJsonAsync($"/api/tournaments/{Guid.NewGuid()}", new TournamentSetup("Cup", Rules(), EntryMode.SharedCode), Json)).StatusCode;
        Assert.Equal(HttpStatusCode.OK, await Make());
        Assert.Equal(HttpStatusCode.OK, await Make());
        Assert.Equal(HttpStatusCode.TooManyRequests, await Make());
        var game = SessionSnapshot.From(GameSession.Start(ZungJungSettings.Default, ["Ann", "Ben", "Cai", "Dee"], new Random(1), DateTimeOffset.UtcNow));
        Assert.Equal(HttpStatusCode.OK, (await strict.Keeper().PutAsJsonAsync($"/api/sessions/{game.Id}", game, Json)).StatusCode);
    }

    [Fact]
    public async Task One_tournament_that_changes_too_much_does_not_stop_another()
    {
        var (strict, keeper, _, busy) = await Strict(("ChangesPerMinute", "5"));
        using var _ = strict;
        Task<HttpResponseMessage> Change(Guid at) => keeper.PostAsJsonAsync($"/api/tournaments/{at}", new OrganizerCommand(OrganizerAction.Show), Json);
        for (var i = 0; i < 5; i++) Assert.Equal(HttpStatusCode.OK, (await Change(busy)).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await Change(busy)).StatusCode);
        var other = Guid.NewGuid();
        await keeper.PutAsJsonAsync($"/api/tournaments/{other}", new TournamentSetup("Other", Rules(), EntryMode.SharedCode), Json);
        Assert.Equal(HttpStatusCode.OK, (await Change(other)).StatusCode);
    }

    [Fact]
    public async Task Made_up_keys_do_not_use_up_the_lookups_of_tournaments_being_played()
    {
        var (strict, keeper, made, known) = await Strict(("StrangersLookupsPerMinute", "3"));
        using var _ = strict;
        var answers = new List<HttpStatusCode>();
        for (var i = 0; i < 5; i++) answers.Add((await strict.Keeper().GetAsync("/api/tournaments/")).StatusCode);
        Assert.Equal(3, answers.Count(a => a == HttpStatusCode.OK));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, answers[^1]);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await keeper.GetAsync($"/api/tournaments/{Guid.NewGuid()}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await keeper.GetAsync($"/api/tournaments/{known}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await strict.CreateClient().GetAsync($"/api/tournament/{made.Code}")).StatusCode);
    }

    [Fact]
    public async Task Guessing_the_judge_code_is_shut_out_but_not_for_a_judge()
    {
        var (strict, _, made, _) = await Strict(("FailedCodesAllowed", "3"));
        using var _ = strict;
        HttpClient With(string judgeCode)
        {
            var client = strict.CreateClient();
            client.DefaultRequestHeaders.Add(TableSeats.Header, KeeperKeys.New());
            client.DefaultRequestHeaders.Add(TournamentEndpoints.JudgeHeader, judgeCode);
            return client;
        }
        var judge = With(made.JudgeCode);
        Assert.True((await View(judge, made.Code)).Judge);
        var stale = With("AAAA2222");
        for (var i = 0; i < 6; i++) Assert.False((await View(stale, made.Code)).Judge); // the same one again isn't a guess
        Assert.True((await View(With(made.JudgeCode), made.Code)).Judge);
        Assert.False((await View(With("AAAA3333"), made.Code)).Judge);
        Assert.False((await View(With("AAAA4444"), made.Code)).Judge);
        Assert.False((await View(With(made.JudgeCode), made.Code)).Judge); // even the right one, from now on
        Assert.True((await View(judge, made.Code)).Judge);
        Assert.Equal(EntryKind.Player, (await Enter(With(""), made.Code, "Ann")).Answer!.Kind); // players aren't affected
    }

    [Fact]
    public void Judges_are_notified_of_a_table_only_now_and_then()
    {
        using var limits = new TournamentLimits(Microsoft.Extensions.Options.Options.Create(new TournamentOptions { AlertsPerTable = 1, AlertsPerMinute = 3, AlertsPerMinuteInAll = 10 }));
        var (cup, table) = (Guid.NewGuid(), Guid.NewGuid());
        Assert.True(limits.MayAlert(cup, table, 2));
        Assert.False(limits.MayAlert(cup, table, 2)); // called, taken back and called again
        Assert.True(limits.MayAlert(cup, Guid.NewGuid(), 2));
        Assert.True(limits.MayAlert(cup, Guid.NewGuid(), 2));
        Assert.False(limits.MayAlert(cup, Guid.NewGuid(), 2)); // the tournament's own limit
        Assert.True(limits.MayAlert(Guid.NewGuid(), Guid.NewGuid(), 4));
        Assert.False(limits.MayAlert(Guid.NewGuid(), Guid.NewGuid(), 1)); // everyone's
    }

    [Fact]
    public void A_third_win_on_one_discard_makes_the_hand_an_abortive_draw()
    {
        var s = GameSession.StartSeated(Guid.NewGuid(), JapaneseSettings.For(RiichiPreset.Tenhou), ["Ann", "Ben", "Cai", "Dee"], DateTimeOffset.UtcNow).LetPlayersDeclare(true);
        var table = new SessionDocument(s.Id, null, DateTimeOffset.UtcNow, SessionSnapshot.From(s));
        var ron = new WinDeclaration { Discarder = 3, Han = 1, Fu = 30 };
        foreach (var seat in new[] { 1, 0 }) table = TableRules.Apply(table, seat, new PlayerCall(PlayerAction.Win, 0, ron), DateTimeOffset.UtcNow);
        var third = WinDeclaration.ThirdRon(table.Snapshot.ToSession());
        foreach (var after in new[]
        {
            TableRules.Apply(table, 2, new PlayerCall(PlayerAction.Win, 0, third), DateTimeOffset.UtcNow),
            TableRules.Apply(table, new JudgeCall(JudgeAction.Win, 0, 2, third), DateTimeOffset.UtcNow),
        })
        {
            var draw = after.Snapshot.ToSession();
            Assert.True(Assert.IsType<DrawRecord>(Assert.Single(draw.Hands)).Abortive);
            Assert.All(draw.Scores, score => Assert.Equal(25000, score));
        }
        Assert.Throws<InvalidOperationException>(() => TableRules.Apply(table, 1, new PlayerCall(PlayerAction.Win, 0, third), DateTimeOffset.UtcNow));
    }

    [Fact]
    public async Task A_game_waits_for_its_own_changes_only()
    {
        var locks = new SessionLocks();
        var first = Guid.NewGuid();
        var held = await locks.EnterAsync(first, default);
        for (var i = 0; i < 200; i++) (await locks.EnterAsync(Guid.NewGuid(), default).WaitAsync(TimeSpan.FromSeconds(5))).Dispose();
        var next = locks.EnterAsync(first, default);
        using var gone = new CancellationTokenSource(20);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => locks.EnterAsync(first, gone.Token));
        Assert.False(next.IsCompleted);
        held.Dispose();
        (await next.WaitAsync(TimeSpan.FromSeconds(5))).Dispose();
        (await locks.EnterAsync(first, default).WaitAsync(TimeSpan.FromSeconds(5))).Dispose();
    }

    [Fact]
    public async Task Under_rules_the_app_does_not_score_only_a_judge_enters_the_final_scores()
    {
        var (code, judgeCode, seats) = await Playing(American());
        var judge = Phone(judgeCode);
        foreach (var call in new PlayerCall[] { new(PlayerAction.Win, 0, Mangan(null)), new(PlayerAction.Draw, 0), new(PlayerAction.Riichi, 0) })
            Assert.Equal(HttpStatusCode.Conflict, (await Call(seats[0], code, call)).StatusCode);
        foreach (var action in new[] { JudgeAction.Win, JudgeAction.Draw, JudgeAction.Riichi, JudgeAction.Adjust, JudgeAction.End })
            Assert.Equal(HttpStatusCode.Conflict, (await Judge(judge, code, new(action, 0, 0, Amount: 100))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Call(seats[0], code, new(PlayerAction.CallJudge, 0))).StatusCode);

        Assert.Equal(HttpStatusCode.Conflict, (await Send(new(OrganizerAction.FinishRound))).StatusCode); // no scores yet
        Assert.Equal(HttpStatusCode.NoContent, (await Judge(judge, code, new(JudgeAction.SetScores, 0, Scores: [10, 20, 30, 40]))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Judge(judge, code, new(JudgeAction.Penalty, 0, 1, Amount: 5))).StatusCode);

        // The wrong table: as if they had never been entered, but the penalty stays.
        Assert.Equal(HttpStatusCode.NoContent, (await Judge(judge, code, new(JudgeAction.Undo, 0))).StatusCode);
        var again = await Table(seats[0], code);
        Assert.False(again.IsOver);
        Assert.Equal([0, 0, 0, 0], again.Scores.ToArray());

        Assert.Equal(HttpStatusCode.NoContent, (await Judge(judge, code, new(JudgeAction.SetScores, 0, Scores: [1, 2, 3, 4]))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Judge(judge, code, new(JudgeAction.SetScores, 0, Scores: [75, -25, -25, 0]))).StatusCode);
        var table = await Table(seats[0], code);
        Assert.True(table.IsOver);
        Assert.Equal([75, -25, -25, 0], table.Scores.ToArray());

        var after = (await Do(new(OrganizerAction.FinishRound))).Tournament;
        var result = after.Current!.Tables[0].Result!;
        Assert.Equal([750, -300, -250, 0], result.Points);
        Assert.Equal([1, 3, 3, 2], Enumerable.Range(0, 4).Select(seat => after.PlaceOf(result, seat)));
    }

    [Fact]
    public async Task Rules_in_the_organizers_words_need_a_name_and_change_until_the_first_pairing()
    {
        await Create(EntryMode.NameList, American());
        await Do(new(OrganizerAction.AddPlayers, Text: "Ann\nBen\nCai\nDee"));
        foreach (var game in new[] { American().Game with { CustomName = " " }, American().Game with { CustomName = new('a', 61) }, American().Game with { CustomDescription = new('a', 4001) }, American().Game with { StartingScore = -1 } })
            Assert.False((await Send(new(OrganizerAction.ChangeRules, Rules: American() with { Game = game }))).IsSuccessStatusCode);
        var longest = new string('牌', 4000);
        var changed = await Do(new(OrganizerAction.ChangeRules, Rules: American() with { Game = American().Game with { CustomDescription = longest } }));
        Assert.Equal(longest, changed.Tournament.Rules.Game.CustomDescription);
        await Do(new(OrganizerAction.Pair));
        Assert.Equal(HttpStatusCode.Conflict, (await Send(new(OrganizerAction.ChangeRules, Rules: American()))).StatusCode);
    }

    [Fact]
    public async Task Players_enter_with_the_shared_code_and_a_nickname()
    {
        var made = await Create(EntryMode.SharedCode);
        var ann = Phone();
        Assert.Equal(EntryKind.Tournament, (await Enter(ann, made.Code.ToLowerInvariant())).Answer!.Kind);
        Assert.Equal(EntryKind.Player, (await Enter(ann, made.Code, "Ann")).Answer!.Kind);
        Assert.Equal(EntryKind.Player, (await Enter(ann, made.Code)).Answer!.Kind); // knows this phone again

        var ben = Phone();
        Assert.Equal(HttpStatusCode.Conflict, (await Enter(ben, made.Code, "ann")).Status);
        await Do(new(OrganizerAction.OpenEntry, On: false));
        Assert.Equal(HttpStatusCode.Conflict, (await Enter(ben, made.Code, "Ben")).Status);

        // Moving to a new phone with her own code.
        var view = await View(ann, made.Code);
        Assert.Equal("Ann", view.Tournament.NameOf(view.Me!.Value));
        Assert.Equal(EntryKind.Player, (await Enter(ben, view.MyCode!)).Answer!.Kind);
        Assert.NotNull((await View(ben, made.Code)).Me);
        Assert.Null((await View(ann, made.Code)).Me);
    }

    [Fact]
    public async Task A_name_list_gives_every_player_a_code_that_only_they_and_the_organizer_see()
    {
        await Create(EntryMode.NameList);
        var list = await Do(new(OrganizerAction.AddPlayers, Text: "1. Ann\n2. Ben\n3. Cai\n4. Dee"));
        Assert.Equal(4, list.Tournament.Players.Select(p => p.Code).Distinct().Count());

        var cai = Phone();
        Assert.Equal(HttpStatusCode.Conflict, (await Enter(cai, list.Code, "Eve")).Status); // no nicknames here
        Assert.Equal(EntryKind.Player, (await Enter(cai, list.Tournament.Players[2].Code)).Answer!.Kind);
        var seen = await cai.GetStringAsync($"/api/tournament/{list.Code}?live=true");
        var used = list.Tournament.Players[2].Code;
        var mine = (await View(cai, list.Code)).MyCode!;
        Assert.Contains(mine, seen);
        Assert.DoesNotContain(used, seen);

        // The code works once: again for her phone, for nobody else. Hers now is a new one.
        Assert.Equal(EntryKind.Player, (await Enter(cai, used)).Answer!.Kind);
        Assert.Equal(HttpStatusCode.Conflict, (await Enter(Phone(), used)).Status);
        Assert.NotNull((await View(cai, list.Code)).Me);
        Assert.Equal(EntryKind.Player, (await Enter(Phone(), mine)).Answer!.Kind);
        foreach (var secret in new[] { list.Tournament.Players[0].Code, list.JudgeCode, id.ToString() }) Assert.DoesNotContain(secret, seen);

        // A code in the address that isn't the tournament's own shows nothing.
        Assert.Equal(HttpStatusCode.NotFound, (await cai.GetAsync($"/api/tournament/{list.Tournament.Players[0].Code}")).StatusCode);
        Assert.Equal(EntryKind.Judge, (await Enter(Phone(), list.JudgeCode)).Answer!.Kind);
    }

    [Fact]
    public async Task Only_the_organizer_runs_the_tournament()
    {
        await Create(EntryMode.SharedCode);
        var other = factory.Keeper();
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"/api/tournaments/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsJsonAsync($"/api/tournaments/{id}", new OrganizerCommand(OrganizerAction.Pair), Json)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await other.PutAsJsonAsync($"/api/tournaments/{id}", new TournamentSetup("Mine", Rules(), EntryMode.SharedCode), Json)).StatusCode);
        await other.DeleteAsync($"/api/tournaments/{id}");
        Assert.Equal(HttpStatusCode.OK, (await organizer.GetAsync($"/api/tournaments/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateClient().GetAsync("/api/tournaments")).StatusCode);
        Assert.Equal("Winter Cup", Assert.Single((await organizer.GetFromJsonAsync<List<TournamentSummary>>("/api/tournaments", Json))!).Name);

        // It isn't one of the organizer's games, nor can it be written over as one.
        Assert.Equal("[]", await organizer.GetStringAsync("/api/sessions"));
        Assert.Equal(HttpStatusCode.Conflict, (await Send(new(OrganizerAction.Pair))).StatusCode); // nobody has entered
    }

    [Fact]
    public async Task A_table_calls_a_judge_and_hears_that_one_is_coming()
    {
        var (code, judgeCode, seats) = await Playing();
        var judge = Phone(judgeCode);
        async Task<JudgeWanted?> Wanted(HttpClient phone) => (await View(phone, code, live: true)).Live![0].JudgeWanted;

        Assert.Equal(HttpStatusCode.Forbidden, (await Call(Phone(), code, new(PlayerAction.CallJudge, 0))).StatusCode); // not a player
        Assert.Equal(HttpStatusCode.Conflict, (await Judge(judge, code, new(JudgeAction.Answer, 0))).StatusCode); // nobody called

        Assert.Equal(HttpStatusCode.NoContent, (await Call(seats[2], code, new(PlayerAction.CallJudge, 0))).StatusCode);
        await Call(seats[1], code, new(PlayerAction.CallJudge, 0)); // called already: the first call stands
        Assert.Equal((2, false), await Wanted(judge) is { } first ? (first.Seat, first.Coming) : default);
        Assert.Equal(2, (await organizer.GetFromJsonAsync<OrganizerView>($"/api/tournaments/{id}", Json))!.Live[0].JudgeWanted!.Seat);

        // Play may go on meanwhile; the call stays until someone answers.
        await Call(seats[0], code, new(PlayerAction.Win, 0, Mangan(1)));
        Assert.NotNull(await Wanted(judge));

        Assert.Equal(HttpStatusCode.Forbidden, (await Judge(seats[0], code, new(JudgeAction.Answer, 0))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Judge(judge, code, new(JudgeAction.Answer, 0))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Judge(organizer, code, new(JudgeAction.Answer, 0))).StatusCode); // one is enough
        Assert.True((await Wanted(seats[3]))!.Coming);

        // What the judge does there settles it.
        Assert.Equal(HttpStatusCode.NoContent, (await Judge(judge, code, new(JudgeAction.Undo, 1))).StatusCode);
        Assert.Null(await Wanted(seats[2]));

        // So does the next hand, when there was nothing to correct; and a call can be taken back.
        await Call(seats[2], code, new(PlayerAction.CallJudge, 0));
        await Judge(judge, code, new(JudgeAction.Answer, 0));
        await Call(seats[0], code, new(PlayerAction.Win, 0, Mangan(1)));
        Assert.Null(await Wanted(judge));
        await Call(seats[2], code, new(PlayerAction.CallJudge, 1));
        await Call(seats[3], code, new(PlayerAction.CancelJudge, 1));
        Assert.Null(await Wanted(judge));

        // Or a judge, or the organizer, says that it is dealt with; not when the table has called again meanwhile.
        foreach (var by in new[] { judge, organizer })
        {
            await Call(seats[2], code, new(PlayerAction.CallJudge, 1));
            await Judge(judge, code, new(JudgeAction.Answer, 0));
            Assert.Equal(HttpStatusCode.Forbidden, (await Judge(seats[2], code, new(JudgeAction.ClearCall, 0))).StatusCode);
            Assert.Equal(HttpStatusCode.NoContent, (await Judge(by, code, new(JudgeAction.ClearCall, 0))).StatusCode);
            Assert.Null(await Wanted(seats[2]));
        }
        await Call(seats[2], code, new(PlayerAction.CallJudge, 1));
        Assert.Equal(HttpStatusCode.Conflict, (await Judge(judge, code, new(JudgeAction.ClearCall, 0))).StatusCode);
        Assert.NotNull(await Wanted(judge));

        // Also when the game is over: that is when the scores are checked.
        await Judge(judge, code, new(JudgeAction.End, 1));
        Assert.Equal(HttpStatusCode.NoContent, (await Call(seats[0], code, new(PlayerAction.CallJudge, 1))).StatusCode);
        Assert.NotNull(await Wanted(judge));
    }

    [Fact]
    public async Task What_players_declare_is_recorded_at_once_and_only_a_judge_takes_it_back()
    {
        var (code, judgeCode, seats) = await Playing();
        Assert.Equal(HttpStatusCode.NoContent, (await Call(seats[1], code, new(PlayerAction.Riichi, 0))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Call(seats[1], code, new(PlayerAction.Riichi, 0))).StatusCode); // again changes nothing
        Assert.Equal(24000, (await Table(seats[0], code)).Scores[1]);

        // A win that says there was no riichi would give the stick back.
        Assert.Equal(HttpStatusCode.Conflict, (await Call(seats[1], code, new(PlayerAction.Win, 0, Mangan(0) with { Riichi = false }))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Call(seats[1], code, new(PlayerAction.Win, 0, Mangan(0) with { Riichi = true }))).StatusCode);
        var s = await Table(seats[0], code);
        Assert.Equal(new[] { 17000, 33000, 25000, 25000 }, s.Scores.ToArray());

        // Too late for the same hand; a player has no undo, and a wrong judge code is no judge.
        Assert.Equal(HttpStatusCode.Conflict, (await Call(seats[2], code, new(PlayerAction.Win, 0, Mangan(null)))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Judge(seats[1], code, new(JudgeAction.Undo, 1))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Judge(Phone(ShareCodes.New()), code, new(JudgeAction.Undo, 1))).StatusCode);

        var judge = Phone(judgeCode);
        Assert.True((await View(judge, code)).Judge);
        Assert.Equal(HttpStatusCode.Conflict, (await Judge(judge, code, new(JudgeAction.Undo, 0))).StatusCode); // looked at an older table
        Assert.Equal(HttpStatusCode.NoContent, (await Judge(judge, code, new(JudgeAction.Undo, 1))).StatusCode);
        s = await Table(seats[0], code);
        Assert.Empty(s.Hands);
        Assert.True(s.PendingRiichi[1]);
        Assert.Equal(HttpStatusCode.NoContent, (await Judge(organizer, code, new(JudgeAction.Riichi, 0, Seat: 1))).StatusCode); // the organizer is a judge
        Assert.Equal(new[] { 25000, 25000, 25000, 25000 }, (await Table(seats[0], code)).Scores.ToArray());
    }

    [Fact]
    public async Task A_draw_is_recorded_when_everyone_has_answered()
    {
        var (code, _, seats) = await Playing();
        await Call(seats[3], code, new(PlayerAction.Riichi, 0));
        Assert.Equal(HttpStatusCode.Conflict, (await Call(seats[0], code, new(PlayerAction.Tenpai, 0, Ready: true))).StatusCode); // nobody asked
        await Call(seats[2], code, new(PlayerAction.Draw, 0));
        Assert.True((await Table(seats[0], code)).DrawCalled);

        await Call(seats[0], code, new(PlayerAction.Tenpai, 0, Ready: false));
        await Call(seats[0], code, new(PlayerAction.Tenpai, 0, Ready: true)); // changed their mind
        Assert.True((await View(seats[0], code)).Tenpai);
        await Task.WhenAll(Call(seats[1], code, new(PlayerAction.Tenpai, 0, Ready: false)), Call(seats[2], code, new(PlayerAction.Tenpai, 0, Ready: false)));

        var s = await Table(seats[0], code);
        var draw = Assert.IsType<DrawRecord>(Assert.Single(s.Hands));
        Assert.Equal([true, false, false, true], draw.Tenpai.ToArray());
        Assert.Equal(new[] { 26500, 23500, 23500, 25500 }, s.Scores.ToArray());
        Assert.False(s.DrawCalled);
        Assert.Null((await View(seats[0], code)).Tenpai);
    }

    [Fact]
    public async Task Both_winners_of_a_double_ron_can_declare()
    {
        var (code, _, seats) = await Playing();
        await Task.WhenAll(Call(seats[1], code, new(PlayerAction.Win, 0, Mangan(0))), Call(seats[2], code, new(PlayerAction.Win, 0, Mangan(0))));
        Assert.Equal(new[] { 9000, 33000, 33000, 25000 }, (await Table(seats[0], code)).Scores.ToArray());
    }

    [Fact]
    public async Task A_replacement_player_plays_from_their_own_phone_but_is_not_ranked()
    {
        var made = await Create(EntryMode.NameList);
        await Do(new(OrganizerAction.AddPlayers, Text: "Ann\nBen\nCai"));
        await Do(new(OrganizerAction.AddPlayers, Text: "Dee\nEve\nFay\nGus"));
        var view = await Do(new(OrganizerAction.AddSubstitutes, Text: "Sam"));
        var sam = view.Tournament.Players.Single(p => p.Substitute);
        var phone = Phone();
        Assert.Equal(EntryKind.Player, (await Enter(phone, sam.Code)).Answer!.Kind);
        await Do(new(OrganizerAction.Pair));
        view = await Do(new(OrganizerAction.StartRound));
        Assert.Empty(view.Tournament.Current!.Byes);
        Assert.Equal(2, view.Tournament.Current.Tables.Count);

        Assert.Equal(HttpStatusCode.NoContent, (await Call(phone, made.Code, new(PlayerAction.Win, 0, Mangan(null)))).StatusCode);
        var seen = await View(phone, made.Code);
        Assert.True(seen.Tournament.Player(seen.Me!.Value)!.Substitute);
        Assert.Single(seen.Table!.ToSession().Hands);
        view = await Do(new(OrganizerAction.FinishRound, On: true));
        Assert.Equal(7, view.Tournament.Standings().Count);
        var summary = Assert.Single((await organizer.GetFromJsonAsync<TournamentSummary[]>("/api/tournaments", Json))!);
        Assert.Equal(7, summary.Players);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_penalty_comes_off_the_tournament_points_but_not_the_table(bool zungJung)
    {
        var (code, judgeCode, seats) = await Playing(Rules(zungJung));
        var judge = Phone(judgeCode);
        var win = zungJung ? new WinDeclaration { SelfDrawn = true, HandValue = 40, Patterns = [] } : Mangan(null);
        Assert.Equal(HttpStatusCode.NoContent, (await Call(seats[1], code, new(PlayerAction.Win, 0, win))).StatusCode);
        var before = (await View(judge, code, live: true)).Live![0];
        var amount = zungJung ? 500 : 50000;

        Assert.Equal(HttpStatusCode.NoContent, (await Judge(judge, code, new(JudgeAction.Penalty, 1, Seat: 1, Amount: amount, Note: "Chombo"))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Judge(judge, code, new(JudgeAction.Penalty, 1, Seat: 3, Amount: amount))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Judge(judge, code, new(JudgeAction.Penalty, 1, Seat: 1, Amount: -5))).StatusCode);
        var s = await Table(seats[0], code);
        Assert.False(s.IsOver);
        var mistaken = s.Adjustments.Single(a => a.Seat == 3).At;
        Assert.Equal(HttpStatusCode.NoContent, (await Judge(judge, code, new(JudgeAction.CancelPenalty, 1, Given: mistaken))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Judge(judge, code, new(JudgeAction.CancelPenalty, 1, Given: mistaken))).StatusCode);

        var result = (await Do(new(OrganizerAction.FinishRound, On: true))).Tournament.Current!.Tables[0].Result!;
        Assert.Equal(before.Scores, result.Scores);
        Assert.Equal(before.Places, result.Places);
        Assert.Equal(before.Points!.Select((p, seat) => seat == 1 ? p - (zungJung ? 5000 : 500) : p), result.Points);
    }

    [Fact]
    public async Task A_penalty_at_a_table_that_never_played_is_all_that_counts()
    {
        var (code, judgeCode, _) = await Playing();
        await Judge(Phone(judgeCode), code, new(JudgeAction.Penalty, 0, Seat: 0, Amount: 20000, Note: "Late"));
        var done = (await Do(new(OrganizerAction.FinishRound, On: true))).Tournament;
        Assert.Equal(new[] { -200, 0, 0, 0 }, done.Current!.Tables[0].Result!.Points);
        Assert.All(done.Standings(), r => Assert.Equal(0, r.Firsts));
    }

    [Fact]
    public async Task Riichi_needs_the_points_for_the_stick()
    {
        var (code, judgeCode, seats) = await Playing();
        var judge = Phone(judgeCode);
        await Judge(judge, code, new(JudgeAction.Adjust, 0, Seat: 2, Amount: -24500, Note: "Chombo"));
        Assert.Equal(HttpStatusCode.Conflict, (await Call(seats[2], code, new(PlayerAction.Riichi, 0))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Judge(judge, code, new(JudgeAction.Riichi, 0, Seat: 2))).StatusCode);
        var s = await Table(seats[0], code);
        Assert.Equal(500, s.Scores[2]);
        Assert.False(s.IsOver);
    }

    [Fact]
    public async Task Final_scores_can_be_entered_with_a_tie_for_first_and_sticks_on_the_table()
    {
        var (code, judgeCode, seats) = await Playing();
        await Call(seats[1], code, new(PlayerAction.Riichi, 0));
        await Call(seats[0], code, new(PlayerAction.AbortiveDraw, 0));
        Assert.Equal(1, (await Table(seats[0], code)).Position.Pot);
        int[] scores = [35000, 35000, 20000, 10000];
        Assert.Equal(HttpStatusCode.NoContent, (await Judge(Phone(judgeCode), code, new(JudgeAction.SetScores, 1, Scores: scores))).StatusCode);
        var result = (await Do(new(OrganizerAction.FinishRound))).Tournament.Current!.Tables[0].Result!;
        Assert.Equal(scores, result.Scores);
        Assert.Equal(new[] { 450, 150, -200, -400 }, result.Points);
    }

    [Fact]
    public async Task Final_scores_can_put_someone_else_first_after_the_dealer_ended_the_game_in_the_lead()
    {
        var (code, judgeCode, seats) = await Playing();
        var judge = Phone(judgeCode);
        for (var hand = 0; hand < 7; hand++)
            await Judge(judge, code, new(JudgeAction.Win, hand, Seat: (hand + 1) % 4, Win: Mangan(null) with { Han = 1 }));
        await Judge(judge, code, new(JudgeAction.Adjust, 7, Seat: 3, Amount: 15000, Note: "Correction"));
        await Judge(judge, code, new(JudgeAction.Riichi, 7, Seat: 1));
        await Judge(judge, code, new(JudgeAction.Riichi, 7, Seat: 3));
        await Judge(judge, code, new(JudgeAction.Draw, 7, Tenpai: [false, true, false, true]));
        var s = await Table(seats[0], code);
        Assert.True(s.IsOver);
        Assert.Equal(2, s.Position.Pot);

        int[] scores = [44000, 12000, 26000, 18000];
        Assert.Equal(HttpStatusCode.NoContent, (await Judge(judge, code, new(JudgeAction.SetScores, 8, Scores: scores))).StatusCode);
        s = await Table(seats[0], code);
        Assert.True(s.IsOver);
        Assert.Equal(scores, s.Scores.ToArray());
    }

    [Fact]
    public async Task A_round_ends_with_the_results_and_the_next_gets_new_table_codes()
    {
        var (code, judgeCode, seats) = await Playing();
        var first = (await View(seats[0], code)).Tournament.Current!.Tables[0].Code;

        // The table's code shows the table like any other; seats aren't claimed there.
        var watched = await seats[0].GetFromJsonAsync<JsonElement>($"/api/watch/{first}");
        Assert.True(watched.GetProperty("tournament").GetBoolean());
        Assert.Equal(HttpStatusCode.Conflict, (await Phone().PutAsJsonAsync($"/api/watch/{first}/seat", new SeatClaim(0))).StatusCode);

        await Call(seats[2], code, new(PlayerAction.Win, 0, Mangan(null)));
        Assert.Equal(HttpStatusCode.Conflict, (await Send(new(OrganizerAction.FinishRound))).StatusCode); // still playing
        await Judge(Phone(judgeCode), code, new(JudgeAction.Adjust, 1, Seat: 0, Amount: -8000, Note: "Chombo"));
        var done = await Do(new(OrganizerAction.FinishRound, On: true));
        var result = done.Tournament.Current!.Tables[0].Result!;
        Assert.Equal(new[] { 13000, 23000, 33000, 23000 }, result.Scores);
        Assert.Equal(new[] { 4, 2, 1, 3 }, result.Places);
        Assert.Equal(HttpStatusCode.Conflict, (await Call(seats[2], code, new(PlayerAction.Riichi, 1))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Judge(organizer, code, new(JudgeAction.Undo, 1))).StatusCode);

        // Back into the round to put a table right.
        await Do(new(OrganizerAction.ReopenRound));
        Assert.Equal(HttpStatusCode.NoContent, (await Judge(organizer, code, new(JudgeAction.SetScores, 1, Scores: [10000, 20000, 30000, 40000]))).StatusCode);
        done = await Do(new(OrganizerAction.FinishRound));
        Assert.Equal(new[] { 10000, 20000, 30000, 40000 }, done.Tournament.Current!.Tables[0].Result!.Scores);

        var next = await Do(new(OrganizerAction.Pair));
        Assert.NotEqual(first, next.Tournament.Current!.Tables[0].Code);
        Assert.Equal(HttpStatusCode.Conflict, (await Call(seats[0], code, new(PlayerAction.Riichi, 0))).StatusCode); // not started
        var unpaired = next.Tournament.Current.Tables[0].Code;
        await Do(new(OrganizerAction.Unpair));
        Assert.Equal(HttpStatusCode.NotFound, (await Phone().GetAsync($"/api/watch/{unpaired}")).StatusCode);
    }

    [Fact]
    public async Task The_clock_reaches_every_table_and_renaming_a_player_too()
    {
        var (code, _, seats) = await Playing(Rules() with { ExtraHands = 1 });
        var s = await Table(seats[0], code);
        Assert.Equal((await View(seats[0], code)).Tournament.Current!.Clock!.EndsAt, s.Deadline);
        await Do(new(OrganizerAction.RunClock, On: false));
        Assert.Null((await Table(seats[0], code)).Deadline);
        await Do(new(OrganizerAction.RunClock, On: true));
        await Do(new(OrganizerAction.AddTime, Number: -300)); // time is up now
        await Call(seats[0], code, new(PlayerAction.Draw, 0));
        foreach (var seat in seats) await Call(seat, code, new(PlayerAction.Tenpai, 0));
        Assert.False((await Table(seats[0], code)).IsOver); // one more hand
        await Call(seats[0], code, new(PlayerAction.AbortiveDraw, 1));
        Assert.True((await Table(seats[0], code)).IsOver);

        var me = (await View(seats[0], code)).Me!.Value;
        await Do(new(OrganizerAction.Rename, Player: me, Text: "Zed"));
        Assert.Equal("Zed", (await Table(seats[0], code)).Players[0]);
    }

    [Fact]
    public async Task A_table_that_a_judge_opens_again_goes_on_by_the_rounds_clock()
    {
        var (code, judge, seats) = await Playing(Rules());
        var umpire = Phone(judge);
        await Do(new(OrganizerAction.AddTime, Number: -300)); // time is up now
        await Call(seats[0], code, new(PlayerAction.AbortiveDraw, 0));
        Assert.True((await Table(seats[0], code)).IsOver);

        await Do(new(OrganizerAction.AddTime, Number: 30));
        Assert.True((await Table(seats[0], code)).IsOver); // more time alone opens no table again
        Assert.Equal(HttpStatusCode.NoContent, (await Judge(umpire, code, new(JudgeAction.Undo, 1))).StatusCode);
        var clock = (await View(seats[0], code)).Tournament.Current!.Clock!.EndsAt;
        Assert.Equal(clock, (await Table(seats[0], code)).Deadline);
        await Call(seats[0], code, new(PlayerAction.AbortiveDraw, 0));
        Assert.False((await Table(seats[0], code)).IsOver);
    }

    [Fact]
    public async Task A_players_name_can_be_taken_out_of_every_round()
    {
        var (code, judge, seats) = await Playing();
        var umpire = Phone(judge);
        var me = (await View(seats[0], code)).Me!.Value;
        var name = (await View(seats[0], code)).Tournament.NameOf(me);
        Assert.Equal(HttpStatusCode.Conflict, (await Send(new(OrganizerAction.EraseName, 99, Text: "Player 99"))).StatusCode);
        await Judge(umpire, code, new(JudgeAction.Warn, 0, 0, Note: "late again"));
        await Judge(umpire, code, new(JudgeAction.Warn, 0, 1, Note: $"argued with {name.ToLowerInvariant()}, not {name}ette"));
        var first = (await View(seats[0], code)).Tournament.Current!.Tables[0];
        await Do(new(OrganizerAction.FinishRound, On: true));
        await Do(new(OrganizerAction.Pair));

        var after = await Do(new(OrganizerAction.EraseName, me, Text: "Player 1"));
        Assert.DoesNotContain($"\"{name}\"", JsonSerializer.Serialize(after, Json));
        Assert.Equal(["–", $"argued with Player 1, not {name}ette"], after.Tournament.PenaltyRecord([]).OrderBy(p => p.Player == me ? 0 : 1).Select(p => p.Note));
        Assert.True(after.Tournament.Player(me)!.HasPhone); // still playing
        var games = factory.Services.GetRequiredService<ISessionStore>();
        foreach (var table in new[] { first, after.Tournament.Current!.Tables[0] })
        {
            var saved = (await games.FindByShareCodeAsync(table.Code, default))!.Snapshot;
            Assert.Contains("Player 1", saved.Players!);
            Assert.DoesNotContain(name, saved.Players!);
            Assert.DoesNotContain("late again", JsonSerializer.Serialize(saved, Json));
        }

        await Do(new(OrganizerAction.Unpair));
        await Do(new(OrganizerAction.End));
        Assert.False((await Do(new(OrganizerAction.EraseName, me, Text: "Player 1"))).Tournament.Player(me)!.HasPhone);
        Assert.Null((await View(seats[0], code)).Me);
    }

    [Fact]
    public async Task A_replacement_players_name_goes_from_tables_they_were_taken_off()
    {
        var (code, _, seats) = await Playing();
        await Call(seats[1], code, new(PlayerAction.Win, 0, Mangan(null)));
        var gone = (await View(seats[0], code)).Me!.Value;
        var nora = (await Do(new(OrganizerAction.Replace, gone, Text: "Nora"))).Tournament.Players[^1].Id;
        await Call(seats[1], code, new(PlayerAction.Win, 1, Mangan(null)));
        await Do(new(OrganizerAction.PutBack, gone));
        var table = (await Do(new(OrganizerAction.FinishRound, On: true))).Tournament.Current!.Tables[0];
        await Do(new(OrganizerAction.EraseName, nora, Text: "Player 5"));
        var saved = JsonSerializer.Serialize((await factory.Services.GetRequiredService<ISessionStore>().FindByShareCodeAsync(table.Code, default))!.Snapshot, Json);
        Assert.Contains("Player 5", saved);
        Assert.DoesNotContain("Nora", saved);
    }

    [Fact]
    public async Task Before_the_start_a_player_is_removed_instead()
    {
        await Create(EntryMode.NameList);
        await Do(new(OrganizerAction.AddPlayers, Text: "Ann"));
        Assert.Equal(HttpStatusCode.Conflict, (await Send(new(OrganizerAction.EraseName, 1, Text: "Player 1"))).StatusCode);
        Assert.Empty((await Do(new(OrganizerAction.Remove, 1))).Tournament.Players);
    }

    [Theory]
    [InlineData(null, 14)]
    [InlineData(-3, 14)]
    [InlineData(30, 44)]
    [InlineData(9000, 194)]
    public async Task A_tournament_is_kept_14_days_after_its_last_change_or_planned_day(int? startsIn, int days)
    {
        var rules = Rules() with { Schedule = new() { StartsAt = startsIn is { } d ? DateTimeOffset.UtcNow.AddDays(d) : null } };
        var made = await Create(EntryMode.NameList, rules);
        Assert.InRange((made.ExpiresAt - DateTimeOffset.UtcNow).TotalDays, days - 0.1, days + 0.1);
        Assert.InRange(((await Do(new(OrganizerAction.AddPlayers, Text: "Ann"))).ExpiresAt - DateTimeOffset.UtcNow).TotalDays, days - 0.1, days + 0.1);
    }

    [Fact]
    public async Task Zung_jung_draws_need_no_answers()
    {
        var (code, _, seats) = await Playing(Rules(zungJung: true));
        Assert.Equal(HttpStatusCode.NoContent, (await Call(seats[1], code, new(PlayerAction.Draw, 0))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Call(seats[2], code, new(PlayerAction.Draw, 0))).StatusCode); // the same draw, tapped twice
        Assert.Equal(HttpStatusCode.Conflict, (await Call(seats[2], code, new(PlayerAction.Riichi, 1))).StatusCode);
        await Call(seats[1], code, new(PlayerAction.Win, 1, new WinDeclaration { SelfDrawn = true, HandValue = 10, Patterns = ["All Sequences"] }));
        Assert.Equal(ZungJungSettings.DefaultStartingScore + 30, (await Table(seats[0], code)).Scores[1]);
    }

    [Fact]
    public async Task Someone_typing_wrong_codes_doesnt_stop_the_hall()
    {
        using var strict = new ApiFactory { ExtraSettings = new Dictionary<string, string?> { ["Tournaments:FailedCodesAllowed"] = "3" } };
        var keeper = strict.Keeper();
        var made = (await (await keeper.PutAsJsonAsync($"/api/tournaments/{id}", new TournamentSetup("Cup", Rules(), EntryMode.SharedCode), Json)).Content.ReadFromJsonAsync<OrganizerView>(Json))!;
        var phone = strict.CreateClient();
        phone.DefaultRequestHeaders.Add(TableSeats.Header, KeeperKeys.New());
        for (var i = 0; i < 3; i++) Assert.Equal(HttpStatusCode.NotFound, (await Enter(phone, ShareCodes.New())).Status);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await Enter(phone, ShareCodes.New())).Status);
        Assert.Equal(HttpStatusCode.OK, (await Enter(phone, made.Code, "Ann")).Status);
    }

    [Fact]
    public async Task Nothing_changed_costs_an_empty_answer_and_everything_survives_a_restart()
    {
        var (code, _, seats) = await Playing();
        var first = await seats[0].GetAsync($"/api/tournament/{code}?live=true");
        var again = new HttpRequestMessage(HttpMethod.Get, $"/api/tournament/{code}?live=true");
        again.Headers.TryAddWithoutValidation(TournamentEndpoints.HaveHeader, first.Headers.ETag!.ToString());
        Assert.Equal(HttpStatusCode.NoContent, (await seats[0].SendAsync(again)).StatusCode);
        await Call(seats[2], code, new(PlayerAction.Riichi, 0));
        again = new HttpRequestMessage(HttpMethod.Get, $"/api/tournament/{code}?live=true");
        again.Headers.TryAddWithoutValidation(TournamentEndpoints.HaveHeader, first.Headers.ETag!.ToString());
        Assert.Equal(HttpStatusCode.OK, (await seats[0].SendAsync(again)).StatusCode);

        var options = Microsoft.Extensions.Options.Options.Create(new Hosting.StorageOptions { Directory = factory.DataDirectory });
        var store = new FileTournamentStore(options, TimeProvider.System, Microsoft.Extensions.Logging.Abstractions.NullLogger<FileTournamentStore>.Instance);
        var saved = await store.FindAsync(code, default);
        Assert.Equal(4, saved!.Snapshot.Tournament.Players.Count);
        Assert.Equal(RoundState.Playing, saved.Snapshot.Tournament.Current!.State);
    }

    [Fact]
    public async Task Phones_that_ask_for_changes_get_only_those_and_end_up_with_the_same()
    {
        var made = await Create(EntryMode.NameList, Rules() with { Showcase = new() { DuringRounds = true } });
        var list = await Do(new(OrganizerAction.AddPlayers, Text: string.Join('\n', Enumerable.Range(1, 8).Select(i => $"P{i}"))));
        var phones = new Dictionary<int, HttpClient>();
        foreach (var p in list.Tournament.Players)
        {
            phones[p.Id] = Phone();
            await Enter(phones[p.Id], p.Code);
        }
        await Do(new(OrganizerAction.Pair));
        var tables = (await Do(new(OrganizerAction.StartRound))).Tournament.Current!.Tables;
        var me = phones[tables[0].Seats[0]];
        var path = $"/api/tournament/{made.Code}?live=true";

        var first = await me.GetAsync(path);
        var (tag, held) = (first.Headers.ETag!.ToString(), (await first.Content.ReadFromJsonAsync<TournamentView>(Json))!);
        async Task<TournamentView> Ask()
        {
            var ask = new HttpRequestMessage(HttpMethod.Get, path + "&changes=true");
            ask.Headers.TryAddWithoutValidation(TournamentEndpoints.HaveHeader, tag);
            var answer = await me.SendAsync(ask);
            Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
            var news = (await answer.Content.ReadFromJsonAsync<TournamentView>(Json))!;
            (tag, held) = (answer.Headers.ETag!.ToString(), news.Onto(held));
            var whole = (await me.GetFromJsonAsync<TournamentView>(path, Json))!;
            Assert.Equal(JsonSerializer.Serialize(whole with { Now = default }, Json), JsonSerializer.Serialize(held with { Now = default }, Json));
            return news;
        }

        // Another table: neither the tournament nor this player's own table.
        await Call(phones[tables[1].Seats[1]], made.Code, new(PlayerAction.Win, 0, Mangan(0) with { Han = 6 }));
        Assert.True(await Ask() is { SameTournament: true, SameTable: true, Tournament: null, Table: null, BigHands.Count: 1 });
        // Their own table.
        await Call(phones[tables[0].Seats[1]], made.Code, new(PlayerAction.Win, 0, Mangan(0)));
        Assert.True(await Ask() is { SameTournament: true, SameTable: false, Table: not null });
        // The tournament.
        await Do(new(OrganizerAction.FinishRound, On: true));
        Assert.True(await Ask() is { SameTournament: false, Tournament: not null });
        await Do(new(OrganizerAction.Pair));
        Assert.True(await Ask() is { SameTournament: false, SameTable: false });

        // A tag that isn't one of ours, and one from before this phone played for someone, get everything.
        tag = "\"zz-1\"";
        Assert.False((await Ask()).SameTournament);
        var seen = await Phone().GetAsync(path);
        var mixed = new HttpRequestMessage(HttpMethod.Get, path + "&changes=true");
        mixed.Headers.TryAddWithoutValidation(TournamentEndpoints.HaveHeader, seen.Headers.ETag!.ToString());
        Assert.False((await (await me.SendAsync(mixed)).Content.ReadFromJsonAsync<TournamentView>(Json))!.SameTournament);
    }

    [Fact]
    public async Task Answers_are_compressed()
    {
        var (code, _, _) = await Playing();
        var ask = new HttpRequestMessage(HttpMethod.Get, $"/api/tournament/{code}?live=true");
        ask.Headers.TryAddWithoutValidation("Accept-Encoding", "br");
        Assert.Equal(["br"], (await factory.CreateClient().SendAsync(ask)).Content.Headers.ContentEncoding);
    }

    [Fact]
    public async Task Deleting_a_tournament_removes_its_tables()
    {
        var (code, _, seats) = await Playing();
        var table = (await View(seats[0], code)).Tournament.Current!.Tables[0].Code;
        Assert.Equal(HttpStatusCode.NoContent, (await organizer.DeleteAsync($"/api/tournaments/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await seats[0].GetAsync($"/api/tournament/{code}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await seats[0].GetAsync($"/api/watch/{table}")).StatusCode);
    }

    [Fact]
    public async Task Phones_asking_for_a_deleted_tournament_do_not_shut_the_hall_out()
    {
        using var strict = new ApiFactory { ExtraSettings = new Dictionary<string, string?> { ["Tournaments:FailedCodesAllowed"] = "3" } };
        var keeper = strict.Keeper();
        var made = (await (await keeper.PutAsJsonAsync($"/api/tournaments/{id}", new TournamentSetup("Cup", Rules(), EntryMode.SharedCode), Json)).Content.ReadFromJsonAsync<OrganizerView>(Json))!;
        Assert.Equal(HttpStatusCode.NoContent, (await keeper.DeleteAsync($"/api/tournaments/{id}")).StatusCode);
        var phone = strict.CreateClient();
        phone.DefaultRequestHeaders.Add(TableSeats.Header, KeeperKeys.New());
        for (var i = 0; i < 10; i++)
            Assert.Equal(HttpStatusCode.NotFound, (await phone.GetAsync($"/api/tournament/{made.Code}?live=true")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Enter(phone, ShareCodes.New())).Status);
    }

    [Fact]
    public async Task The_big_screen_gets_the_big_hands_the_organizer_wants_shown()
    {
        var (code, _, seats) = await Playing();
        Assert.Equal(HttpStatusCode.NoContent, (await Call(seats[1], code, new(PlayerAction.Win, 0, Mangan(0) with { Han = 6 }))).StatusCode);
        Assert.Empty((await View(seats[0], code, live: true)).BigHands!); // not during a round unless chosen

        var kept = await Do(new(OrganizerAction.ChangeShowcase, Showcase: new() { DuringRounds = true, Voice = true }));
        Assert.True(kept.Tournament.Rules.Showcase is { DuringRounds: true, Voice: true });
        var view = await View(seats[0], code, live: true);
        var hand = Assert.Single(view.BigHands!);
        Assert.Equal((1, 1, 0, 12000), (hand.Round, hand.Table, hand.Hand, hand.Points));
        Assert.Equal((await View(seats[1], code)).Me, hand.Player);
        Assert.Equal(HttpStatusCode.OK, (await Phone().GetAsync($"/api/watch/{hand.Code}")).StatusCode); // where the screen finds its tiles
        Assert.Null((await View(seats[0], code)).BigHands);

        await Do(new(OrganizerAction.FinishRound, On: true));
        Assert.Equal(hand, Assert.Single((await View(seats[0], code, live: true)).BigHands!));
        Assert.Equal(HttpStatusCode.Conflict, (await Send(new(OrganizerAction.ChangeShowcase, Showcase: new() { AtEnd = 9 }))).StatusCode);
    }

    /// <summary>A PNG of this many bytes, as far as the server looks into it.</summary>
    private static string Png(int size, byte fill = 1) => "data:image/png;base64," + Convert.ToBase64String([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A,
        0, 0, 0, 13, .. "IHDR"u8, 0, 0, 0, 9, 0, 0, 0, 9, 8, 0, 0, 0, 0, 0, 0, 0, 0,
        0, 0, (byte)((size - 57) >> 8), (byte)(size - 57), .. "IDAT"u8, .. Enumerable.Repeat(fill, size - 57), 0, 0, 0, 0,
        0, 0, 0, 0, .. "IEND"u8, 0, 0, 0, 0]);

    [Fact]
    public async Task The_organizer_sets_the_big_screens_background_and_logo()
    {
        var setup = new TournamentSetup("Winter Cup", Rules(), EntryMode.SharedCode, Background: ScreenBackground.Navy);
        var made = (await (await organizer.PutAsJsonAsync($"/api/tournaments/{id}", setup, Json)).Content.ReadFromJsonAsync<OrganizerView>(Json))!;
        Assert.Equal(ScreenBackground.Navy, made.Tournament.Background);
        await Do(new(OrganizerAction.ChangeBackground, Background: ScreenBackground.Ink));
        var screen = Phone();
        var address = $"/api/tournament/{made.Code}/logo";
        Assert.Equal(HttpStatusCode.NotFound, (await screen.GetAsync(address)).StatusCode);

        var tag = (await Do(new(OrganizerAction.ChangeLogo, Text: Png(TournamentLogo.MaxBytes)))).Tournament.Logo;
        await Do(new(OrganizerAction.ChangeRules, Rules: Rules() with { Rounds = 3 })); // leaves the look alone
        var view = await View(screen, made.Code);
        Assert.Equal((ScreenBackground.Ink, tag), (view.Tournament.Background, view.Tournament.Logo));
        Assert.NotNull(tag);
        Assert.Equal(Png(TournamentLogo.MaxBytes), (await screen.GetFromJsonAsync<LogoAnswer>(address, Json))!.Data);

        // Another one takes its place, and refused ones don't.
        Assert.NotEqual(tag, (await Do(new(OrganizerAction.ChangeLogo, Text: Png(100, 2)))).Tournament.Logo);
        foreach (var bad in new[]
                 {
                     Png(TournamentLogo.MaxBytes + 1), "", "https://example.com/logo.png", "data:image/png;base64,%%%", Png(100).Replace("png", "jpeg"),
                     "data:image/svg+xml;base64," + Convert.ToBase64String("<svg xmlns='http://www.w3.org/2000/svg'/>"u8),
                 })
            Assert.Equal(HttpStatusCode.Conflict, (await Send(new(OrganizerAction.ChangeLogo, Text: bad))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Send(new(OrganizerAction.ChangeBackground, Background: (ScreenBackground)99))).StatusCode);
        Assert.Equal(Png(100, 2), (await screen.GetFromJsonAsync<LogoAnswer>(address, Json))!.Data);
        Assert.Equal(HttpStatusCode.NotFound, (await factory.Keeper(KeeperKeys.New()).PostAsJsonAsync($"/api/tournaments/{id}", new OrganizerCommand(OrganizerAction.ChangeLogo), Json)).StatusCode);

        Assert.Null((await Do(new(OrganizerAction.ChangeLogo))).Tournament.Logo);
        Assert.Equal(HttpStatusCode.NotFound, (await screen.GetAsync(address)).StatusCode);

        // It goes with the tournament.
        await Do(new(OrganizerAction.ChangeLogo, Text: Png(100)));
        var store = factory.Services.GetRequiredService<ITournamentStore>();
        Assert.NotNull(await store.GetLogoAsync(id, default));
        await organizer.DeleteAsync($"/api/tournaments/{id}");
        Assert.Null(await store.GetLogoAsync(id, default));
    }

    [Fact]
    public async Task A_logo_is_kept_as_long_as_its_tournament()
    {
        var made = await Create(EntryMode.SharedCode);
        await Do(new(OrganizerAction.ChangeLogo, Text: Png(100)));
        var store = factory.Services.GetRequiredService<ITournamentStore>();
        var saved = (await store.GetLogoAsync(id, default))!;
        Assert.InRange((made.ExpiresAt - saved.ExpiresAt).Duration(), TimeSpan.Zero, TimeSpan.FromMinutes(1));
        // Saved long ago, with the tournament changed since; a server that has just started has neither in memory.
        await store.SaveLogoAsync(id, saved with { ExpiresAt = saved.ExpiresAt.AddDays(-30) }, 1000, default);
        var fresh = ActivatorUtilities.CreateInstance<TournamentService>(factory.Services);
        var document = (await fresh.GetAsync(id, default))!;
        Assert.Equal(Png(100), await fresh.LogoAsync(document, new DefaultHttpContext(), default));
        Assert.Equal(document.ExpiresAt, (await store.GetLogoAsync(id, default))!.ExpiresAt);

        // One saved when the server took more than it does now isn't shown.
        await store.SaveLogoAsync(id, saved with { Logo = new("old", "data:image/png;base64,iVBORw0KGgo=") }, 1000, default);
        fresh = ActivatorUtilities.CreateInstance<TournamentService>(factory.Services);
        Assert.Null(await fresh.LogoAsync(document, new DefaultHttpContext(), default));
    }

    [Fact]
    public async Task One_address_fetches_only_so_many_logos()
    {
        var (strict, keeper, made, cup) = await Strict(("LogosPerMinute", "2"));
        using var _ = strict;
        (await keeper.PostAsJsonAsync($"/api/tournaments/{cup}", new OrganizerCommand(OrganizerAction.ChangeLogo, Text: Png(100)), Json)).EnsureSuccessStatusCode();
        for (var i = 0; i < 2; i++) Assert.Equal(HttpStatusCode.OK, (await keeper.GetAsync($"/api/tournament/{made.Code}/logo")).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await keeper.GetAsync($"/api/tournament/{made.Code}/logo")).StatusCode);
    }

    private static async Task<HttpResponseMessage> SendAs(HttpClient client, string request, string address, object body)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, address) { Content = JsonContent.Create(body, body.GetType(), options: Json) };
        message.Headers.Add(Once.Header, request);
        return await client.SendAsync(message);
    }

    [Fact]
    public async Task A_request_sent_again_after_its_answer_got_lost_counts_once()
    {
        var (code, judgeCode, seats) = await Playing();
        var judge = Phone(judgeCode);
        var address = $"/api/tournament/{code}/tables/1/judge";
        var penalty = new JudgeCall(JudgeAction.Penalty, 0, 1, Amount: 8000);

        var both = await Task.WhenAll(SendAs(judge, "one", address, penalty), SendAs(judge, "one", address, penalty));
        Assert.All(both, answer => Assert.Equal(HttpStatusCode.NoContent, answer.StatusCode));
        Assert.Equal(-8000, (await Table(seats[0], code)).Penalties[1]);
        // A second penalty of the same size is another request.
        await SendAs(judge, "two", address, penalty);
        Assert.Equal(-16000, (await Table(seats[0], code)).Penalties[1]);

        var win = new PlayerCall(PlayerAction.Win, 0, Mangan(0));
        Assert.Equal(HttpStatusCode.NoContent, (await SendAs(seats[1], "win", $"/api/tournament/{code}/call", win)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await SendAs(seats[1], "win", $"/api/tournament/{code}/call", win)).StatusCode);
        Assert.Single((await Table(seats[0], code)).Hands);

        var ends = (await View(seats[0], code)).Tournament.Current!.Clock!.EndsAt;
        for (var i = 0; i < 2; i++)
        {
            var answer = await SendAs(organizer, "time", $"/api/tournaments/{id}", new OrganizerCommand(OrganizerAction.AddTime, Number: 5));
            Assert.Equal(ends + TimeSpan.FromMinutes(5), (await answer.Content.ReadFromJsonAsync<OrganizerView>(Json))!.Tournament.Current!.Clock!.EndsAt);
        }
    }

    [Fact]
    public async Task A_refused_request_can_be_sent_again()
    {
        var (code, _, seats) = await Playing();
        var tenpai = new PlayerCall(PlayerAction.Tenpai, 0, Ready: true);
        Assert.Equal(HttpStatusCode.Conflict, (await SendAs(seats[1], "ready", $"/api/tournament/{code}/call", tenpai)).StatusCode);
        await Call(seats[0], code, new(PlayerAction.Draw, 0));
        Assert.Equal(HttpStatusCode.NoContent, (await SendAs(seats[1], "ready", $"/api/tournament/{code}/call", tenpai)).StatusCode);
        Assert.True((await View(seats[1], code)).Tenpai);
    }

    [Fact]
    public async Task A_judge_puts_a_penalty_stick_in_the_pool()
    {
        var (code, judgeCode, seats) = await Playing();
        var judge = Phone(judgeCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Judge(judge, code, new(JudgeAction.CancelPenalty, 0, Given: DateTimeOffset.UnixEpoch))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Judge(judge, code, new(JudgeAction.PoolPenalty, 0, 1, Amount: 500))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Judge(judge, code, new(JudgeAction.PoolPenalty, 0, 1, Amount: 1000))).StatusCode);
        var table = await Table(seats[0], code);
        Assert.Equal((1, 24000), (table.Pot, table.Scores[1]));

        Assert.Equal(HttpStatusCode.NoContent, (await Call(seats[2], code, new(PlayerAction.Win, 0, Mangan(0)))).StatusCode);
        Assert.Equal(34000, (await Table(seats[0], code)).Scores[2]);
        Assert.Equal(HttpStatusCode.Conflict, (await Judge(judge, code, new(JudgeAction.CancelPenalty, 1, Given: table.Adjustments[0].At))).StatusCode);

        await Judge(judge, code, new(JudgeAction.Undo, 1));
        Assert.Equal(HttpStatusCode.NoContent, (await Judge(judge, code, new(JudgeAction.CancelPenalty, 0, Given: table.Adjustments[0].At))).StatusCode);
        Assert.Equal(0, (await Table(seats[0], code)).Pot);
    }

    /// <summary>A database that has saved, but takes a moment to say so.</summary>
    private sealed class SlowToAnswer(ISessionStore inner) : ISessionStore
    {
        public bool Slow { get; set; }

        public async Task SaveAsync(SessionDocument document, CancellationToken cancellationToken)
        {
            await inner.SaveAsync(document, CancellationToken.None);
            if (Slow) await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken);
        }

        public Task<IReadOnlyList<SessionDocument>> ListAsync(string ownerKeyHash, DateTimeOffset since, CancellationToken cancellationToken) => inner.ListAsync(ownerKeyHash, since, cancellationToken);
        public Task<SessionDocument?> GetAsync(Guid id, CancellationToken cancellationToken) => inner.GetAsync(id, cancellationToken);
        public Task<SessionDocument?> FindByShareCodeAsync(string code, CancellationToken cancellationToken) => inner.FindByShareCodeAsync(code, cancellationToken);
        public Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken) => inner.DeleteAsync(id, cancellationToken);
    }

    [Fact]
    public async Task What_a_phone_declared_as_it_lost_its_connection_is_not_overwritten()
    {
        SlowToAnswer? store = null;
        using var slow = new ApiFactory
        {
            TestServices = services =>
            {
                var made = services.Single(s => s.ServiceType == typeof(ISessionStore));
                services.Remove(made);
                services.AddSingleton<ISessionStore>(p => store = new SlowToAnswer((ISessionStore)ActivatorUtilities.CreateInstance(p, typeof(FileSessionStore))));
            },
        };
        using var keeper = slow.Keeper();
        var made = await (await keeper.PutAsJsonAsync($"/api/tournaments/{id}", new TournamentSetup("Cup", Rules(), EntryMode.SharedCode), Json)).Content.ReadFromJsonAsync<OrganizerView>(Json);
        var phones = new Dictionary<int, HttpClient>();
        for (var i = 0; i < 4; i++)
        {
            var phone = slow.CreateClient();
            phone.DefaultRequestHeaders.Add(TableSeats.Header, KeeperKeys.New());
            await Enter(phone, made!.Code, $"P{i}");
            phones[(await View(phone, made.Code)).Me!.Value] = phone;
        }
        await keeper.PostAsJsonAsync($"/api/tournaments/{id}", new OrganizerCommand(OrganizerAction.Pair), Json);
        await keeper.PostAsJsonAsync($"/api/tournaments/{id}", new OrganizerCommand(OrganizerAction.StartRound), Json);
        var seats = (await View(phones.Values.First(), made!.Code)).Tournament.Current!.Tables[0].Seats.Select(p => phones[p]).ToList();

        store!.Slow = true;
        using var gone = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            seats[0].PostAsJsonAsync($"/api/tournament/{made.Code}/call", new PlayerCall(PlayerAction.Riichi, 0), Json, gone.Token));
        Assert.Equal(HttpStatusCode.NoContent, (await Call(seats[1], made.Code, new(PlayerAction.Riichi, 0))).StatusCode);

        var table = await Table(seats[2], made.Code);
        Assert.True(table.PendingRiichi is [true, true, false, false]);
    }

    [Fact]
    public async Task A_replaced_player_keeps_the_big_hand_they_won_and_their_phone_loses_the_seat()
    {
        var (code, judge, seats) = await Playing();
        await Do(new(OrganizerAction.ChangeShowcase, Showcase: new() { DuringRounds = true }));
        var baiman = new WinDeclaration { SelfDrawn = true, Han = 8, Fu = 30, Patterns = [] };
        Assert.Equal(HttpStatusCode.NoContent, (await Call(seats[0], code, new(PlayerAction.Win, 0, baiman))).StatusCode);
        var gone = (await View(seats[0], code)).Me!.Value;

        var after = (await Do(new(OrganizerAction.Replace, gone, Text: "Nora", Number: 30000, On: true))).Tournament;
        Assert.Equal(HttpStatusCode.Conflict, (await Call(seats[0], code, new(PlayerAction.Riichi, 1))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Judge(Phone(judge), code, new(JudgeAction.Win, 1, 0, baiman))).StatusCode);
        async Task<IEnumerable<int>> Shown() => (await View(Phone(), code, live: true)).BigHands!.OrderBy(h => h.Hand).Select(h => h.Player);
        var nora = after.Players[^1].Id;
        Assert.Equal([gone, nora], await Shown());

        // Also when the replacement is undone, on the table's own record too, and once the round is over.
        await Do(new(OrganizerAction.PutBack, gone));
        await Do(new(OrganizerAction.Rename, nora, Text: "Norah"));
        Assert.Equal([gone, nora], await Shown());
        var table = await Table(seats[1], code);
        Assert.Equal([table.Players[0], "Norah"], Enumerable.Range(0, 2).Select(i => table.PlayersAt(i)[0]));
        await Do(new(OrganizerAction.FinishRound, On: true));
        Assert.Equal([gone, nora], await Shown());
    }

    [Theory]
    [InlineData(false, 20000, 30000, -500)]
    [InlineData(true, 200, 100, -3000)]
    public async Task A_penalty_from_before_they_were_replaced_stays_with_the_player(bool zungJung, int before, int after, int points)
    {
        var (code, judge, seats) = await Playing(Rules(zungJung));
        Assert.Equal(HttpStatusCode.NoContent, (await Judge(Phone(judge), code, new(JudgeAction.Penalty, 0, 0, Amount: before))).StatusCode);
        var gone = (await View(seats[0], code)).Me!.Value;
        await Do(new(OrganizerAction.Replace, gone, Text: "Nora", Number: after));
        var done = (await Do(new(OrganizerAction.FinishRound, On: true))).Tournament;
        Assert.Equal(points, done.Standings().Single(r => r.Player == gone).Total);
    }

    [Theory]
    [InlineData(false, 1000, 10)]
    [InlineData(true, 100, 1000)]
    public async Task A_penalty_belongs_to_the_player_it_was_given_to_whoever_has_the_seat(bool zungJung, int unit, int tenths)
    {
        var (code, judgeCode, seats) = await Playing(Rules(zungJung));
        var judge = Phone(judgeCode);
        var first = (await View(seats[0], code)).Me!.Value;
        async Task Penalty(int units) => Assert.Equal(HttpStatusCode.NoContent, (await Judge(judge, code, new(JudgeAction.Penalty, 0, 0, Amount: units * unit))).StatusCode);
        async Task PlayOn()
        {
            await Do(new(OrganizerAction.ReopenRound));
            Assert.Equal(HttpStatusCode.NoContent, (await Judge(judge, code, new(JudgeAction.Undo, 0))).StatusCode);
        }
        async Task<int> OnTheSeat() => (await Table(seats[1], code)).Penalties[0] / unit;
        async Task<int> Total(Tournament? t = null) => (t ?? (await Do(new(OrganizerAction.FinishRound, On: true))).Tournament).Standings().Single(r => r.Player == first).Total / tenths;

        // Given before they are replaced: theirs, and not their replacement's.
        await Penalty(1);
        var nora = (await Do(new(OrganizerAction.Replace, first, Text: "Nora", Number: 10 * unit))).Tournament.Players[^1].Id;
        Assert.Equal(0, await OnTheSeat());
        var live = (await View(seats[0], code, live: true)).Live!.Single();
        Assert.Equal(unit, (await View(seats[0], code)).Tournament.Current is { } now ? now.EarlierPenalty(now.ReplacementOf(first)!, [live]) : 0);

        // The replacement's own penalty is not the first player's, and goes along when another replacement takes over.
        await Penalty(2);
        Assert.Equal(-2, await OnTheSeat());
        var omar = (await Do(new(OrganizerAction.Replace, nora, Text: "Omar"))).Tournament.Players[^1].Id;
        Assert.Equal(0, await OnTheSeat());
        await Penalty(4);
        Assert.Equal(-11, await Total());
        await PlayOn();

        // The first replacement comes back: their own penalty again, not the other's.
        await Do(new(OrganizerAction.Replace, omar, nora));
        Assert.Equal(-2, await OnTheSeat());

        // The judge takes back what the first player was given, under their name as it is now, while someone else plays for them.
        await Do(new(OrganizerAction.Rename, first, Text: "Renamed"));
        var given = (await Table(seats[1], code)).Adjustments;
        Assert.Equal(["Renamed", null, "Omar"], given.Select(a => a.Former?.Name));
        await Judge(judge, code, new(JudgeAction.CancelPenalty, 0, Given: given[0].At));
        Assert.Equal(-10, await Total());
        await PlayOn();

        // Back in their seat, they have only their own.
        await Penalty(8);
        await Do(new(OrganizerAction.PutBack, first));
        Assert.Equal(0, await OnTheSeat());
        await Penalty(1);
        Assert.Equal(-1, await OnTheSeat());
        Assert.Equal(-1, await Total());
    }

    [Fact]
    public async Task A_penalty_from_before_a_replacement_comes_back_with_the_player()
    {
        var (code, judge, seats) = await Playing();
        await Judge(Phone(judge), code, new(JudgeAction.Penalty, 0, 0, Amount: 20000));
        var gone = (await View(seats[0], code)).Me!.Value;
        await Do(new(OrganizerAction.Replace, gone, Text: "Nora", Number: 30000, On: true));
        await Do(new(OrganizerAction.PutBack, gone));
        Assert.Equal(-20000, (await Table(seats[0], code)).Penalties[0]);
    }
    /// <summary>Every phone in the hall asks at the same moment, just when the copy in memory has run out.</summary>
    [Fact]
    public async Task Phones_that_ask_at_the_same_moment_cost_one_read_of_the_database()
    {
        var (code, _, _) = await Playing();
        var (tournaments, games) = (new SlowTournaments(factory.Services.GetRequiredService<ITournamentStore>()), new SlowGames(factory.Services.GetRequiredService<ISessionStore>()));
        using var fresh = ActivatorUtilities.CreateInstance<TournamentService>(factory.Services, tournaments, games); // with nothing in memory

        using var gone = new CancellationTokenSource();
        var first = fresh.FindAsync(code, new DefaultHttpContext(), gone.Token);
        var others = Enumerable.Range(0, 700).Select(_ => fresh.FindAsync(code, new DefaultHttpContext(), default)).ToList();
        await gone.CancelAsync(); // the one the others wait for drops off the network
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        tournaments.Answer.SetResult();
        var found = await Task.WhenAll(others);
        Assert.All(found, d => Assert.Equal(id, d!.Id));
        Assert.Equal(1, tournaments.Reads);

        var asked = Enumerable.Range(0, 700).Select(_ => fresh.LiveAsync(found[0]!.Snapshot.Tournament, default)).ToList();
        games.Answer.SetResult();
        Assert.All(await Task.WhenAll(asked), live => Assert.Single(live));
        Assert.Equal(1, games.Reads);
    }

    /// <summary>A database that answers when told to, and counts what it is asked.</summary>
    private sealed class SlowTournaments(ITournamentStore store) : ITournamentStore
    {
        public readonly TaskCompletionSource Answer = new();
        public int Reads;

        public async Task<TournamentDocument?> FindAsync(string code, CancellationToken ct)
        {
            Interlocked.Increment(ref Reads);
            await Answer.Task.WaitAsync(ct);
            return await store.FindAsync(code, ct);
        }

        public Task<TournamentDocument?> GetAsync(Guid id, CancellationToken ct) => store.GetAsync(id, ct);
        public Task<IReadOnlyList<TournamentDocument>> ListAsync(string organizerKeyHash, CancellationToken ct) => store.ListAsync(organizerKeyHash, ct);
        public Task SaveAsync(TournamentDocument document, CancellationToken ct) => store.SaveAsync(document, ct);
        public Task DeleteAsync(Guid id, CancellationToken ct) => store.DeleteAsync(id, ct);
        public Task<SavedLogo?> GetLogoAsync(Guid tournament, CancellationToken ct) => store.GetLogoAsync(tournament, ct);
        public Task SaveLogoAsync(Guid tournament, SavedLogo logo, int keepSeconds, CancellationToken ct) => store.SaveLogoAsync(tournament, logo, keepSeconds, ct);
        public Task DeleteLogoAsync(Guid tournament, CancellationToken ct) => store.DeleteLogoAsync(tournament, ct);
        public Task<string> KeepPushKeyAsync(Func<string> make, CancellationToken ct) => store.KeepPushKeyAsync(make, ct);
    }

    private sealed class SlowGames(ISessionStore store) : ISessionStore
    {
        public readonly TaskCompletionSource Answer = new();
        public int Reads;

        public async Task<SessionDocument?> GetAsync(Guid id, CancellationToken ct)
        {
            Interlocked.Increment(ref Reads);
            await Answer.Task.WaitAsync(ct);
            return await store.GetAsync(id, ct);
        }

        public Task<IReadOnlyList<SessionDocument>> ListAsync(string ownerKeyHash, DateTimeOffset since, CancellationToken ct) => store.ListAsync(ownerKeyHash, since, ct);
        public Task<SessionDocument?> FindByShareCodeAsync(string code, CancellationToken ct) => store.FindByShareCodeAsync(code, ct);
        public Task SaveAsync(SessionDocument document, CancellationToken ct) => store.SaveAsync(document, ct);
        public Task<bool> DeleteAsync(Guid id, CancellationToken ct) => store.DeleteAsync(id, ct);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_judge_rules_a_hand_dead(bool zungJung)
    {
        var (code, judgeCode, seats) = await Playing(Rules(zungJung));
        var judge = Phone(judgeCode);
        var win = zungJung ? new WinDeclaration { SelfDrawn = true, HandValue = 40, Patterns = [] } : Mangan(null);
        Assert.Equal(HttpStatusCode.Forbidden, (await Judge(seats[0], code, new(JudgeAction.DeadHand, 0, 1))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Judge(judge, code, new(JudgeAction.DeadHand, 0, 1, Note: "Too few tiles"))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Judge(judge, code, new(JudgeAction.DeadHand, 0, 1))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Call(seats[1], code, new(PlayerAction.Win, 0, win))).StatusCode);

        var given = (await Table(seats[1], code)).Adjustments.Single().At;
        Assert.Equal(HttpStatusCode.NoContent, (await Judge(judge, code, new(JudgeAction.CancelPenalty, 0, Given: given))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Call(seats[1], code, new(PlayerAction.Win, 0, win))).StatusCode);
    }

    [Fact]
    public async Task A_dead_hand_answers_the_question_who_was_ready()
    {
        var (code, judgeCode, seats) = await Playing();
        await Call(seats[0], code, new(PlayerAction.Draw, 0));
        foreach (var seat in new[] { 0, 2, 3 }) await Call(seats[seat], code, new(PlayerAction.Tenpai, 0, Ready: seat == 0));
        Assert.Empty((await Table(seats[0], code)).Hands);
        Assert.Equal(HttpStatusCode.NoContent, (await Judge(Phone(judgeCode), code, new(JudgeAction.DeadHand, 0, 1))).StatusCode);
        var s = await Table(seats[0], code);
        Assert.Equal([true, false, false, false], Assert.IsType<DrawRecord>(s.Hands.Single()).Tenpai.ToArray());

        // Called before the draw: nobody waits for them.
        await Judge(Phone(judgeCode), code, new(JudgeAction.DeadHand, 1, 1));
        await Call(seats[0], code, new(PlayerAction.Draw, 1));
        foreach (var seat in new[] { 0, 2, 3 }) await Call(seats[seat], code, new(PlayerAction.Tenpai, 1, Ready: true));
        Assert.Equal(2, (await Table(seats[0], code)).Hands.Count);
    }

    [Fact]
    public async Task A_judge_takes_a_correction_back_before_the_hand_is_undone()
    {
        var (code, judgeCode, seats) = await Playing();
        var judge = Phone(judgeCode);
        await Call(seats[2], code, new(PlayerAction.Win, 0, Mangan(null)));
        await Judge(judge, code, new(JudgeAction.Adjust, 1, Seat: 0, Amount: -8000));
        Assert.Equal(HttpStatusCode.Conflict, (await Judge(judge, code, new(JudgeAction.Undo, 1))).StatusCode);
        var given = (await Table(seats[0], code)).Adjustments!.Single().At;
        Assert.Equal(HttpStatusCode.NoContent, (await Judge(judge, code, new(JudgeAction.CancelPenalty, 1, Given: given))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Judge(judge, code, new(JudgeAction.CancelPenalty, 1, Given: given))).StatusCode);

        // Final scores go back together, once the game is open again.
        await Judge(judge, code, new(JudgeAction.SetScores, 1, Scores: [10000, 20000, 30000, 40000]));
        await Judge(judge, code, new(JudgeAction.Undo, 1));
        Assert.Equal(HttpStatusCode.Conflict, (await Judge(judge, code, new(JudgeAction.Undo, 1))).StatusCode);
        var table = await Table(seats[0], code);
        Assert.True(table.Adjustments!.Count > 1);
        await Judge(judge, code, new(JudgeAction.CancelPenalty, 1, Given: table.Adjustments[0].At));
        Assert.Empty((await Table(seats[0], code)).Adjustments ?? []);
        Assert.Equal(HttpStatusCode.NoContent, (await Judge(judge, code, new(JudgeAction.Undo, 1))).StatusCode);
        Assert.Empty((await Table(seats[0], code)).Hands);
    }

    [Fact]
    public async Task The_organizer_has_a_record_of_what_the_judges_gave()
    {
        var (code, judgeCode, seats) = await Playing();
        var judge = Phone(judgeCode);
        var ids = (await View(seats[0], code)).Tournament.Current!.Tables[0].Seats;
        await Judge(judge, code, new(JudgeAction.DeadHand, 0, 1, Note: "Too few tiles"));
        await Judge(judge, code, new(JudgeAction.Adjust, 0, 2, Amount: 100)); // a correction is no penalty
        await Call(seats[0], code, new(PlayerAction.Win, 0, Mangan(null)));
        await Judge(judge, code, new(JudgeAction.Penalty, 1, 3, Amount: 20000, Note: "Chombo"));
        await Judge(judge, code, new(JudgeAction.PoolPenalty, 1, 0, Amount: 1000));

        async Task<OrganizerView> Mine() => (await organizer.GetFromJsonAsync<OrganizerView>($"/api/tournaments/{id}", Json))!;
        void Check(OrganizerView v, params (int, PenaltyKind, int, string?)[] expected) =>
            Assert.Equal(expected, v.Tournament.PenaltyRecord(v.Live).Select(p => (p.Player, p.Kind, p.Points, p.Note)));
        (int, PenaltyKind, int, string?)[] all = [(ids[1], PenaltyKind.DeadHand, 0, "Too few tiles"), (ids[3], PenaltyKind.Points, 20000, "Chombo"), (ids[0], PenaltyKind.Pool, 1000, null)];
        var now = await Mine();
        Check(now, all);
        Assert.Equal([0, 1, 1], now.Tournament.PenaltyRecord(now.Live).Select(p => p.Hand!.Value.Honba));

        // Whoever is replaced keeps theirs, with the one for being replaced.
        await Do(new(OrganizerAction.Replace, ids[1], Text: "Nora", Number: 5000));
        all = [.. all, (ids[1], PenaltyKind.Replaced, 5000, null)];
        Check(await Mine(), all);

        // Kept with the finished round. The judges get it too, the players don't.
        Check(await Do(new(OrganizerAction.FinishRound, On: true)), all);
        Check(await Mine(), all);
        var judged = await View(judge, code, live: true);
        Assert.Equal(4, judged.Tournament.PenaltyRecord(judged.Live!).Count);
        var seen = await View(seats[0], code, live: true);
        Assert.All(seen.Live!, l => Assert.Null(l.Penalties));
        Assert.All(seen.Tournament.Rounds.SelectMany(r => r.Tables), t => Assert.Null(t.Result!.Penalties));
    }

    [Fact]
    public async Task A_dead_hand_alone_does_not_make_a_game_that_was_played()
    {
        var (code, judgeCode, _) = await Playing();
        await Judge(Phone(judgeCode), code, new(JudgeAction.DeadHand, 0, 1));
        var result = (await Do(new(OrganizerAction.FinishRound, On: true))).Tournament.Current!.Tables[0].Result!;
        Assert.False(result.Played);
        Assert.All(result.Points, p => Assert.Equal(0, p));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_warning_costs_nothing_and_is_kept_on_record(bool ownRules)
    {
        var (code, judgeCode, seats) = await Playing(ownRules ? American() : null);
        var judge = Phone(judgeCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Judge(seats[0], code, new(JudgeAction.Warn, 0, 1))).StatusCode);
        foreach (var note in new[] { "Slow play", null, "By mistake" })
            Assert.Equal(HttpStatusCode.NoContent, (await Judge(judge, code, new(JudgeAction.Warn, 0, 1, Note: note))).StatusCode);
        var s = await Table(seats[1], code);
        Assert.All(s.Scores, score => Assert.Equal(s.Settings.StartingScore, score));
        Assert.Equal(HttpStatusCode.NoContent, (await Judge(judge, code, new(JudgeAction.CancelPenalty, 0, Given: s.Adjustments[2].At))).StatusCode);

        // Scores entered and taken back leave them be.
        if (ownRules)
        {
            await Judge(judge, code, new(JudgeAction.SetScores, 0, Scores: [1, 2, 3, 4]));
            await Judge(judge, code, new(JudgeAction.Undo, 0));
        }
        var live = (await View(judge, code, live: true)).Live![0];
        Assert.Equal(["Slow play", null], live.Penalties!.Select(p => p.Note));
        Assert.All(live.Penalties!, p => Assert.Equal((PenaltyKind.Warning, 0), (p.Kind, p.Points)));
        if (ownRules) return;

        var done = (await Do(new(OrganizerAction.FinishRound, On: true))).Tournament;
        Assert.False(done.Current!.Tables[0].Result!.Played);
        Assert.Equal(2, done.PenaltyRecord([]).Count);
    }
}
