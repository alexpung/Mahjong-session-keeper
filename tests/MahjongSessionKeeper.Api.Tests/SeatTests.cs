using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MahjongSessionKeeper.Api.Sessions;
using MahjongSessionKeeper.Domain.Rules.Japanese;
using MahjongSessionKeeper.Domain.Rules.ZungJung;
using MahjongSessionKeeper.Domain.Sessions;

namespace MahjongSessionKeeper.Api.Tests;

/// <summary>Players claim their seat on the guest page and declare riichi from their own phone, and only for their seat.</summary>
public sealed class SeatTests : IDisposable
{
    private readonly ApiFactory factory = new();

    public void Dispose() => factory.Dispose();

    private static GameSession Riichi() =>
        GameSession.Start(JapaneseSettings.Default, ["Ann", "Ben", "Cai", "Dee"], new Random(1), DateTimeOffset.UtcNow);

    private async Task<(GameSession Session, string Code, HttpClient Keeper)> Shared(GameSession session)
    {
        var keeper = factory.Keeper();
        var saved = await keeper.PutAsJsonAsync($"/api/sessions/{session.Id}", SessionSnapshot.From(session), SessionSnapshot.JsonOptions);
        saved.EnsureSuccessStatusCode();
        var code = (await saved.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("shareCode").GetString()!;
        return (session, code, keeper);
    }

    private HttpClient Guest()
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add(TableSeats.Header, KeeperKeys.New());
        return client;
    }

    private static Task<HttpResponseMessage> Claim(HttpClient guest, string code, int? seat) =>
        guest.PutAsJsonAsync($"/api/watch/{code}/seat", new SeatClaim(seat));

    private static async Task<JsonElement> Watch(HttpClient guest, string code) =>
        await guest.GetFromJsonAsync<JsonElement>($"/api/watch/{code}");

    [Fact]
    public async Task A_three_player_table_has_three_seats()
    {
        var (_, code, _) = await Shared(GameSession.Start(JapaneseSettings.DefaultFor(RiichiTable.ThreeNorthSplit), ["Ann", "Ben", "Cai"], new Random(1), DateTimeOffset.UtcNow));
        var guest = Guest();
        Assert.Equal(HttpStatusCode.BadRequest, (await Claim(guest, code, 3)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Claim(guest, code, 2)).StatusCode);
        Assert.Equal([false, false, true], (await Watch(guest, code)).GetProperty("taken").EnumerateArray().Select(e => e.GetBoolean()));
    }

    [Fact]
    public async Task A_seat_can_be_claimed_by_one_phone_only()
    {
        var (_, code, _) = await Shared(Riichi());
        var ann = Guest();
        var ben = Guest();

        Assert.Equal(HttpStatusCode.OK, (await Claim(ann, code, 0)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Claim(ben, code, 0)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Claim(ben, code, 1)).StatusCode);

        var seen = await Watch(ann, code);
        Assert.Equal(0, seen.GetProperty("mySeat").GetInt32());
        Assert.Equal([true, true, false, false], seen.GetProperty("taken").EnumerateArray().Select(e => e.GetBoolean()));

        // Moving to another seat lets the first one go.
        Assert.Equal(HttpStatusCode.OK, (await Claim(ann, code, 2)).StatusCode);
        Assert.Equal([false, true, true, false], (await Watch(ann, code)).GetProperty("taken").EnumerateArray().Select(e => e.GetBoolean()));
    }

    [Fact]
    public async Task Riichi_needs_a_claimed_seat_and_is_only_for_it()
    {
        var (session, code, keeper) = await Shared(Riichi());
        var ann = Guest();
        var nobody = Guest();
        var bare = factory.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await bare.PostAsync($"/api/watch/{code}/riichi", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await nobody.PostAsync($"/api/watch/{code}/riichi", null)).StatusCode);

        await Claim(ann, code, 2);
        Assert.Equal(HttpStatusCode.OK, (await ann.PostAsync($"/api/watch/{code}/riichi", null)).StatusCode);
        Assert.True((await Watch(ann, code)).GetProperty("riichiSent").GetBoolean());

        var table = await keeper.GetFromJsonAsync<TableState>($"/api/sessions/{session.Id}/table", SessionSnapshot.JsonOptions);
        var call = Assert.Single(table!.Calls);
        Assert.Equal(2, call.Seat);
        Assert.Equal(0, call.Hand);

        // The keeper records it: the call is done with.
        var after = session.ToggleRiichi(2);
        (await keeper.PutAsJsonAsync($"/api/sessions/{session.Id}", SessionSnapshot.From(after), SessionSnapshot.JsonOptions)).EnsureSuccessStatusCode();
        table = await keeper.GetFromJsonAsync<TableState>($"/api/sessions/{session.Id}/table", SessionSnapshot.JsonOptions);
        Assert.Empty(table!.Calls);
    }

    [Fact]
    public async Task The_keeper_can_free_a_seat_and_a_new_code_frees_them_all()
    {
        var (session, code, keeper) = await Shared(Riichi());
        var ann = Guest();
        await Claim(ann, code, 1);

        Assert.Equal(HttpStatusCode.NoContent, (await keeper.DeleteAsync($"/api/sessions/{session.Id}/seats/1")).StatusCode);
        Assert.Equal(JsonValueKind.Null, (await Watch(ann, code)).GetProperty("mySeat").ValueKind);

        await Claim(ann, code, 1);
        var other = factory.Keeper();
        Assert.Equal(HttpStatusCode.NotFound, (await other.DeleteAsync($"/api/sessions/{session.Id}/seats/1")).StatusCode);

        var renewed = await keeper.PostAsync($"/api/sessions/{session.Id}/share-code", null);
        var newCode = (await renewed.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("shareCode").GetString()!;
        Assert.All((await Watch(ann, newCode)).GetProperty("taken").EnumerateArray(), e => Assert.False(e.GetBoolean()));
    }

    [Fact]
    public async Task No_riichi_under_other_rules()
    {
        var zj = GameSession.Start(ZungJungSettings.Default, ["Ann", "Ben", "Cai", "Dee"], new Random(1), DateTimeOffset.UtcNow);
        var (_, code, _) = await Shared(zj);
        var ann = Guest();
        await Claim(ann, code, 0);
        Assert.Equal(HttpStatusCode.Conflict, (await ann.PostAsync($"/api/watch/{code}/riichi", null)).StatusCode);
    }

    private static Task<HttpResponseMessage> Win(HttpClient guest, string code, int hand, WinDeclaration win) =>
        guest.PostAsJsonAsync($"/api/watch/{code}/win", new WinCall(hand, win), SessionSnapshot.JsonOptions);

    private static Task<HttpResponseMessage> Tenpai(HttpClient guest, string code, int hand, bool ready) =>
        guest.PostAsJsonAsync($"/api/watch/{code}/tenpai", new TenpaiCall(hand, ready));

    private static async Task Save(HttpClient keeper, GameSession session) =>
        (await keeper.PutAsJsonAsync($"/api/sessions/{session.Id}", SessionSnapshot.From(session), SessionSnapshot.JsonOptions)).EnsureSuccessStatusCode();

    private static async Task<IReadOnlyList<TableCall>> Calls(HttpClient keeper, GameSession session) =>
        (await keeper.GetFromJsonAsync<TableState>($"/api/sessions/{session.Id}/table", SessionSnapshot.JsonOptions))!.Calls;

    private static readonly WinDeclaration Ron = new() { Discarder = 0, Han = 2, Fu = 30 };

    [Fact]
    public async Task A_win_needs_the_setting_and_a_claimed_seat()
    {
        var (session, code, keeper) = await Shared(Riichi());
        var ben = Guest();
        Assert.Equal(HttpStatusCode.Forbidden, (await Win(ben, code, 0, Ron)).StatusCode);
        await Claim(ben, code, 1);
        Assert.Equal(HttpStatusCode.Conflict, (await Win(ben, code, 0, Ron)).StatusCode);

        session = session.LetPlayersDeclare(true);
        await Save(keeper, session);
        Assert.Equal(HttpStatusCode.OK, (await Win(ben, code, 0, Ron)).StatusCode);
        Assert.True((await Watch(ben, code)).GetProperty("winSent").GetBoolean());
        var call = Assert.Single(await Calls(keeper, session));
        Assert.Equal((TableCallKind.Win, 1, 0), (call.Kind, call.Seat, call.Hand));

        await Save(keeper, call.Win!.ApplyTo(session, call.Seat, call.Hand, DateTimeOffset.UtcNow));
        Assert.Empty(await Calls(keeper, session));
        Assert.False((await Watch(ben, code)).GetProperty("winSent").GetBoolean());
    }

    [Fact]
    public async Task A_bad_or_late_win_is_refused_and_a_waiting_one_can_be_taken_back()
    {
        var (session, code, keeper) = await Shared(Riichi().LetPlayersDeclare(true));
        var ben = Guest();
        await Claim(ben, code, 1);
        Assert.Equal(HttpStatusCode.BadRequest, (await Win(ben, code, 0, Ron with { Discarder = 1 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Win(ben, code, 0, Ron with { Patterns = [new string('x', 500)] })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await ben.PostAsJsonAsync($"/api/watch/{code}/win", new { hand = 0 })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Win(ben, code, 5, Ron)).StatusCode);

        await Win(ben, code, 0, Ron);
        Assert.Equal(HttpStatusCode.NoContent, (await ben.DeleteAsync($"/api/watch/{code}/win")).StatusCode);
        Assert.Empty(await Calls(keeper, session));
    }

    [Fact]
    public async Task A_second_ron_waits_through_the_first_being_recorded()
    {
        var (session, code, keeper) = await Shared((GameSession.Start(JapaneseSettings.Default with { MultipleRon = MultipleRon.AllWin },
            ["Ann", "Ben", "Cai", "Dee"], new Random(1), DateTimeOffset.UtcNow)).LetPlayersDeclare(true));
        var ben = Guest();
        var cai = Guest();
        await Claim(ben, code, 1);
        await Claim(cai, code, 2);
        await Win(ben, code, 0, Ron);
        await Win(cai, code, 0, Ron);
        await Save(keeper, Ron.ApplyTo(session, 1, 0, DateTimeOffset.UtcNow));
        Assert.Equal(2, Assert.Single(await Calls(keeper, session)).Seat);
        Assert.DoesNotContain("Parameter", await (await Win(ben, code, 0, Ron)).Content.ReadAsStringAsync()); // sent again
    }

    [Fact]
    public async Task A_win_that_clashes_with_the_recorded_one_stops_waiting()
    {
        var (session, code, keeper) = await Shared(Riichi().LetPlayersDeclare(true));
        var cai = Guest();
        await Claim(cai, code, 2);
        await Win(cai, code, 0, Ron with { Discarder = 3 });
        await Save(keeper, Ron.ApplyTo(session, 1, 0, DateTimeOffset.UtcNow));
        Assert.Empty(await Calls(keeper, session));
    }

    [Fact]
    public async Task Everyone_can_answer_at_once_when_a_draw_is_called()
    {
        var (session, code, keeper) = await Shared(Riichi().LetPlayersDeclare(true));
        var guests = Enumerable.Range(0, 4).Select(_ => Guest()).ToArray();
        for (var i = 0; i < 4; i++) await Claim(guests[i], code, i);
        Assert.Equal(HttpStatusCode.Conflict, (await Tenpai(guests[0], code, 0, true)).StatusCode); // no draw yet

        await Save(keeper, session.CallDraw(true));
        var answers = await Task.WhenAll(guests.Select((g, i) => Tenpai(g, code, 0, i % 2 == 0)));
        Assert.All(answers, a => Assert.Equal(HttpStatusCode.OK, a.StatusCode));
        Assert.Equal([true, false, true, false], (await Calls(keeper, session)).OrderBy(c => c.Seat).Select(c => c.Ready));

        // Changed their mind; only they see their own answer.
        await Tenpai(guests[1], code, 0, true);
        Assert.True((await Watch(guests[1], code)).GetProperty("tenpaiSent").GetBoolean());
        Assert.Equal(JsonValueKind.Null, (await Watch(Guest(), code)).GetProperty("tenpaiSent").ValueKind);

        await Save(keeper, session); // the keeper cancels the draw
        Assert.Empty(await Calls(keeper, session));
    }
}
