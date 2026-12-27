using System.Text.Json;
using MahjongSessionKeeper.Domain.Rules;
using MahjongSessionKeeper.Domain.Rules.Japanese;
using MahjongSessionKeeper.Domain.Rules.Japanese.Scoring;
using MahjongSessionKeeper.Domain.Rules.ZungJung.Scoring;
using MahjongSessionKeeper.Domain.Sessions;
using MahjongSessionKeeper.Domain.Tiles;
using MahjongSessionKeeper.Domain.Tournaments;

namespace MahjongSessionKeeper.Domain.Tests;

/// <summary>Riichi with three players (sanma), with and without tsumo loss.</summary>
public class ThreePlayerRiichiTests
{
    private static readonly DateTimeOffset T0 = DateTimeOffset.UnixEpoch;
    private static readonly JapaneseSettings Loss = JapaneseSettings.DefaultFor(RiichiTable.ThreeTsumoLoss);
    private static readonly JapaneseSettings Split = JapaneseSettings.DefaultFor(RiichiTable.ThreeNorthSplit);
    private static readonly bool[] Nobody = [false, false, false];

    private static GameSession New(JapaneseSettings? settings = null) =>
        GameSession.StartSeated(Guid.NewGuid(), settings ?? Loss, ["Ann", "Ben", "Cat"], T0);

    private static GameSession Win(GameSession s, int winner, int? discarder, int han = 5, int fu = 30, PaoLiability? pao = null) =>
        s.RecordRiichiWin(winner, discarder, pao is null ? new RiichiValue(han, fu) : new RiichiValue(0, 0, 1), ["Riichi"], T0, pao: pao);

    private static GameSession RoundTrip(GameSession s) =>
        JsonSerializer.Deserialize<SessionSnapshot>(JsonSerializer.Serialize(SessionSnapshot.From(s), SessionSnapshot.JsonOptions), SessionSnapshot.JsonOptions)!.ToSession();

    // What the other non-dealer and the dealer pay a non-dealer: majasco.jp/blog-sanma-score-table.html.
    [Theory]
    [InlineData(1, 30, 500, 700)]
    [InlineData(1, 40, 600, 900)]
    [InlineData(1, 50, 600, 1000)]
    [InlineData(1, 60, 800, 1300)]
    [InlineData(2, 40, 1100, 1700)]
    [InlineData(2, 50, 1200, 2000)]
    [InlineData(2, 60, 1500, 2500)]
    [InlineData(3, 40, 2000, 3300)]
    [InlineData(3, 50, 2400, 4000)]
    [InlineData(3, 60, 3000, 4900)]
    [InlineData(5, 30, 3000, 5000)]
    [InlineData(6, 30, 4500, 7500)]
    [InlineData(8, 30, 6000, 10000)]
    [InlineData(11, 30, 9000, 15000)]
    [InlineData(13, 30, 12000, 20000)]
    public void Without_tsumo_loss_the_two_split_Norths_share(int han, int fu, int child, int dealer)
    {
        var b = RiichiPoints.BasePoints(new RiichiValue(han, fu), Split);
        Assert.Equal([-dealer, child + dealer, -child], RiichiPoints.HandPayments(b, 1, null, 0, Split));
    }

    [Fact]
    public void With_tsumo_loss_nobody_pays_Norths_share()
    {
        Assert.Equal([-4000, 6000, -2000], RiichiPoints.HandPayments(2000, 1, null, 0, Loss));
        Assert.Equal([8000, -4000, -4000], RiichiPoints.HandPayments(2000, 0, null, 0, Loss));
        Assert.Equal([12000, -6000, -6000], RiichiPoints.HandPayments(2000, 0, null, 0, Split));
        // A ron is the same in both, and as with four players.
        foreach (var rules in new[] { Loss, Split })
            Assert.Equal([0, 8000, -8000], RiichiPoints.HandPayments(2000, 1, 2, 0, rules));
    }

    [Fact]
    public void Honba_follows_the_table()
    {
        var s = Win(New(Loss with { HonbaRon = 200 }), 0, 1); // the dealer keeps the deal: honba 1
        Assert.Equal([47000, 23000, 35000], s.Scores.ToArray());
        Assert.Equal([47000, 14800, 43200], Win(s, 2, 1).Scores.ToArray());
        Assert.Equal([42900, 20900, 41200], Win(s, 2, null).Scores.ToArray());
        Assert.Equal([0, -200, 200], Win(s, 2, 1).LastHandParts.Honba.ToArray());
    }

    [Fact]
    public void The_deal_goes_round_three_and_South_follows_East()
    {
        var s = New();
        for (var hand = 0; hand < 3; hand++)
        {
            Assert.Equal(Wind.East, s.Position.RoundWind);
            Assert.Equal(hand, s.Position.Dealer);
            Assert.Equal(Wind.East, s.SeatWind(hand));
            Assert.Equal(Wind.South, s.SeatWind((hand + 1) % 3));
            Assert.Equal(Wind.West, s.SeatWind((hand + 2) % 3));
            s = s.RecordRiichiDraw(Nobody, abortive: false, T0);
        }
        Assert.Equal(new HandPosition(1, 0, Honba: 3, Players: 3), s.Position);
        Assert.Equal(Wind.South, s.Position.RoundWind);
        for (var hand = 0; hand < 3; hand++) s = s.RecordRiichiDraw(Nobody, abortive: false, T0);
        Assert.Equal(Wind.West, s.Position.RoundWind); // nobody has 40,000: they may play on into West, never North
        Assert.Equal(!Loss.PlayOnUntilReturnScore, s.IsOver);
    }

    [Theory]
    [InlineData(2000, 1, 2000, -1000)]
    [InlineData(2000, 2, 1000, -2000)]
    [InlineData(3000, 1, 3000, -1500)]
    [InlineData(3000, 2, 1500, -3000)]
    public void Not_ready_players_pay_the_total_that_was_set(int total, int ready, int each, int pays)
    {
        bool[] tenpai = [true, ready == 2, false];
        var s = New(Loss with { NotenPayment = total }).RecordRiichiDraw(tenpai, abortive: false, T0);
        Assert.Equal([each, ready == 2 ? each : pays, pays], s.LastHandDeltas.ToArray());
        Assert.Equal([0, 0, 0], New().RecordRiichiDraw([true, true, true], false, T0).LastHandDeltas.ToArray());
    }

    [Fact]
    public void Nagashi_mangan_is_paid_like_a_mangan_tsumo()
    {
        bool[] nagashi = [false, true, false];
        Assert.Equal([-4000, 6000, -2000], New(Loss with { NagashiMangan = true, NagashiAsWin = false }).RecordRiichiDraw(Nobody, false, T0, nagashi).LastHandDeltas.ToArray());
        Assert.Equal([-5000, 8000, -3000], New(Split with { NagashiMangan = true, NagashiAsWin = false }).RecordRiichiDraw(Nobody, false, T0, nagashi).LastHandDeltas.ToArray());
    }

    [Fact]
    public void Whoever_is_liable_pays_the_whole_tsumo()
    {
        var rules = Loss with { Pao = PaoRule.FedYakuman };
        Assert.Equal([0, 24000, -24000], Win(New(rules), 1, null, pao: new(2, 1)).LastHandDeltas.ToArray());
        Assert.Equal([0, 32000, -32000], Win(New(rules with { Table = RiichiTable.ThreeNorthSplit }), 1, null, pao: new(2, 1)).LastHandDeltas.ToArray());
        Assert.Equal([-16000, 32000, -16000], Win(New(rules), 1, 0, pao: new(2, 1)).LastHandDeltas.ToArray());
    }

    [Fact]
    public void Final_points_have_no_uma_for_second_place()
    {
        var s = New(Loss with { Length = new RoundLimit(1), PlayOnUntilReturnScore = false });
        s = Win(s, 1, 0); s = Win(s, 2, 1, han: 3); s = Win(s, 1, 0, han: 2);
        Assert.True(s.IsOver);
        var scores = s.Scores.ToArray();
        var final = s.FinalPoints!.Value;
        Assert.Equal(0, final.Sum());
        var order = Enumerable.Range(0, 3).OrderByDescending(i => scores[i]).ToArray();
        Assert.Equal((scores[order[0]] - 40_000) / 100 + 200 + 150, final[order[0]]); // uma 20, oka 15
        Assert.Equal((scores[order[1]] - 40_000) / 100, final[order[1]]);
        Assert.Equal((scores[order[2]] - 40_000) / 100 - 200, final[order[2]]);
    }

    [Theory]
    [InlineData(RiichiTable.ThreeTsumoLoss)]
    [InlineData(RiichiTable.ThreeNorthSplit)]
    public void Random_games_add_up_and_survive_saving(RiichiTable table)
    {
        var random = new Random(7);
        for (var game = 0; game < 200; game++)
        {
            var rules = JapaneseSettings.DefaultFor(table) with { MultipleRon = MultipleRon.AllWin, AllowNegativeScores = true, LeftoverSticksToFirst = true, HonbaRon = 600, HonbaTsumo = 300, NotenPayment = 3000 };
            var s = New(rules);
            for (var hand = 0; hand < 12 && !s.IsOver; hand++)
            {
                for (var seat = 0; seat < 3; seat++)
                    if (random.Next(3) == 0 && s.CanAffordRiichi(seat)) s = s.ToggleRiichi(seat);
                if (random.Next(3) == 0) { s = s.RecordRiichiDraw([.. Enumerable.Range(0, 3).Select(_ => random.Next(2) == 0)], false, T0); continue; }
                var winner = random.Next(3);
                int? discarder = random.Next(2) == 0 ? null : (winner + random.Next(1, 3)) % 3;
                var value = new RiichiValue(random.Next(1, 14), 30);
                var preview = DeltaParts.OfWin(RiichiPoints.BasePoints(value, rules), winner, discarder, s.Position, s.PendingRiichi, rules);
                s = s.RecordRiichiWin(winner, discarder, value, [], T0);
                Assert.Equal(s.Hands[^1].Deltas.ToArray(), preview.Total);
                Assert.Equal(preview.Honba.ToArray(), s.LastHandParts.Honba.ToArray());
            }
            Assert.Equal(105_000, s.Scores.Sum() + (s.IsOver ? 0 : 1000 * s.Pot));
            var back = RoundTrip(s);
            Assert.Equal(s.Settings, back.Settings);
            Assert.Equal(s.Scores.ToArray(), back.Scores.ToArray());
            Assert.Equal(s.Position, back.Position);
        }
    }

    [Fact]
    public void Both_others_may_win_on_one_discard_but_never_three()
    {
        var s = Win(New(Loss with { MultipleRon = MultipleRon.AllWin, TripleRonDraw = true, AbortiveDraws = true }).ToggleRiichi(0), 1, 0);
        s = s.RecordRiichiWin(2, 0, new RiichiValue(3, 30), ["Riichi"], T0, sameDiscard: true);
        Assert.Equal(105_000, s.Scores.Sum());
        Assert.Null(s.ThirdRonWinner);
        Assert.Equal(new HandPosition(0, 1, Players: 3), s.Position);
    }

    [Fact]
    public void A_table_takes_as_many_names_as_it_has_players()
    {
        Assert.Throws<ArgumentException>(() => GameSession.Start(Loss, ["Ann", "Ben", "Cat", "Dan"], new Random(1), T0));
        Assert.Throws<ArgumentException>(() => GameSession.Start(JapaneseSettings.Default, ["Ann", "Ben", "Cat"], new Random(1), T0));
        Assert.Equal(3, GameSession.Start(Split, ["Ann", "Ben", "Cat"], new Random(1), T0).PlayerCount);
    }

    [Fact]
    public void A_saved_game_with_the_wrong_number_of_players_is_refused()
    {
        var saved = SessionSnapshot.From(Win(New(), 1, 0));
        Assert.Equal(3, saved.ToSession().PlayerCount);
        Assert.ThrowsAny<Exception>(() => (saved with { Players = ["Ann", "Ben", "Cat", "Dan"] }).ToSession());
        Assert.ThrowsAny<Exception>(() => (saved with { Settings = SettingsSnapshot.From(JapaneseSettings.Default) }).ToSession());
        Assert.ThrowsAny<Exception>(() => (SessionSnapshot.From(GameSession.Start(JapaneseSettings.Default, ["Ann", "Ben", "Cat", "Dan"], new Random(1), T0)) with { Settings = SettingsSnapshot.From(Loss) }).ToSession());
    }

    [Fact]
    public void A_four_player_game_is_saved_as_before()
    {
        var json = JsonSerializer.Serialize(SettingsSnapshot.From(JapaneseSettings.Default), SessionSnapshot.JsonOptions);
        Assert.DoesNotContain("table", json);
        Assert.DoesNotContain("honbaRon", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("notenPayment", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Tournaments_are_for_four()
    {
        Assert.Contains("Tournament games are for four players.", new TournamentRules { Game = SettingsSnapshot.From(Loss) }.Validate());
        Assert.DoesNotContain("Tournament games are for four players.", new TournamentRules { Game = SettingsSnapshot.From(JapaneseSettings.Default) }.Validate());
    }

    private static RiichiHand Hand(string tiles, string win, int norths = 0, string dora = "", Meld[]? melds = null, RiichiBonus bonus = RiichiBonus.None) =>
        new(Tile.ParseMany(tiles), melds ?? [], Tile.Parse(win), true, Wind.South, Wind.East, melds is null ? RiichiCall.Riichi : RiichiCall.None, bonus, dora == "" ? [] : Tile.ParseMany(dora),
            ThreePlayers: true, NorthDora: norths);

    [Fact]
    public void Norths_set_aside_are_dora()
    {
        int Han(int norths, string dora) => RiichiScorer.Score(Hand("456p678p234s678s55p", "8s", norths, dora), Loss).Value.Han;
        var none = Han(0, "");
        Assert.Equal(none + 2, Han(2, ""));
        Assert.Equal(none + 4, Han(2, "3z")); // West as indicator makes each North a dora once more
        Assert.Contains(RiichiScorer.Score(Hand("456p678p234s678s55p", "8s", 1), Loss).Yaku, y => y.Name == RiichiYaku.NorthDora);
    }

    [Fact]
    public void The_1_Characters_points_to_the_9()
    {
        Assert.Equal(Tile.Parse("9m"), RiichiHand.DoraFrom(Tile.Parse("1m"), threePlayers: true));
        Assert.Equal(Tile.Parse("1m"), RiichiHand.DoraFrom(Tile.Parse("9m"), threePlayers: true));
        Assert.Equal(Tile.Parse("2m"), RiichiHand.DoraFrom(Tile.Parse("1m")));
    }

    [Fact]
    public void Hands_that_three_players_cannot_have_are_refused()
    {
        Assert.Empty(Hand("456p678p234s678s55p", "8s").Validate());
        Assert.NotEmpty(Hand("456p678p234m678s55p", "8s").Validate());
        Assert.NotEmpty(Hand("456p678p234s678s55p", "8s", dora: "5m").Validate());
        Assert.NotEmpty(Hand("456p678p678s55p", "8s", melds: [Meld.Chow(Tile.Parse("2s"))]).Validate());
        Assert.NotEmpty(Hand("456p678p444z678s55p", "8s", 2).Validate());
        Assert.Empty(Hand("456p678p444z678s55p", "8s", 1).Validate());
        Assert.NotEmpty(Hand("456p678p234s678s55p", "8s", 5).Validate());
        // The replacement tile after setting a North aside counts as rinshan.
        Assert.NotEmpty(Hand("456p678p234s678s55p", "8s", 0, bonus: RiichiBonus.AfterKong).Validate());
        Assert.Empty(Hand("456p678p234s678s55p", "8s", 1, bonus: RiichiBonus.AfterKong).Validate());
    }
}
