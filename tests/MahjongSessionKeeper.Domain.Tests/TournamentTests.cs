using System.Text.Json;
using MahjongSessionKeeper.Domain.Rules;
using MahjongSessionKeeper.Domain.Rules.Custom;
using MahjongSessionKeeper.Domain.Rules.Japanese;
using MahjongSessionKeeper.Domain.Rules.ZungJung;
using MahjongSessionKeeper.Domain.Sessions;
using MahjongSessionKeeper.Domain.Tournaments;

namespace MahjongSessionKeeper.Domain.Tests;

public sealed class TournamentTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 22, 10, 0, 0, TimeSpan.Zero);
    private int codes;

    private string Code() => $"CODE{++codes:0000}";

    private static TournamentRules Rules(TournamentFormat format) => new() { Game = SettingsSnapshot.From(JapaneseSettings.Default), Format = format };

    private Tournament Make(int players, TournamentRules rules, int seed = 1) =>
        Tournament.Create("Open", rules, EntryMode.NameList, new Random(seed)).AddPlayers([.. Enumerable.Range(1, players).Select(i => $"P{i}")], Code);

    /// <summary>Plays the round: at each table the player with the lower id does better, also in a tie at the cut.</summary>
    private static Tournament Play(Tournament t, Func<int, int>? strength = null)
    {
        strength ??= id => -id;
        var results = t.Current!.Tables.ToDictionary(x => x.Number, x =>
        {
            var order = x.Seats.OrderByDescending(strength).ToList();
            int[] scores = [40000, 30000, 20000, 10000], points = [500, 100, -200, -400];
            return new TableResult([.. x.Seats.Select(p => scores[order.IndexOf(p)])], [.. x.Seats.Select(p => points[order.IndexOf(p)])], [.. x.Seats.Select(p => order.IndexOf(p) + 1)]);
        });
        return LowestIds(t.StartRound(T0).FinishRound(results, T0.AddHours(1)));
    }

    private static Tournament LowestIds(Tournament t) => t.OpenTie is { } tie ? t.DecideTie([.. tie.Players.Order().Take(tie.Places)]) : t;

    private static Tournament Finish(Tournament t, params int[][] scores) => t.StartRound(T0).FinishRound(
        t.Current!.Tables.Select((x, i) => (x.Number, Result: new TableResult(scores[i], [.. scores[i].Select(s => s * 10)], [1, 2, 3, 4]))).ToDictionary(x => x.Number, x => x.Result), T0.AddHours(1));

    private static readonly TournamentRules ByPlace = Rules(TournamentFormat.RoundRobin) with
    {
        Game = new() { Ruleset = RulesetKind.Custom, Rounds = 1, CustomName = "MCR" }, PlacePoints = [40, 20, 10, 0],
    };

    [Fact]
    public void Place_points_rank_the_players_and_the_score_breaks_ties()
    {
        var t = Make(8, ByPlace).PairNextRound(new Random(1), Code);
        t = Finish(t, [100, 50, 20, -170], [300, 0, -100, -200]);
        var rows = t.Standings();
        var (one, two) = (t.Current!.Tables[0].Seats, t.Current.Tables[1].Seats);
        Assert.Equal([two[0], one[0], one[1], two[1], one[2], two[2], one[3], two[3]], rows.Select(r => r.Player));
        Assert.Equal([40, 40, 20, 20, 10, 10, 0, 0], rows.Select(r => r.Total));
        Assert.Equal([3000, 1000, 500, 0, 200, -1000, -1700, -2000], rows.Select(r => r.Score));
        Assert.Equal([1, 2, 3, 4, 5, 6, 7, 8], rows.Select(r => r.Rank));
    }

    [Theory]
    [InlineData(new[] { 50, 50, 10, 0 }, new[] { 30, 30, 10, 0 })]
    [InlineData(new[] { 10, 50, 10, 10 }, new[] { 10, 40, 10, 10 })]
    [InlineData(new[] { 0, 9, 9, 9 }, new[] { 0, 23, 23, 23 })]
    [InlineData(new[] { 7, 7, 7, 7 }, new[] { 18, 18, 18, 18 })]
    public void Players_level_at_a_table_share_the_place_points(int[] scores, int[] points)
    {
        var t = Finish(Make(4, ByPlace).PairNextRound(new Random(1), Code), scores);
        Assert.Equal(points, Enumerable.Range(0, 4).Select(seat => t.PointsOf(t.Current!.Tables[0].Result!, seat)));
    }

    [Fact]
    public void Riichi_players_level_at_a_table_share_place_points_only_if_they_share_the_uma()
    {
        foreach (var split in new[] { true, false })
        {
            var rules = Rules(TournamentFormat.RoundRobin) with { Game = SettingsSnapshot.From(JapaneseSettings.Default with { SplitTies = split }), PlacePoints = [40, 20, 10, 0] };
            var t = Finish(Make(4, rules).PairNextRound(new Random(1), Code), [30000, 30000, 25000, 15000]);
            Assert.Equal(split ? 30 : 40, t.PointsOf(t.Current!.Tables[0].Result!, 0));
        }
    }

    [Fact]
    public void A_table_that_never_played_gets_no_place_points_and_a_penalty_leaves_them_alone()
    {
        var names = new[] { "A", "B", "C", "D" };
        var game = GameSession.StartSeated(Guid.NewGuid(), ZungJungSettings.Default, names, T0);
        var t = Make(4, ByPlace with { Game = SettingsSnapshot.From(ZungJungSettings.Default) }).PairNextRound(new Random(1), Code);
        Assert.Equal(0, t.PointsOf(TableResult.Of(game), 0));
        var fined = TableResult.Of(game.RecordWin(0, true, null, 10, ["x"], T0).ApplyAdjustment(0, AdjustmentPayment.DeductAtEnd, 500, null, AdjustmentReason.Conduct, null, T0));
        Assert.Equal([40, 10, 10, 10], Enumerable.Range(0, 4).Select(seat => t.PointsOf(fined, seat)));
        t = t.StartRound(T0).FinishRound(new Dictionary<int, TableResult> { [1] = fined }, T0);
        Assert.Equal((40, 300 - 5000), (t.Standings()[0].Total, t.Standings()[0].Score));
    }

    [Fact]
    public void Place_points_must_be_four_and_never_more_for_a_lower_place()
    {
        Assert.Empty(ByPlace.Validate());
        Assert.Empty((ByPlace with { PlacePoints = [30, 10, -10, -30] }).Validate());
        foreach (var wrong in new int[][] { [], [40, 20, 10], [40, 20, 30, 0], [10010, 0, 0, 0], [int.MaxValue, 0, 0, 0] })
            Assert.Single((ByPlace with { PlacePoints = wrong }).Validate());
    }

    private static TournamentRules Carrying(TournamentRules rules, params CarryOver[] carryOvers) => rules with { Schedule = new() { CarryOvers = carryOvers } };

    [Fact]
    public void Part_of_the_points_carries_over_once_the_next_round_is_paired()
    {
        var t = Make(4, Carrying(Rules(TournamentFormat.RoundRobin) with { Rounds = 3 }, new CarryOver(50, 1), new CarryOver(10, 2)));
        t = Play(t.PairNextRound(new Random(1), Code));
        Assert.Equal([500, 100, -200, -400], t.Standings().Select(r => r.Total));
        Assert.Equal(50, t.CarryingOver);
        t = t.PairNextRound(new Random(1), Code);
        Assert.Null(t.CarryingOver);
        Assert.Equal([250, 50, -100, -200], t.Standings().Select(r => r.Total));
        Assert.Equal([500, 100, -200, -400], t.Unpair().Standings().Select(r => r.Total));
        t = Play(t);
        Assert.Equal([750, 150, -300, -600], t.Standings().Select(r => r.Total));
        t = Play(t.PairNextRound(new Random(1), Code));
        Assert.Equal([575, 115, -230, -460], t.Standings().Select(r => r.Total));
        Assert.Equal([250, 75], t.Standings()[0].Carried!);
        Assert.Equal([500, 500, 500], t.Standings()[0].Points);
    }

    [Fact]
    public void Carrying_over_after_the_round_robin_follows_its_length_and_leaves_the_cut_alone()
    {
        var t = Make(8, Carrying(Rules(TournamentFormat.RoundRobinThenElimination) with { Rounds = 3, Qualifiers = 4 }, new CarryOver(0))).ChangeRounds(1);
        t = Play(t.PairNextRound(new Random(1), Code));
        var through = t.In.Select(p => p.Id).ToList();
        Assert.Equal(4, through.Count);
        Assert.Equal(through.Order(), t.Standings().Take(4).Select(r => r.Player).Order());
        t = t.PairNextRound(new Random(1), Code);
        Assert.All(t.Standings(), r => Assert.Equal(0, r.Total));
        t = Play(t);
        Assert.Equal(500, t.Standings()[0].Total);
    }

    [Fact]
    public void Place_points_and_the_score_both_carry_over_rounded_as_they_are_shown()
    {
        var t = Finish(Make(4, Carrying(ByPlace with { PlacePoints = [45, 20, 10, 0] }, new CarryOver(50, 1))).PairNextRound(new Random(1), Code), [25, 5, -5, -25]);
        var rows = t.PairNextRound(new Random(1), Code).Standings();
        Assert.Equal([23, 10, 5, 0], rows.Select(r => r.Total)); // 2.25 is shown as 2.3
        Assert.Equal([130, 30, -30, -130], rows.Select(r => r.Score)); // whole points
    }

    [Fact]
    public void Carry_overs_are_checked()
    {
        var rules = Rules(TournamentFormat.RoundRobinThenElimination);
        Assert.Empty(Carrying(rules, new(0), new(100, 1)).Validate());
        foreach (var wrong in new CarryOver[][] { [new(101)], [new(-1)], [new(50, 0)], [null!], [new(50), new(25, rules.Rounds)], [new(50, 2), new(25, 2)] })
            Assert.Single(Carrying(rules, wrong).Validate());
        Assert.Single((rules with { Schedule = new() { CarryOvers = null! } }).Validate());
        // Nothing comes after the last round of a round robin.
        Assert.Empty(Carrying(rules with { Format = TournamentFormat.RoundRobin }, new(50), new(50, 4)).CarryOvers);
    }

    [Fact]
    public void Carry_overs_come_back_from_storage()
    {
        var rules = Carrying(Rules(TournamentFormat.RoundRobinThenElimination), new CarryOver(50), new CarryOver(25, 6));
        var json = JsonSerializer.Serialize(rules, JsonSerializerOptions.Web);
        Assert.Equal([(4, 50), (6, 25)], JsonSerializer.Deserialize<TournamentRules>(json, JsonSerializerOptions.Web)!.CarryOvers);
        // Saved before there were any.
        Assert.Empty(JsonSerializer.Deserialize<TournamentRules>("""{"schedule":{"gapMinutes":10}}""", JsonSerializerOptions.Web)!.CarryOvers);
    }

    private static void CheckRound(Tournament t)
    {
        var r = t.Current!;
        var all = r.Tables.SelectMany(x => x.Seats).Concat(r.Byes).ToList();
        Assert.All(r.Tables, x => Assert.Equal(4, x.Seats.Distinct().Count()));
        Assert.Equal(all.Count, all.Distinct().Count());
        Assert.Equal(t.In.Select(p => p.Id).Order(), all.Order());
        Assert.InRange(r.Byes.Count, 0, 3);
    }

    [Theory]
    [InlineData(16, 5)]
    [InlineData(20, 5)]
    [InlineData(28, 7)]
    [InlineData(44, 11)]
    public void Nobody_meets_twice_where_a_schedule_is_known(int players, int rounds)
    {
        var random = new Random(3);
        var t = Make(players, Rules(TournamentFormat.RoundRobin) with { Rounds = rounds });
        while (!t.IsOver)
        {
            t = t.PairNextRound(random, Code);
            CheckRound(t);
            t = Play(t);
        }
        Assert.Equal(rounds, t.Rounds.Count);
        Assert.Equal(1, t.Meetings().Values.Max());
    }

    [Theory]
    [InlineData(8, 7, 4)]
    [InlineData(7, 7, 3)]
    [InlineData(9, 4, 2)]
    [InlineData(12, 4, 2)]
    [InlineData(18, 4, 2)]
    [InlineData(32, 5, 2)]
    [InlineData(100, 6, 1)]
    public void Opponents_and_starting_winds_are_spread(int players, int rounds, int mostMeetings)
    {
        var random = new Random(5);
        var t = Make(players, Rules(TournamentFormat.RoundRobin) with { Rounds = rounds });
        while (!t.IsOver)
        {
            t = t.PairNextRound(random, Code);
            CheckRound(t);
            t = Play(t);
        }
        Assert.InRange(t.Meetings().Values.Max(), 1, mostMeetings);
        var byes = t.Players.Select(p => t.Rounds.Count(r => r.Byes.Contains(p.Id))).ToList();
        Assert.True(byes.Max() - byes.Min() <= 1);
        var seats = t.Players.SelectMany(p => Enumerable.Range(0, 4).Select(s => t.Rounds.Count(r => r.Tables.Any(x => x.Seats[s] == p.Id))));
        Assert.InRange(seats.Max(), 1, rounds / 4 + 2);
    }

    [Theory]
    [InlineData(5, 3, TournamentFormat.RoundRobin)]
    [InlineData(13, 3, TournamentFormat.RoundRobin)]
    [InlineData(14, 5, TournamentFormat.RoundRobin)]
    [InlineData(19, 1, TournamentFormat.RoundRobinThenElimination)]
    [InlineData(9, 3, TournamentFormat.Elimination)]
    [InlineData(22, 2, TournamentFormat.Elimination)]
    public void Replacement_players_fill_the_tables_and_are_not_ranked(int players, int substitutes, TournamentFormat format)
    {
        foreach (var rule in Enum.GetValues<EliminationRule>())
        {
            var random = new Random(4);
            var t = Make(players, Rules(format) with { Rounds = 4, Elimination = rule, Ranking = format == TournamentFormat.RoundRobin ? RankingRule.TotalScore : RankingRule.Elimination })
                .AddSubstitutes([.. Enumerable.Range(1, substitutes).Select(i => $"S{i}")], Code);
            var planned = t.Timetable(T0).Count(i => i.Break is null);
            var extra = t.Substitutes.Select(p => p.Id).ToHashSet();
            Assert.Equal(players, t.In.Count);
            while (!t.IsOver)
            {
                var needed = (4 - t.In.Count % 4) % 4;
                t = t.PairNextRound(random, Code);
                var round = t.Current!;
                Assert.Empty(round.Byes);
                Assert.Equal(t.In.Select(p => p.Id).Order(), round.Tables.SelectMany(x => x.Seats).Where(p => !extra.Contains(p)).Order());
                Assert.Equal(needed, round.Tables.Sum(x => x.Seats.Count(extra.Contains)));
                // At different tables, when there are enough.
                if (round.Tables.Count >= needed) Assert.All(round.Tables, x => Assert.InRange(x.Seats.Count(extra.Contains), 0, 1));
                t = Play(t, id => id); // the replacement players win their tables
                Assert.DoesNotContain(t.Current!.Out, extra.Contains);
                Assert.Equal(players, t.Standings().Count);
                Assert.DoesNotContain(t.Standings(), r => extra.Contains(r.Player));
            }
            Assert.Equal(planned, t.Rounds.Count);
            // More than are needed take turns.
            var played = extra.Select(s => t.Rounds.Count(r => r.TableOf(s) is not null)).ToList();
            if (format == TournamentFormat.RoundRobin) Assert.InRange(played.Max() - played.Min(), 0, 1);
        }
    }

    [Fact]
    public void Replacement_players_come_and_go_between_rounds()
    {
        var random = new Random(2);
        var t = Make(6, Rules(TournamentFormat.RoundRobin)).AddSubstitutes(["S1"], Code);
        // One can't fill a table of two: the players sit out in turn as before.
        t = t.PairNextRound(random, Code);
        CheckRound(t);
        Assert.Equal(2, t.Current!.Byes.Count);

        // Added after the pairing, they are seated by pairing again.
        t = t.AddSubstitutes(["S2"], Code).PairAgain(random, Code);
        Assert.Empty(t.Current!.Byes);
        Assert.Equal(2, t.Current.Tables.Count);
        t = Play(t);

        // One who has played keeps their seat in the results; one who never did is simply gone.
        t = t.AddSubstitutes(["S3"], Code);
        t = t.Remove(t.Players.Single(p => p.Name == "S3").Id).Remove(t.Players.Single(p => p.Name == "S1").Id);
        Assert.DoesNotContain(t.Players, p => p.Name == "S3");
        Assert.True(t.Players.Single(p => p.Name == "S1").Withdrawn);
        Assert.Equal(2, t.PairNextRound(random, Code).Current!.Byes.Count);
        t = t.Restore(t.Players.Single(p => p.Name == "S1").Id);
        Assert.Empty(t.PairNextRound(random, Code).Current!.Byes);

        Assert.Throws<InvalidOperationException>(() => t.AddSubstitutes(["p1"], Code)); // the name is taken
        Assert.Throws<InvalidOperationException>(() => t.AddPlayers(["Late"], Code));
        Assert.Throws<InvalidOperationException>(() => t.End().AddSubstitutes(["S4"], Code));
    }

    [Fact]
    public void Lowest_totals_go_out_until_a_final_table()
    {
        var t = Make(16, Rules(TournamentFormat.Elimination) with { Ranking = RankingRule.Elimination, OutPerRound = 4 });
        int[] sizes = [16, 12, 8, 4];
        foreach (var size in sizes)
        {
            t = t.PairNextRound(new Random(1), Code);
            CheckRound(t);
            Assert.Equal(size, t.Current!.Tables.Count * 4);
            Assert.Equal(size == 4, t.Current.Final);
            t = Play(t);
        }
        Assert.True(t.IsOver);
        var standings = t.Standings();
        Assert.Equal(t.Current!.Tables[0].Seats.Order(), standings.Take(4).Select(r => r.Player).Order());
        Assert.Equal(standings.Take(4).Select(r => r.Player), standings.Take(4).Select(r => r.Player).Order()); // lower ids win the final
        Assert.Equal([3, 3, 3, 3, 2, 2, 2, 2, 1, 1, 1, 1], standings.Skip(4).Select(r => r.OutAfter!.Value));
    }

    [Theory]
    [InlineData(16, 2, new[] { 16, 8, 4 })]
    [InlineData(12, 2, new[] { 12, 8, 4 })] // 6 go on, filled up to 8 with the best third places
    [InlineData(8, 3, new[] { 8, 4 })] // 6 would fill two tables again: down to one
    [InlineData(16, 1, new[] { 16, 4 })]
    [InlineData(18, 2, new[] { 16, 12, 8, 4 })] // two sit out and go on
    public void Placing_at_the_table_decides_who_goes_on(int players, int advance, int[] playing)
    {
        var t = Make(players, Rules(TournamentFormat.Elimination) with { Elimination = EliminationRule.RoundPlacing, AdvancePerTable = advance });
        foreach (var size in playing)
        {
            t = t.PairNextRound(new Random(2), Code);
            CheckRound(t);
            Assert.Equal(size, t.Current!.Tables.Count * 4);
            t = Play(t);
            if (!t.IsOver)
            {
                var winners = t.Current!.Tables.Select(x => x.Seats[x.Result!.Places.ToList().IndexOf(1)]);
                Assert.Empty(winners.Intersect(t.Current.Out));
            }
        }
        Assert.True(t.IsOver);
    }

    [Fact]
    public void Best_of_the_round_robin_go_on_to_the_elimination_rounds()
    {
        var t = Make(18, Rules(TournamentFormat.RoundRobinThenElimination) with { Rounds = 3, Qualifiers = 8, Ranking = RankingRule.Elimination });
        for (var i = 0; i < 3; i++) t = Play(t.PairNextRound(new Random(i), Code));
        Assert.False(t.IsOver);
        Assert.Equal(8, t.In.Count);
        var totals = t.Standings();
        Assert.True(totals.Take(8).Min(r => r.Total) >= totals.Skip(8).Max(r => r.Total));

        // One of the eight leaves: the best of those who missed the cut takes the place.
        var next = totals[8].Player;
        t = t.Remove(totals[0].Player).PairNextRound(new Random(1), Code);
        Assert.Contains(next, t.In.Select(p => p.Id));
        CheckRound(t);
        Assert.Equal(2, t.Current!.Tables.Count);
        t = Play(Play(t).PairNextRound(new Random(1), Code));
        Assert.True(t.IsOver);
    }

    [Fact]
    public void A_finalist_who_leaves_is_replaced_until_they_come_back()
    {
        var t = Play(Make(8, Rules(TournamentFormat.RoundRobinThenElimination) with { Rounds = 1, Qualifiers = 4, Ranking = RankingRule.Elimination }).PairNextRound(new Random(1), Code));
        var (gone, next) = (t.Standings()[0].Player, t.Standings()[4].Player);
        t = LowestIds(t.Remove(gone));
        Assert.Equal(3, t.In.Count);
        Assert.Equal(4, t.NextPlayers);
        Assert.Equal([next], t.ToBringBack());

        var final = t.PairNextRound(new Random(1), Code);
        Assert.True(final.Current!.Final);
        Assert.Contains(next, final.Current.Tables[0].Seats);

        // Once the pairing is taken back, the finalist can have the place back.
        Assert.Throws<InvalidOperationException>(() => final.Restore(gone));
        var back = final.Unpair().Restore(gone).PairNextRound(new Random(1), Code);
        Assert.True(back.Current!.Final);
        Assert.Contains(gone, back.Current.Tables[0].Seats);
        Assert.DoesNotContain(next, back.In.Select(p => p.Id));

        // Still away: drawn again with the same replacement.
        Assert.Contains(next, final.PairAgain(new Random(2), Code).Current!.Tables[0].Seats);

        // Not once the final is played, and they don't pass those who played it.
        Assert.Throws<InvalidOperationException>(() => Play(final).Restore(gone));
        Assert.Equal(4, Play(final).Standings().ToList().FindIndex(r => r.Player == gone));
    }

    [Fact]
    public void Leaving_is_final_once_a_round_is_missed()
    {
        var random = new Random(1);
        var t = Play(Make(16, Rules(TournamentFormat.RoundRobinThenElimination) with { Rounds = 2, Qualifiers = 8 }).PairNextRound(random, Code));
        Assert.Contains(t.Remove(1).Restore(1).In, p => p.Id == 1); // a mistake, put right before the next round
        t = t.Remove(1).PairNextRound(random, Code);
        Assert.Throws<InvalidOperationException>(() => t.StartRound(T0).Restore(1));
        t = Play(t);
        Assert.Equal(8, t.In.Count);
        Assert.Throws<InvalidOperationException>(() => t.Restore(1));

        // Left after the cut: until the next round is played, their place waits for them.
        t = t.Remove(2);
        Assert.Contains(t.Restore(2).In, p => p.Id == 2);
        var playing = t.PairNextRound(random, Code).StartRound(T0);
        Assert.Throws<InvalidOperationException>(() => playing.Restore(2));

        // Taken off by mistake while they play: that can be put right.
        var seated = playing.In[0].Id;
        Assert.Contains(playing.Remove(seated).Restore(seated).In, p => p.Id == seated);
    }

    [Fact]
    public void A_player_who_left_after_the_cut_isnt_counted_when_the_cut_is_made_again()
    {
        var t = Play(Make(16, Rules(TournamentFormat.Elimination)).PairNextRound(new Random(1), Code));
        var gone = t.In[0].Id;
        t = Play(t.Remove(gone).ReopenRound() is var again ? again with { Rounds = [again.Current! with { State = RoundState.Paired }] } : again);
        Assert.Equal(0, t.In.Count % 4);
        Assert.Throws<InvalidOperationException>(() => t.Restore(gone));
    }

    [Fact]
    public void A_champion_who_leaves_after_the_final_stays_champion()
    {
        var t = Make(8, Rules(TournamentFormat.Elimination) with { Ranking = RankingRule.Elimination });
        while (!t.IsOver) t = Play(t.PairNextRound(new Random(1), Code));
        var champion = t.Standings()[0].Player;
        Assert.Equal(champion, t.Remove(champion).Standings()[0].Player);
    }

    [Fact]
    public void What_a_player_is_told_holds_when_someone_leaves_during_the_round()
    {
        for (var seed = 0; seed < 200; seed++)
        {
            var random = new Random(seed);
            var t = Make(24, Rules(TournamentFormat.Elimination) with { Elimination = EliminationRule.RoundPlacing, AdvancePerTable = random.Next(1, 4) });
            t = t.PairNextRound(random, Code).StartRound(T0);
            for (var i = random.Next(1, 6); i > 0; i--) t = t.Remove(t.In[random.Next(t.In.Count)].Id);
            var live = Standing(t, random);
            var told = t.In.ToDictionary(p => p.Id, p => t.AdvancingOf(p.Id, live)!);
            t = t.FinishRound(live.ToDictionary(l => l.Number, l => new TableResult(l.Scores, l.Points!, l.Places!)), T0);
            AssertToldRight(t, told);
        }
    }

    /// <summary>Who was told to go on does, who was told not to doesn't, and those told of a tie wait for the organizer.</summary>
    private static void AssertToldRight(Tournament t, Dictionary<int, Advancing> told)
    {
        var tied = t.OpenTie?.Players ?? [];
        foreach (var (id, a) in told)
        {
            Assert.Equal(tied.Contains(id), a.Level);
            Assert.Equal(tied.Contains(id) ? null : t.In.Any(p => p.Id == id), a.GoingOn);
        }
    }

    /// <summary>The organizer takes the last of the level players, which entry order never would.</summary>
    private static Tournament Decide(Tournament t) => t.OpenTie is { } tie ? t.DecideTie([.. tie.Players.OrderByDescending(p => p).Take(tie.Places)]) : t;

    /// <summary>Every table ends with these points, by seat.</summary>
    private static Tournament Same(Tournament t, params int[] points) =>
        t.StartRound(T0).FinishRound(t.Current!.Tables.ToDictionary(x => x.Number, _ => new TableResult([4, 3, 2, 1], points, [1, 2, 3, 4])), T0);

    [Fact]
    public void Players_level_at_the_cut_wait_for_the_organizer()
    {
        // Three tables alike: 3 firsts, 3 seconds, 3 thirds and 3 fourths, for 8 places.
        var t = Same(Make(12, Rules(TournamentFormat.Elimination) with { OutPerRound = 4 }).PairNextRound(new Random(1), Code), 300, 100, -100, -300);
        var thirds = t.Current!.Tables.Select(x => x.Seats[2]).Order().ToList();
        Assert.Equal(thirds, t.OpenTie!.Players.Order());
        Assert.Equal(2, t.OpenTie.Places);
        Assert.Equal(t.Current.Tables.Select(x => x.Seats[3]).Order(), t.Current.Out.Order());
        Assert.Equal(8, t.NextPlayers);
        Assert.Contains("Decide first", Assert.Throws<InvalidOperationException>(() => t.PairNextRound(new Random(1), Code)).Message);
        Assert.Throws<InvalidOperationException>(() => t.DecideTie([thirds[0]]));
        Assert.Throws<InvalidOperationException>(() => t.DecideTie([thirds[0], thirds[0]]));
        Assert.Throws<InvalidOperationException>(() => t.DecideTie([thirds[0], t.Current.Tables[0].Seats[0]]));

        // It is saved and sent with the tournament.
        var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        t = JsonSerializer.Deserialize<Tournament>(JsonSerializer.Serialize(t.Public(), json), json)!;
        var decided = t.DecideTie([thirds[1], thirds[2]]);
        Assert.Null(decided.OpenTie);
        Assert.True(decided.TieDecided);
        Assert.Contains(thirds[0], decided.Current!.Out);
        Assert.Equal(8, decided.In.Count);
        var paired = decided.PairNextRound(new Random(1), Code);
        Assert.Equal(2, paired.Current!.Tables.Count);
        Assert.False(paired.TieDecided);
        Assert.True(paired.Unpair().TieDecided);

        // Until the next pairing the choice can be changed, and going back into the round forgets it.
        Assert.Equal(thirds, decided.UndoTieDecision().OpenTie!.Players.Order());
        Assert.Equal(3, decided.UndoTieDecision().Current!.Out.Count);
        Assert.Null(decided.ReopenRound().Current!.Tie);
        Assert.Throws<InvalidOperationException>(() => t.UndoTieDecision());
        Assert.Null(t.End().OpenTie);
    }

    /// <summary>A first round with the first ones at each table going on, where these scores say who is ahead.</summary>
    private Tournament ByTable(bool share, int advance, params int[][] scores)
    {
        var game = SettingsSnapshot.From(ZungJungSettings.Default with { SplitTies = share });
        return Finish(Make(scores.Length * 4, Rules(TournamentFormat.Elimination) with { Game = game, Elimination = EliminationRule.RoundPlacing, AdvancePerTable = advance }).PairNextRound(new Random(1), Code), scores);
    }

    [Fact]
    public void A_tie_for_the_last_place_at_a_table_goes_to_the_organizer_or_by_seat()
    {
        // Second and third are level at the first table.
        int[] tied = [50, 10, 10, -70], clear = [50, 20, -10, -60];
        var t = ByTable(share: true, 2, tied, clear);
        var seats = t.Current!.Tables[0].Seats;
        Assert.Equal(seats.Skip(1).Take(2).Order(), t.OpenTie!.Players.Order());
        Assert.Equal((1, 4), (t.OpenTie.Places, t.NextPlayers));
        Assert.Equal(seats[2], Assert.Single(t.DecideTie([seats[2]]).In, p => seats.Skip(1).Contains(p.Id)).Id);

        t = ByTable(share: false, 2, tied, clear);
        Assert.Null(t.OpenTie);
        Assert.Contains(t.In, p => p.Id == t.Current!.Tables[0].Seats[1]);
    }

    [Fact]
    public void Who_shares_the_last_place_at_a_table_waits_for_the_organizer_whatever_the_totals()
    {
        // The second round: all still in have different totals from the first, and two share second place.
        var t = ByTable(share: true, 2, [80, 70, -70, -80], [60, 50, -50, -60], [40, 30, -30, -40], [20, 10, -10, -20]);
        t = t.PairNextRound(new Random(1), Code);
        int[] tied = [50, 0, 0, -50];
        var pair = t.Current!.Tables[0].Seats.Skip(1).Take(2).ToList();
        List<LiveTable> live = [.. t.Current.Tables.Select(x => new LiveTable(x.Number, tied, 1, default!, false, false, [.. tied.Select(s => s * 10)], [1, 2, 3, 4]))];
        Assert.All(pair, p => Assert.True(t.AdvancingOf(p, live)!.Level));
        t = Finish(t, tied, tied);
        Assert.Equal(2, t.Current!.Ties.Count);
        Assert.NotEqual(t.Standings().Single(r => r.Player == pair[0]).Total, t.Standings().Single(r => r.Player == pair[1]).Total);
        Assert.Contains(t.Current.Ties, x => x.Places == 1 && x.Players.Order().SequenceEqual(pair.Order()));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void By_total_score_first_places_break_a_tie_and_no_other_place_does(bool share)
    {
        var rules = Rules(TournamentFormat.Elimination) with { Game = SettingsSnapshot.From(ZungJungSettings.Default with { SplitTies = share }), OutPerRound = 4 };
        Tournament After(params int[][] scores) => Finish(Make(8, rules).PairNextRound(new Random(1), Code), scores);

        // South and West of the first table are level for the last place: second or third by seat, but the organizer decides.
        var t = After([50, 0, 0, -50], [40, 30, -10, -60]);
        Assert.Equal(t.Current!.Tables[0].Seats.Skip(1).Take(2).Order(), t.OpenTie!.Players.Order());
        Assert.Equal(1, t.OpenTie.Places);

        // Level at the top: the seat rule gives East the only first place, and that counts.
        t = After([10, 10, -10, -10], [40, 30, 20, -90]);
        var pair = t.Current!.Tables[0].Seats.Take(2).ToList();
        if (share) Assert.Equal(pair.Order(), t.OpenTie!.Players.Order());
        else
        {
            Assert.Null(t.OpenTie);
            Assert.Contains(t.In, p => p.Id == pair[0]);
            Assert.DoesNotContain(t.In, p => p.Id == pair[1]);
        }

        // Also when all four end where they started.
        t = After([0, 0, 0, 0], [40, 30, 20, -90]);
        Assert.Equal(share ? [1, 1, 1, 1] : [1, 0, 0, 0], t.Current!.Tables[0].Seats.Select(p => t.Standings().Single(r => r.Player == p).Firsts));
    }

    [Fact]
    public void Ties_at_several_tables_are_decided_one_by_one()
    {
        int[] tied = [50, 10, 10, -70];
        var t = ByTable(share: true, 2, tied, [60, 0, 0, -60]);
        Assert.Equal(2, t.Current!.Ties.Count);
        Assert.Equal(4, t.NextPlayers);
        var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        t = JsonSerializer.Deserialize<Tournament>(JsonSerializer.Serialize(t.Public(), json), json)!;
        var first = t.OpenTie!.Players;
        var one = t.DecideTie([first[1]]);
        Assert.NotNull(one.OpenTie);
        Assert.Empty(one.OpenTie.Players.Intersect(first));
        Assert.Equal(4, one.NextPlayers);
        var both = one.DecideTie([one.OpenTie.Players[0]]);
        Assert.Null(both.OpenTie);
        Assert.Equal(4, both.In.Count);
        Assert.Equal(one.OpenTie.Players, both.UndoTieDecision().OpenTie!.Players);
        Assert.Equal(first, both.UndoTieDecision().UndoTieDecision().OpenTie!.Players);
        Assert.Empty(both.ReopenRound().Current!.Ties);
        // Someone level leaves: there is room for the other.
        Assert.Empty(one.Remove(one.OpenTie.Players[0]).OpenTie?.Players ?? []);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void When_all_end_level_under_the_seat_rule_east_and_south_go_on(bool played)
    {
        var tenhou = JapaneseSettings.For(RiichiPreset.Tenhou);
        var game = GameSession.StartSeated(Guid.NewGuid(), tenhou, ["Ann", "Ben", "Cai", "Dee"], T0);
        if (played) game = game.RecordRiichiDraw(new bool[4], abortive: false, T0);
        var t = Make(8, Rules(TournamentFormat.Elimination) with { Game = SettingsSnapshot.From(tenhou), Elimination = EliminationRule.RoundPlacing, AdvancePerTable = 2 }).PairNextRound(new Random(1), Code).StartRound(T0);
        t = t.FinishRound(t.Current!.Tables.ToDictionary(x => x.Number, _ => TableResult.Of(game)), T0);
        Assert.Null(t.OpenTie);
        Assert.Equal(t.Current!.Tables.SelectMany(x => x.Seats.Take(2)).Order(), t.In.Select(p => p.Id).Order());
    }

    [Fact]
    public void Under_other_rules_the_tie_setting_counts_too()
    {
        var rules = new CustomSettings { Name = "MCR", Length = new RoundLimit(1), StartingScore = 0 };
        var s = GameSession.StartSeated(Guid.NewGuid(), rules, ["Ann", "Ben", "Cai", "Dee"], T0).EndNow(T0);
        foreach (var share in new[] { true, false })
        {
            var game = SettingsSnapshot.From(rules with { SplitTies = share });
            Assert.Equal(share, ((CustomSettings)game.ToSettings()).SplitTies);
            var t = Make(4, Rules(TournamentFormat.RoundRobin) with { Game = game });
            Assert.Equal(share ? [1, 1, 1, 1] : [1, 2, 3, 4], Enumerable.Range(0, 4).Select(seat => t.PlaceOf(TableResult.Of(s), seat)));
        }
    }

    [Fact]
    public void Two_level_for_first_place_take_both_places()
    {
        var t = ByTable(share: true, 2, [30, 30, 0, -60], [50, 20, -10, -60]);
        Assert.Null(t.OpenTie);
        Assert.Equal(4, t.In.Count);
        Assert.Contains(t.In, p => p.Id == t.Current!.Tables[0].Seats[1]);
    }

    [Fact]
    public void What_a_player_is_told_holds_with_shared_places()
    {
        var ties = 0;
        for (var seed = 0; seed < 400; seed++)
        {
            var random = new Random(seed);
            var t = Make(4 * random.Next(2, 6) + random.Next(0, 3), Rules(TournamentFormat.Elimination) with
            {
                Game = SettingsSnapshot.From(ZungJungSettings.Default with { SplitTies = seed % 2 == 0 }), Elimination = EliminationRule.RoundPlacing, AdvancePerTable = random.Next(1, 4),
            });
            t = t.PairNextRound(random, Code).StartRound(T0);
            if (seed % 3 == 0) t = t.Remove(t.In[random.Next(t.In.Count)].Id);
            var live = t.Current!.Tables.Select(x =>
            {
                var scores = Enumerable.Range(0, 4).Select(_ => random.Next(-2, 3)).ToArray();
                return new LiveTable(x.Number, scores, 1, default!, false, false, [.. scores.Select(s => s * 10)], [.. scores.Select((p, i) => scores.Where((q, j) => q > p || (q == p && j < i)).Count() + 1)]);
            }).ToList();
            var told = t.In.ToDictionary(p => p.Id, p => t.AdvancingOf(p.Id, live)!);
            t = t.FinishRound(live.ToDictionary(l => l.Number, l => new TableResult(l.Scores, l.Points!, l.Places!)), T0);
            var tied = t.Current!.Ties.SelectMany(x => x.Players).ToList();
            Assert.Equal(tied.Count, tied.Distinct().Count());
            ties += t.Current.Ties.Count;
            var next = t.NextPlayers;
            foreach (var (id, a) in told)
            {
                Assert.Equal(tied.Contains(id), a.Level);
                Assert.Equal(tied.Contains(id) ? null : t.In.Any(p => p.Id == id), a.GoingOn);
            }
            while (t.OpenTie is not null) t = Decide(t);
            Assert.Equal(next, t.In.Count);
            Assert.Equal(told.First().Value.Stay, t.In.Count);
        }
        Assert.True(ties > 100);
    }

    [Fact]
    public void The_best_of_the_next_place_can_be_level_too()
    {
        // 2 of each of 3 tables go on, and the 2 best thirds fill the second table.
        var t = Same(Make(12, Rules(TournamentFormat.Elimination) with { Elimination = EliminationRule.RoundPlacing, AdvancePerTable = 2 }).PairNextRound(new Random(1), Code), 300, 100, -100, -300);
        Assert.Equal(t.Current!.Tables.Select(x => x.Seats[2]).Order(), t.OpenTie!.Players.Order());
        Assert.Equal(2, t.OpenTie.Places);
    }

    [Fact]
    public void A_tie_is_settled_when_level_players_leave()
    {
        var t = Same(Make(12, Rules(TournamentFormat.Elimination) with { OutPerRound = 4 }).PairNextRound(new Random(1), Code), 300, 100, -100, -300);
        var thirds = t.OpenTie!.Players;
        var left = t.Remove(thirds[0]);
        Assert.Null(left.OpenTie);
        Assert.Equal(8, left.In.Count);
        Assert.Equal(3, left.Restore(thirds[0]).OpenTie!.Players.Count);
        // One who leaves and comes back after the choice wasn't chosen.
        var back = t.DecideTie([thirds[1], thirds[2]]);
        Assert.Contains(thirds[0], back.Remove(thirds[0]).Restore(thirds[0]).Current!.Out);
    }

    [Fact]
    public void The_organizer_also_chooses_between_level_players_for_a_free_place()
    {
        var t = Same(Make(16, Rules(TournamentFormat.Elimination) with { OutPerRound = 8 }).PairNextRound(new Random(1), Code), 300, 100, -100, -300);
        Assert.Null(t.OpenTie); // 4 firsts and 4 seconds
        var gone = t.Current!.Tables[0].Seats[0];
        t = t.Remove(gone);
        var thirds = t.Current!.Tables.Select(x => x.Seats[2]).Order().ToList();
        Assert.Equal((1, 8), (t.OpenTie!.Places, t.NextPlayers));
        Assert.Equal(thirds, t.OpenTie.Players.Order());
        Assert.Throws<InvalidOperationException>(() => t.PairNextRound(new Random(1), Code));
        var decided = t.DecideTie([thirds[3]]);
        Assert.Equal([thirds[3]], decided.ToBringBack());
        Assert.True(decided.TieDecided);
        Assert.NotNull(decided.UndoTieDecision().OpenTie);
        var paired = decided.PairNextRound(new Random(1), Code);
        Assert.NotNull(paired.Current!.TableOf(thirds[3]));
        Assert.Equal([thirds[3]], paired.Unpair().ToBringBack());
        Assert.NotNull(paired.PairAgain(new Random(2), Code).Current!.TableOf(thirds[3]));
        // The player who left comes back: nobody else is needed.
        Assert.Empty(decided.Restore(gone).ToBringBack());
        Assert.False(decided.Restore(gone).TieDecided);
    }

    [Fact]
    public void A_table_that_never_played_counts_for_nothing()
    {
        var s = GameSession.StartSeated(Guid.NewGuid(), JapaneseSettings.Default, ["Ann", "Ben", "Cai", "Dee"], T0);
        Assert.Equal([0, 0, 0, 0], TableResult.Of(s).Points);
        var t = Make(4, Rules(TournamentFormat.RoundRobin)).PairNextRound(new Random(1), Code).StartRound(T0);
        t = t.FinishRound(new Dictionary<int, TableResult> { [1] = TableResult.Of(s) }, T0);
        Assert.All(t.Standings(), r => Assert.Equal((1, 0), (r.Rank, r.Firsts)));
    }

    /// <summary>Tables as they stand, scored at random; level points at a table go by seat, as in a game.</summary>
    private static List<LiveTable> Standing(Tournament t, Random random) =>
        [.. t.Current!.Tables.Select(x =>
        {
            var points = Enumerable.Range(0, 4).Select(_ => random.Next(-60, 60)).ToArray();
            return new LiveTable(x.Number, [0, 0, 0, 0], 1, default!, false, false, points, [.. points.Select((p, i) => points.Where((q, j) => q > p || (q == p && j < i)).Count() + 1)]);
        })];

    [Theory]
    [InlineData(TournamentFormat.Elimination, EliminationRule.LowestTotals, 16, 4, 2)]
    [InlineData(TournamentFormat.Elimination, EliminationRule.LowestTotals, 19, 3, 2)]
    [InlineData(TournamentFormat.Elimination, EliminationRule.RoundPlacing, 16, 4, 2)]
    [InlineData(TournamentFormat.Elimination, EliminationRule.RoundPlacing, 12, 4, 2)]
    [InlineData(TournamentFormat.Elimination, EliminationRule.RoundPlacing, 23, 4, 3)]
    [InlineData(TournamentFormat.Elimination, EliminationRule.RoundPlacing, 7, 4, 1)]
    [InlineData(TournamentFormat.RoundRobinThenElimination, EliminationRule.RoundPlacing, 18, 4, 2)]
    public void What_a_player_is_told_is_what_happens(TournamentFormat format, EliminationRule rule, int players, int outs, int advance)
    {
        for (var seed = 0; seed < 20; seed++)
        {
            var random = new Random(seed);
            var t = Make(players, Rules(format) with { Rounds = 2, Qualifiers = 8, Elimination = rule, OutPerRound = outs, AdvancePerTable = advance });
            while (true)
            {
                t = t.PairNextRound(random, Code).StartRound(T0);
                var live = Standing(t, random);
                if (t.Current!.Final)
                {
                    Assert.Null(t.AdvancingOf(t.In[0].Id, live));
                    break;
                }
                var told = t.In.ToDictionary(p => p.Id, p => t.AdvancingOf(p.Id, live)!);
                var cutNow = t.Current.Elimination || t.Rounds.Count == 2;
                t = t.FinishRound(live.ToDictionary(l => l.Number, l => new TableResult(l.Scores, l.Points!, l.Places!)), T0);
                if (cutNow) AssertToldRight(t, told);
                var tied = t.OpenTie?.Players ?? [];
                t = Decide(t);
                foreach (var (id, a) in told)
                {
                    Assert.Equal(told.Count, a.Of);
                    Assert.Equal(t.Standings().Single(r => r.Player == id).Total, a.Total);
                    if (!cutNow) { Assert.Equal(2, a.AfterRound); continue; }
                    var wentOn = t.In.Any(p => p.Id == id);
                    Assert.Equal(t.In.Count, a.Stay);
                    if (tied.Contains(id)) continue;
                    // The condition shown holds by itself.
                    if (!a.ByTable) Assert.Equal(wentOn, a.Place <= a.Stay);
                    else if (a.TablePlace <= a.PerTable) Assert.True(wentOn);
                    else if (a.TablePlace > a.PerTable + (a.BestOfNext > 0 ? 1 : 0)) Assert.False(wentOn);
                }
            }
        }
    }

    [Fact]
    public void Before_the_first_hand_only_the_condition_is_told()
    {
        var t = Make(12, Rules(TournamentFormat.Elimination)).PairNextRound(new Random(1), Code);
        var a = t.AdvancingOf(1, [])!;
        Assert.Equal((12, 8, null, null), (a.Of, a.Stay, a.Place, a.GoingOn));

        // Another table's hands don't rank a player whose own game hasn't begun.
        var playing = t.StartRound(T0);
        var live = Standing(playing, new Random(1))[0];
        var table = playing.Current!.Tables[0];
        Assert.NotNull(playing.AdvancingOf(table.Seats[0], [live])!.Place);
        Assert.Null(playing.AdvancingOf(playing.Current.Tables[1].Seats[0], [live])!.GoingOn);

        // A game nobody has played a hand of counts for nothing, not for the uma of the starting seats.
        var s = GameSession.StartSeated(Guid.NewGuid(), JapaneseSettings.Default, ["Ann", "Ben", "Cai", "Dee"], T0);
        Assert.Null(LiveTable.Of(1, s).Points);

        // Round robin alone: a place, but nothing to advance to.
        var r = Play(Make(8, Rules(TournamentFormat.RoundRobin)).PairNextRound(new Random(1), Code)).PairNextRound(new Random(1), Code);
        Assert.False(r.AdvancingOf(1, [])!.Cut);
        Assert.NotNull(r.AdvancingOf(1, [])!.Place);
    }

    [Fact]
    public void Total_score_ranks_everyone_by_points_even_with_elimination()
    {
        var t = Make(8, Rules(TournamentFormat.Elimination) with { Ranking = RankingRule.TotalScore });
        t = Play(t.PairNextRound(new Random(1), Code));
        // The final turns the order round.
        t = Play(t.PairNextRound(new Random(1), Code), id => id);
        var s = t.Standings();
        Assert.Equal(s.OrderByDescending(r => r.Total).Select(r => r.Total), s.Select(r => r.Total));
    }

    [Fact]
    public void Entry_by_shared_code_is_one_player_a_phone()
    {
        var t = Tournament.Create("Open", Rules(TournamentFormat.RoundRobin), EntryMode.SharedCode, new Random(1));
        t = t.Join(" Ann ", "phone-a", Code);
        Assert.Equal("Ann", t.Players[0].Name);
        Assert.Same(t, t.Join("Ann", "phone-a", Code)); // sent again: the first answer got lost
        Assert.Throws<InvalidOperationException>(() => t.Join("Ben", "phone-a", Code));
        Assert.Throws<InvalidOperationException>(() => t.Join("ANN", "phone-b", Code));
        Assert.Throws<InvalidOperationException>(() => t.OpenEntry(false).Join("Ben", "phone-b", Code));

        // Moving to another phone with one's own code.
        var first = t.Players[0].Code;
        t = t.UseCode(first, "phone-b", Code);
        Assert.Equal("phone-b", t.Players[0].Phone);

        // A code works once, except again on the phone that used it; the player's new one moves them on.
        Assert.NotEqual(first, t.Players[0].Code);
        Assert.Same(t, t.UseCode(first, "phone-b", Code));
        Assert.Same(t, t.UseCode(t.Players[0].Code, "phone-b", Code));
        Assert.Contains("already been used", Assert.Throws<InvalidOperationException>(() => t.UseCode(first, "phone-c", Code)).Message);
        Assert.Equal("phone-c", t.UseCode(t.Players[0].Code, "phone-c", Code).Players[0].Phone);
        var code = t.Players[0].Code;
        t = t.FreePhone(1, Code);
        Assert.Null(t.Players[0].Phone);
        Assert.NotEqual(code, t.Players[0].Code);
        Assert.Throws<InvalidOperationException>(() => t.UseCode(code, "phone-c", Code));
        Assert.Throws<InvalidOperationException>(() => t.UseCode(first, "phone-b", Code));
        Assert.Throws<InvalidOperationException>(() => Make(4, Rules(TournamentFormat.RoundRobin)).Join("Eve", "x", Code));
    }

    [Fact]
    public void A_pasted_list_is_read_into_names()
    {
        Assert.Equal(["Ann Lee", "陳大文", "Cai", "3rd Dan"], Tournament.ReadNames("1. Ann Lee\r\n2) 陳大文\n\n - Cai \n3rd Dan"));
        Assert.Equal(["Ann", "Ben", "Cai"], Tournament.ReadNames("Ann, Ben、Cai"));
        Assert.Empty(Tournament.ReadNames("  \n"));
    }

    [Fact]
    public void The_pairing_can_be_drawn_again_swapped_and_taken_back_until_play_starts()
    {
        var t = Make(9, Rules(TournamentFormat.RoundRobin)).PairNextRound(new Random(1), Code);
        var bye = t.Current!.Byes[0];
        var seated = t.Current.Tables[0].Seats[2];
        var swapped = t.Swap(bye, seated);
        Assert.Equal(bye, swapped.Current!.Tables[0].Seats[2]);
        Assert.Equal([seated], swapped.Current.Byes);
        CheckRound(t.PairAgain(new Random(9), Code));
        Assert.False(t.Unpair().Started);

        var playing = t.StartRound(T0);
        Assert.Throws<InvalidOperationException>(() => playing.Swap(bye, seated));
        Assert.Throws<InvalidOperationException>(() => playing.Unpair());
        Assert.Throws<InvalidOperationException>(() => playing.PairNextRound(new Random(1), Code));
        Assert.Throws<InvalidOperationException>(() => playing.AddPlayers(["Late"], Code));
    }

    [Fact]
    public void A_finished_round_can_be_gone_back_into()
    {
        var t = Play(Make(8, Rules(TournamentFormat.Elimination)).PairNextRound(new Random(1), Code));
        Assert.Equal(4, t.In.Count);
        t = t.ReopenRound();
        Assert.Equal(8, t.In.Count);
        Assert.Equal(RoundState.Playing, t.Current!.State);
        Assert.All(t.Standings(), r => Assert.Equal(0, r.Total));
    }

    [Fact]
    public void The_clock_runs_stops_and_takes_more_time()
    {
        var t = Make(4, Rules(TournamentFormat.RoundRobin) with { RoundMinutes = 60 }).PairNextRound(new Random(1), Code);
        Assert.Equal(TimeSpan.FromMinutes(60), t.Current!.Clock!.Remaining(T0.AddHours(3)));
        t = t.StartRound(T0);
        Assert.Equal(TimeSpan.FromMinutes(50), t.Current!.Clock!.Remaining(T0.AddMinutes(10)));
        t = t.RunClock(false, T0.AddMinutes(10));
        Assert.Equal(TimeSpan.FromMinutes(50), t.Current!.Clock!.Remaining(T0.AddMinutes(30)));
        t = t.RunClock(true, T0.AddMinutes(30)).AddTime(5, T0.AddMinutes(30));
        Assert.Equal(T0.AddMinutes(85), t.Current!.Clock!.EndsAt);
        t = t.AddTime(-300, T0.AddMinutes(31));
        Assert.Equal(TimeSpan.Zero, t.Current!.Clock!.Remaining(T0.AddMinutes(31)));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 2)]
    public void Time_up_ends_a_table_after_the_hands_the_rules_allow(int extra, int lateHands)
    {
        var s = GameSession.StartSeated(Guid.NewGuid(), JapaneseSettings.Default, ["Ann", "Ben", "Cai", "Dee"], T0).WithRoundClock(T0.AddMinutes(60), extra);
        Assert.Equal(["Ann", "Ben", "Cai", "Dee"], s.Players.ToArray());
        s = s.RecordDraw(T0.AddMinutes(59));
        for (var i = 1; i <= lateHands; i++)
        {
            Assert.False(s.IsOver);
            Assert.Equal(i == lateHands, s.IsLastHand(T0.AddMinutes(60 + i)));
            s = s.RecordDraw(T0.AddMinutes(60 + i));
        }
        Assert.True(s.IsOver);
        Assert.Equal("The time limit has passed.", s.EndReason);
        Assert.False(s.UndoLastHand().IsOver);
        Assert.True(SessionSnapshot.FromJson(SessionSnapshot.From(s).ToJson()).ToSession().IsOver);
    }

    [Fact]
    public void A_table_counts_uma_in_riichi_and_chips_won_in_zung_jung()
    {
        string[] names = ["Ann", "Ben", "Cai", "Dee"];
        var riichi = GameSession.StartSeated(Guid.NewGuid(), JapaneseSettings.Default, names, T0).RecordRiichiWin(1, 0, new RiichiValue(5, 30), ["x"], T0);
        var r = TableResult.Of(riichi);
        Assert.Equal(0, r.Points.Sum());
        Assert.Equal([4, 1, 2, 3], r.Places);
        Assert.Equal(33000, r.Scores[1]);

        var zj = TableResult.Of(GameSession.StartSeated(Guid.NewGuid(), ZungJungSettings.Default, names, T0).RecordWin(2, true, null, 10, ["x"], T0));
        Assert.Equal([-100, -100, 300, -100], zj.Points);
    }

    [Fact]
    public void The_public_copy_keeps_codes_and_phones_back_and_survives_json()
    {
        var t = Make(8, Rules(TournamentFormat.RoundRobin) with { RoundMinutes = 75 });
        var used = t.Player(3)!.Code;
        t = t.UseCode(used, "secret-hash", Code);
        t = Play(t.PairNextRound(new Random(1), Code));
        var json = JsonSerializer.Serialize(t.Public(), SessionSnapshot.JsonOptions);
        Assert.DoesNotContain("secret-hash", json);
        Assert.DoesNotContain(used, json);
        Assert.All(t.Players, p => Assert.DoesNotContain(p.Code, json));
        Assert.All(t.Current!.Tables, x => Assert.DoesNotContain(x.SessionId.ToString(), json));

        var back = JsonSerializer.Deserialize<Tournament>(json, SessionSnapshot.JsonOptions)!;
        Assert.Equal(t.Standings().Select(r => (r.Rank, r.Player, r.Total)), back.Standings().Select(r => (r.Rank, r.Player, r.Total)));
        Assert.True(back.Player(3)!.HasPhone);
        Assert.Equal(TimeSpan.FromMinutes(15), back.Current!.Clock!.Left);
    }

    [Fact]
    public void Rules_that_make_no_sense_are_refused()
    {
        Assert.Empty(Rules(TournamentFormat.RoundRobinThenElimination).Validate());
        Assert.NotEmpty((Rules(TournamentFormat.RoundRobin) with { Ranking = RankingRule.Elimination }).Validate());
        Assert.NotEmpty((Rules(TournamentFormat.RoundRobinThenElimination) with { Qualifiers = 6 }).Validate());
        Assert.NotEmpty((Rules(TournamentFormat.RoundRobin) with { Game = SettingsSnapshot.From(JapaneseSettings.Default with { Length = new TimeLimit(60) }) }).Validate());
        Assert.NotEmpty(new TournamentRules().Validate());
    }

    // ---- Schedule and breaks ----

    private static readonly RoundBreak Lunch = new(2, 45, "Lunch");

    [Fact]
    public void The_timetable_shows_every_round_and_break_before_the_start()
    {
        var rules = Rules(TournamentFormat.RoundRobinThenElimination) with
        {
            Rounds = 3, Qualifiers = 8, RoundMinutes = 60,
            Schedule = new() { StartsAt = T0, GapMinutes = 10, Breaks = [Lunch, new(30, 10)] },
        };
        var items = Make(16, rules).Timetable(T0);
        Assert.Equal(["1 0", "2 70", "break 130", "3 175", "4 245", "final 315"],
            items.Select(i => $"{(i.Break is not null ? "break" : i.Final ? "final" : i.Number)} {(i.StartsAt!.Value - T0).TotalMinutes}"));
        Assert.DoesNotContain(items, i => i.Done || i.Now);
    }

    [Theory]
    [InlineData(TournamentFormat.Elimination, EliminationRule.LowestTotals, 17)]
    [InlineData(TournamentFormat.Elimination, EliminationRule.RoundPlacing, 23)]
    [InlineData(TournamentFormat.RoundRobinThenElimination, EliminationRule.RoundPlacing, 30)]
    [InlineData(TournamentFormat.RoundRobin, EliminationRule.LowestTotals, 9)]
    public void The_timetable_foretells_the_rounds_that_are_played(TournamentFormat format, EliminationRule rule, int players)
    {
        var random = new Random(4);
        var t = Make(players, Rules(format) with { Rounds = 2, Qualifiers = 16, Elimination = rule });
        var foretold = t.Timetable(T0).Select(i => (i.Number, i.Elimination, i.Final)).ToArray();
        while (!t.IsOver)
        {
            t = t.PairNextRound(random, Code);
            Assert.Equal(foretold, t.Timetable(T0).Select(i => (i.Number, i.Elimination, i.Final)).ToArray());
            t = Play(t);
            Assert.Equal(foretold, t.Timetable(T0).Select(i => (i.Number, i.Elimination, i.Final)).ToArray());
        }
        Assert.Equal(foretold, t.Rounds.Select(r => (r.Number, r.Elimination, r.Final)).ToArray());
    }

    [Fact]
    public void Running_late_moves_the_rest_but_running_early_does_not()
    {
        var rules = Rules(TournamentFormat.RoundRobin) with { Rounds = 2, RoundMinutes = 60, Schedule = new() { StartsAt = T0, GapMinutes = 10 } };
        var t = Make(4, rules).PairNextRound(new Random(1), Code);
        Assert.Equal(T0.AddMinutes(95), t.StartRound(T0.AddMinutes(25)).Timetable(T0.AddMinutes(25))[1].StartsAt);
        Assert.Equal(T0.AddMinutes(70), t.StartRound(T0.AddMinutes(-25)).Timetable(T0.AddMinutes(-25))[1].StartsAt);
        Assert.All(t.ChangeSchedule(new(), T0).Timetable(T0), i => Assert.Null(i.StartsAt));
    }

    [Fact]
    public void A_planned_break_starts_by_itself_and_ends_with_the_next_round()
    {
        var random = new Random(1);
        var rules = Rules(TournamentFormat.RoundRobin) with { Rounds = 2, RoundMinutes = 60, Schedule = new() { Breaks = [new(1, 15), new(2, 15)] } };
        var t = Play(Make(4, rules).PairNextRound(random, Code)); // over at T0 + 1 h
        var end = T0.AddHours(1).AddMinutes(15);
        Assert.Equal(end, t.Break!.Clock.EndsAt);
        Assert.True(t.Timetable(T0.AddHours(1))[1].Now);
        t = t.AddTime(5, T0.AddHours(1)).PairNextRound(random, Code); // the pairing can be up while people rest
        Assert.Equal(end.AddMinutes(5), t.Break!.Clock.EndsAt);
        Assert.Equal(end.AddMinutes(5), t.Timetable(T0.AddHours(1))[2].StartsAt);
        Assert.Null(t.StartRound(end).Break);
        Assert.Null(Play(t).Break); // none after the last round
        Assert.Null(t.EndBreak().Break);
        Assert.Throws<InvalidOperationException>(() => t.StartRound(end).StartBreak(10, null, end));
        Assert.Equal(20, t.StartBreak(20, "Tea", end).Break!.Break.Minutes);
        // It is kept and sent with the rest.
        var copy = JsonSerializer.Deserialize<Tournament>(JsonSerializer.Serialize(t, SessionSnapshot.JsonOptions), SessionSnapshot.JsonOptions)!;
        Assert.Equal(t.Break, copy.Break);
    }

    private static TournamentRules Timed(int rounds, params RoundBreak[] breaks) =>
        Rules(TournamentFormat.RoundRobin) with { Rounds = rounds, RoundMinutes = 60, Schedule = new() { StartsAt = T0, GapMinutes = 10, Breaks = breaks } };

    private static double[] Starts(Tournament t, double now) => [.. t.Timetable(T0.AddMinutes(now)).Select(i => (i.StartsAt!.Value - T0).TotalMinutes)];

    [Fact]
    public void What_is_still_to_come_is_never_shown_in_the_past()
    {
        var t = Make(4, Timed(3)).PairNextRound(new Random(1), Code);
        Assert.Equal([0, 70, 140], Starts(t, -30));
        Assert.Equal([30, 100, 170], Starts(t, 30)); // half an hour late, and not started
        t = t.StartRound(T0);
        Assert.Equal([0, 85, 155], Starts(t, 75)); // still playing a quarter of an hour after time
        Assert.Equal([0, 100, 170], Starts(t.RunClock(false, T0.AddMinutes(20)), 50)); // stopped with 40 minutes left
    }

    [Fact]
    public void A_break_ended_early_is_over_on_the_timetable()
    {
        var t = Play(Make(4, Timed(3, new RoundBreak(1, 45)) with { Schedule = new() { StartsAt = T0.AddHours(-2), Breaks = [new(1, 45)] } }).PairNextRound(new Random(1), Code)).EndBreak();
        Assert.Equal([0, 60, 70, 140], Starts(t, 70));
        Assert.True(t.Timetable(T0.AddMinutes(70))[1].Done);
    }

    [Fact]
    public void More_time_does_not_move_the_start_of_a_break()
    {
        var t = Play(Make(4, Timed(2, new RoundBreak(1, 45))).PairNextRound(new Random(1), Code));
        Assert.Equal([0, 60, 110], Starts(t.AddTime(5, T0.AddMinutes(70)), 70));
    }

    [Fact]
    public void A_break_added_after_the_round_just_finished_starts_now()
    {
        var now = T0.AddMinutes(65);
        var t = Play(Make(4, Timed(3)).PairNextRound(new Random(1), Code));
        Assert.Null(t.Break);
        Assert.Null(t.ChangeSchedule(t.Rules.Schedule with { Breaks = [new(2, 30)] }, now).Break);
        t = t.ChangeSchedule(t.Rules.Schedule with { Breaks = [new(1, 30)] }, now);
        Assert.Equal(now.AddMinutes(30), t.Break!.Clock.EndsAt);
        // Ended, it doesn't start again when something else is changed.
        Assert.Null(t.EndBreak().ChangeSchedule(t.Rules.Schedule with { GapMinutes = 5 }, now).Break);
    }

    [Fact]
    public void No_break_starts_before_the_first_round_is_finished()
    {
        var t = Make(4, Timed(2)).PairNextRound(new Random(1), Code);
        Assert.False(t.CanStartBreak);
        Assert.Throws<InvalidOperationException>(() => t.StartBreak(10, null, T0));
    }

    /// <summary>Two rounds a day; the second day starts a day after the first.</summary>
    private static readonly DateTimeOffset Morning = T0.AddDays(1);

    private Tournament TwoDays(int? roundMinutes = 60, bool start = true)
    {
        var rules = Timed(3, new RoundBreak(1, 0, "Night", Morning));
        return Make(4, rules with { RoundMinutes = roundMinutes, Schedule = rules.Schedule with { StartsAt = start ? T0 : null } }).PairNextRound(new Random(1), Code);
    }

    [Theory]
    [InlineData(-30)]
    [InlineData(0)]
    [InlineData(300)]
    public void The_next_day_starts_at_its_time_however_late_the_day_before_ends(int late)
    {
        var t = TwoDays().StartRound(T0.AddMinutes(late));
        Assert.Equal([late, late + 60 < 60 ? 60 : late + 60, 1440, 1510], Starts(t, late));
        t = Play(TwoDays()); // over at 60
        Assert.Equal(Morning, t.Break!.Clock.EndsAt);
        Assert.Equal([0, 60, 1440, 1510], Starts(t, 70));
        Assert.Null(t.Timetable(T0)[1].Minutes);
        Assert.Equal([0, 60, 1450, 1520], Starts(t, 1450)); // the next day begins late
    }

    [Fact]
    public void The_next_day_has_its_time_without_a_clock_or_a_first_start()
    {
        var starts = TwoDays(null, false).Timetable(T0).Select(i => i.StartsAt).ToArray();
        Assert.Equal([null, null, Morning, null], starts);
        Assert.Equal([T0, null, Morning, null], TwoDays(null).Timetable(T0).Select(i => i.StartsAt).ToArray());
    }

    [Fact]
    public void Changing_when_the_next_day_starts_moves_the_break_going_on()
    {
        var t = Play(TwoDays());
        var (now, later) = (T0.AddHours(5), Morning.AddMinutes(30));
        t = t.ChangeSchedule(t.Rules.Schedule with { Breaks = [new(1, 0, "Night", later)] }, now);
        Assert.Equal(later, t.Break!.Clock.EndsAt);
        Assert.Equal(later.AddMinutes(5), t.AddTime(5, now).Break!.Clock.EndsAt);
        // Ended by the organizer, it stays so; taken out of the plan, it is over.
        Assert.Null(t.EndBreak().ChangeSchedule(t.Rules.Schedule with { Breaks = [new(1, 0, null, Morning)] }, now).Break);
        Assert.Null(t.ChangeSchedule(t.Rules.Schedule with { Breaks = [] }, now).Break);
    }

    [Fact]
    public void A_break_until_a_time_already_passed_does_not_start()
    {
        var t = TwoDays() with { };
        t = t with { Rules = t.Rules with { Schedule = t.Rules.Schedule with { Breaks = [new(1, 0, null, T0.AddMinutes(30))] } } };
        t = Play(t);
        Assert.Null(t.Break);
        Assert.Equal([0, 60, 65, 135], Starts(t, 65));
    }

    [Fact]
    public void A_week_until_the_next_day_can_be_made_longer()
    {
        var t = TwoDays();
        var week = T0.AddDays(7);
        t = Play(t.ChangeSchedule(t.Rules.Schedule with { Breaks = [new(1, 0, null, week)] }, T0));
        Assert.Equal(week, t.AddTime(5, T0.AddHours(2)).Break!.Clock.EndsAt); // not cut to two days
        Assert.Equal(week.AddMinutes(-5), t.AddTime(-5, T0.AddHours(2)).Break!.Clock.EndsAt);
    }

    [Theory]
    [InlineData(TournamentFormat.Elimination)]
    [InlineData(TournamentFormat.RoundRobinThenElimination)]
    public void The_timetable_keeps_the_final_when_a_finalist_leaves(TournamentFormat format)
    {
        var t = Play(Make(8, Rules(format) with { Rounds = 1, Qualifiers = 4 }).PairNextRound(new Random(1), Code));
        t = t.Remove(t.In[0].Id);
        Assert.True(t.Timetable(T0)[^1].Final);
        Assert.Equal(2, t.Timetable(T0).Count);
    }

    [Fact]
    public void Bad_schedules_are_refused()
    {
        var t = Make(4, Rules(TournamentFormat.RoundRobin));
        foreach (var bad in new TournamentSchedule[] { new() { GapMinutes = -1 }, new() { Breaks = [new(1, 0)] }, new() { Breaks = [new(0, 5)] }, new() { Breaks = [new(1, 5), new(1, 6)] }, new() { Breaks = [new(1, 5, new string('x', 41))] },
                new() { StartsAt = T0, Breaks = [new(1, 0, null, T0)] }, new() { Breaks = [new(1, 0, null, Morning), new(2, 0, null, T0)] } })
            Assert.Throws<InvalidOperationException>(() => t.ChangeSchedule(bad, T0));
    }

    // ---- Big hands ----

    private static GameSession Riichi(params (int Winner, RiichiValue Value)[] wins)
    {
        var s = GameSession.StartSeated(Guid.NewGuid(), JapaneseSettings.Default with { DealerMayEndInLead = false }, ["A", "B", "C", "D"], T0);
        foreach (var (winner, value) in wins) s = s.RecordRiichiWin(winner, (winner + 1) % 4, value, [], T0);
        return s;
    }

    [Fact]
    public void Riichi_hands_rank_by_limit_before_the_dealers_extra_pay()
    {
        // A dealer's haneman (18,000) against a baiman (16,000), a small hand and a mangan.
        var big = BigHands.Of(Riichi((0, new(6, 30)), (1, new(8, 30)), (2, new(1, 30)), (3, new(5, 30))));
        Assert.Equal([1, 0, 3, 2], big.Select(h => h.Hand));
        Assert.Equal([true, true, false, false], big.Select(h => h.Big));
        Assert.Equal(18000, big[1].Points);
    }

    [Theory]
    [InlineData(79, false)]
    [InlineData(80, true)]
    public void Zung_Jung_hands_are_big_from_80_points(int points, bool big)
    {
        var s = GameSession.StartSeated(Guid.NewGuid(), ZungJungSettings.Default, ["A", "B", "C", "D"], T0).RecordWin(1, false, 0, points, [], T0);
        Assert.Equal(big, Assert.Single(BigHands.Of(s)).Big);
    }

    [Fact]
    public void Hands_are_shown_when_the_organizer_wants_them()
    {
        var random = new Random(1);
        var t = Make(4, Rules(TournamentFormat.RoundRobin) with { Rounds = 2 }).PairNextRound(random, Code).StartRound(T0);
        var game = Riichi((1, new(8, 30)), (2, new(1, 30)));
        IReadOnlyList<TableHand> Live(TournamentTable _) => BigHands.Of(game);
        Tournament Finish(Tournament x) => x.FinishRound(new Dictionary<int, TableResult> { [1] = TableResult.Of(game) }, T0);

        Assert.Empty(t.HandsToShow(Live)); // off during rounds unless chosen
        var playing = t.ChangeShowcase(new() { DuringRounds = true });
        var shown = Assert.Single(playing.HandsToShow(Live)); // the small hand isn't
        Assert.Equal((1, 1, 0, t.Current!.Tables[0].Seats[1], 16000), (shown.Round, shown.Table, shown.Hand, shown.Player, shown.Points));

        t = Finish(t);
        Assert.Single(t.HandsToShow(_ => []));
        Assert.Empty(t.ChangeShowcase(new() { DuringBreaks = false }).HandsToShow(_ => []));
        Assert.Null(t.Public().Rounds[0].Tables[0].Result!.BigHands);
        t = t.PairNextRound(random, Code);
        Assert.Empty(t.HandsToShow(_ => [])); // the pairing matters more
        t = Finish(t.StartRound(T0));
        Assert.Equal([16000, 16000, 1000], t.HandsToShow(_ => []).Select(h => h.Points)); // over: the biggest of all rounds, big or not
        Assert.Single(t.ChangeShowcase(new() { AtEnd = 1 }).HandsToShow(_ => []));
        Assert.Empty(t.ChangeShowcase(new() { AtEnd = 0 }).HandsToShow(_ => []));
        Assert.Throws<InvalidOperationException>(() => t.ChangeShowcase(new() { AtEnd = 6 }));
    }

    private static TournamentRules WithPlans(int? usual, params IReadOnlyList<RoundPlan> plans) =>
        Rules(TournamentFormat.RoundRobinThenElimination) with
        {
            Rounds = 2, Qualifiers = 8, OutPerRound = 4, RoundMinutes = usual, ExtraHands = usual is null ? 0 : 1,
            Schedule = new() { StartsAt = T0, GapMinutes = 10, Rounds = plans },
        };

    [Fact]
    public void A_final_can_go_without_a_clock_and_other_rounds_have_their_own()
    {
        var rules = WithPlans(60, new(PlannedRounds.Final, new(null, GameRounds: 1)), new(PlannedRounds.Elimination, new(45)), new(PlannedRounds.One, new(30, 2), 2));
        Assert.Empty(rules.Validate());
        Assert.Equal(new(60, 1), rules.LengthOf(1, false, false));
        Assert.Equal(new(30, 2), rules.LengthOf(2, false, false));
        Assert.Equal(new(45), rules.LengthOf(3, true, false));
        Assert.Equal(new(null, 0, 1), rules.LengthOf(4, true, true));

        // 60 + 10, 30 + 10, 45 + 10: the final starts at a known time, and ends when it ends.
        var items = Make(8, rules).Timetable(T0.AddHours(-1));
        Assert.Equal([0, 70, 110, 165], items.Select(i => (int)(i.StartsAt!.Value - T0).TotalMinutes));
        Assert.Equal([60, 30, 45, null], items.Select(i => i.Minutes));
    }

    [Fact]
    public void Times_after_an_untimed_round_are_only_known_once_it_ends()
    {
        var items = Make(8, WithPlans(60, new RoundPlan(PlannedRounds.One, new(null), 1))).Timetable(T0.AddHours(-1));
        Assert.Equal(T0, items[0].StartsAt);
        Assert.All(items.Skip(1), i => Assert.Null(i.StartsAt));
    }

    [Fact]
    public void A_paired_round_takes_a_changed_length_and_one_being_played_keeps_its_own()
    {
        var t = Make(8, WithPlans(60)).PairNextRound(new Random(1), Code);
        Assert.Equal(60, t.Current!.Clock!.Left.TotalMinutes);
        var changed = t.ChangeSchedule(t.Rules.Schedule with { Rounds = [new(PlannedRounds.One, new(null, GameRounds: 1), 1)] }, T0);
        Assert.Null(changed.Current!.Clock);
        Assert.Equal(1, changed.CurrentGame.Rounds);

        var playing = t.StartRound(T0);
        var kept = playing.ChangeSchedule(changed.Rules.Schedule, T0);
        Assert.Equal(playing.Current!.Clock, kept.Current!.Clock);
        Assert.Equal(60, kept.LengthOf(kept.Current).Minutes);
        Assert.Equal(60, kept.Timetable(T0)[0].Minutes);
    }

    [Fact]
    public void Lengths_that_make_no_sense_are_refused()
    {
        Assert.NotEmpty(WithPlans(60, new RoundPlan(PlannedRounds.Final, new(2))).Validate());
        Assert.NotEmpty(WithPlans(60, new RoundPlan(PlannedRounds.Final, new(60, 9))).Validate());
        Assert.NotEmpty(WithPlans(60, new RoundPlan(PlannedRounds.Final, new(60, 0, 99))).Validate());
        Assert.NotEmpty(WithPlans(60, new RoundPlan(PlannedRounds.One, new(60))).Validate());
        Assert.NotEmpty(WithPlans(60, new(PlannedRounds.Final, new(60)), new(PlannedRounds.Final, new(null))).Validate());
    }

    private static TableResult Result(params int[] points) => new([25000, 25000, 25000, 25000], points, [1, 2, 3, 4]);

    private Tournament Missing(TournamentRules rules, out int gone, out int substitute)
    {
        var t = Make(8, rules).AddSubstitutes(["Spare"], Code).PairNextRound(new Random(1), Code);
        gone = t.Current!.Tables[0].Seats[0];
        substitute = t.Players[^1].Id;
        return t;
    }

    [Fact]
    public void A_table_waits_for_a_missing_player_from_the_start_of_the_round()
    {
        var t = Missing(Rules(TournamentFormat.RoundRobin), out var gone, out _).WaitFor(1, 10).Arrived(1).WaitFor(1, 15);
        Assert.Null(t.Current!.WaitEnds(t.Current.Awaited.Single()));
        t = t.StartRound(T0);
        Assert.Equal(T0.AddMinutes(15), t.Current!.WaitEnds(t.Current.Awaited.Single()));
        Assert.Empty(t.Arrived(1).Current!.Absences);
        Assert.Throws<InvalidOperationException>(() => t.WaitFor(gone, 0));
        Assert.Throws<InvalidOperationException>(() => t.WaitFor(99, 10));
    }

    [Fact]
    public void A_replaced_player_gets_the_penalty_only_and_plays_the_next_round()
    {
        var t = Missing(Rules(TournamentFormat.RoundRobin), out var gone, out var substitute);
        Assert.Throws<InvalidOperationException>(() => t.Replace(gone, substitute, 0, false)); // not started: pair again or swap
        t = t.StartRound(T0).Replace(gone, substitute, 30000, false);
        Assert.Equal(substitute, t.Current!.Tables[0].Seats[0]);
        Assert.Throws<InvalidOperationException>(() => t.Replace(t.Current!.Tables[1].Seats[0], substitute, 0, false));

        t = t.FinishRound(new Dictionary<int, TableResult> { [1] = Result(400, 100, -100, -400), [2] = Result(400, 100, -100, -400) }, T0.AddHours(1));
        var row = t.Standings().Single(r => r.Player == gone);
        Assert.Equal((-300, 0), (row.Total, row.Firsts));
        Assert.DoesNotContain(t.Standings(), r => r.Player == substitute);
        Assert.True(t.PairNextRound(new Random(2), Code).Current!.Has(gone));
    }

    [Fact]
    public void A_replacement_and_a_disqualification_can_be_undone_while_the_round_is_played()
    {
        var before = Missing(Rules(TournamentFormat.RoundRobin), out var gone, out var substitute).StartRound(T0);
        var t = before.Replace(gone, substitute, 0, true);
        Assert.True(t.Player(gone) is { Withdrawn: true, Disqualified: true });
        Assert.True(t.Standings().Single(r => r.Player == gone).Disqualified);
        var back = t.PutBack(gone);
        Assert.Equal(before.Current!.Tables[0].Seats, back.Current!.Tables[0].Seats);
        Assert.True(back.Player(gone) is { Withdrawn: false, Disqualified: false });

        // The replacement has to go in turn: the place stays the first player's.
        t = t.AddSubstitutes(["Other"], Code);
        t = t.Replace(substitute, t.Players[^1].Id, 5000, false);
        Assert.Equal((gone, t.Players[^1].Id), (t.Current!.Absences.Single().Player, t.Current.Absences.Single().Substitute));

        t = t.FinishRound(new Dictionary<int, TableResult> { [1] = Result(400, 100, -100, -400), [2] = Result(400, 100, -100, -400) }, T0.AddHours(1));
        Assert.DoesNotContain(t.In, p => p.Id == gone);
        t = t.PairNextRound(new Random(2), Code);
        Assert.Null(t.Current!.TableOf(gone));
        Assert.Throws<InvalidOperationException>(() => t.StartRound(T0.AddHours(2)).Restore(gone));
    }

    [Fact]
    public void A_replaced_players_penalties_at_the_table_count_for_them_while_the_round_is_played_too()
    {
        var t = Missing(Rules(TournamentFormat.RoundRobinThenElimination) with { Qualifiers = 4 }, out var gone, out var substitute).StartRound(T0);
        var other = t.Current!.Tables[0].Seats[1];
        var game = GameSession.StartSeated(Guid.NewGuid(), t.CurrentGame.ToSettings(), [.. t.Current.Tables[0].Seats.Select(t.NameOf)], T0)
            .ApplyAdjustment(0, AdjustmentPayment.DeductAtEnd, 20000, null, AdjustmentReason.FalseWin, null, T0)
            .ApplyAdjustment(1, AdjustmentPayment.DeductAtEnd, 1000, null, AdjustmentReason.Conduct, null, T0)
            .ChangeSeat(0, new(gone, "Gone"), substitute);
        t = t.Replace(gone, substitute, 5000, false);
        game = SessionSnapshot.FromJson(SessionSnapshot.From(game).ToJson()).ToSession();
        Assert.Equal([0, -1000, 0, 0], game.Penalties.ToArray());

        var live = LiveTable.Of(1, game);
        Assert.Equal([0, -10, 0, 0], live.Points!);
        Assert.Equal(20000, t.Current!.EarlierPenalty(t.Current.ReplacementOf(gone)!, [live]));
        Assert.Equal(7, t.AdvancingOf(other, [live])!.Place); // ahead of the replaced player only
        t = t.FinishRound(new Dictionary<int, TableResult> { [1] = TableResult.Of(game), [2] = Result(0, 0, 0, 0) }, T0.AddHours(1));
        Assert.Equal(-250, t.Standings().Single(r => r.Player == gone).Total);
        Assert.Equal(20000, t.Current!.EarlierPenalty(t.Current.ReplacementOf(gone)!));
    }

    [Fact]
    public void A_replaced_player_does_not_go_on_by_place_ahead_of_those_who_played()
    {
        var rules = Rules(TournamentFormat.Elimination) with { Elimination = EliminationRule.RoundPlacing, AdvancePerTable = 2 };
        var t = Missing(rules, out var gone, out var substitute).StartRound(T0).Replace(gone, substitute, 0, false);
        Assert.Null(t.AdvancingOf(gone, []));
        t = t.FinishRound(new Dictionary<int, TableResult> { [1] = Result(400, 100, -100, -400), [2] = Result(390, 110, -110, -390) }, T0.AddHours(1));
        Assert.Contains(gone, t.Current!.Out);
        Assert.Equal(4, t.In.Count);
    }

    private static Dictionary<int, TableResult> Results(Tournament t) => t.Current!.Tables.ToDictionary(x => x.Number, _ => Result(400, 100, -100, -400));

    [Fact]
    public void A_disqualified_player_comes_last_whatever_they_scored()
    {
        var t = Missing(Rules(TournamentFormat.RoundRobin), out var leader, out var substitute).StartRound(T0);
        t = t.FinishRound(Results(t), T0.AddHours(1));
        Assert.Equal(1, t.Standings().Single(r => r.Player == leader).Rank);
        t = t.PairNextRound(new Random(2), Code).StartRound(T0.AddHours(2)).Replace(leader, substitute, 0, true);
        t = t.FinishRound(Results(t), T0.AddHours(3));
        Assert.Equal((8, leader, 400), (t.Standings()[^1].Rank, t.Standings()[^1].Player, t.Standings()[^1].Total));
    }

    [Fact]
    public void Drawing_again_keeps_waiting_for_the_missing_player()
    {
        var t = Missing(Rules(TournamentFormat.RoundRobin), out var gone, out _).WaitFor(1, 12).PairAgain(new Random(5), Code);
        Assert.Equal(new Absence(1, 12), Assert.Single(t.Current!.Awaited));
        t = t.StartRound(T0);
        Assert.Empty(t.FinishRound(Results(t), T0.AddHours(1)).ReopenRound().Current!.Awaited); // they came, or it doesn't matter any more
    }

    [Fact]
    public void Nobody_waits_for_a_replacement_player_once_the_player_is_back()
    {
        var t = Missing(Rules(TournamentFormat.RoundRobin), out var gone, out var substitute).StartRound(T0);
        t = t.Replace(gone, substitute, 0, false).WaitFor(substitute, 5).PutBack(gone);
        Assert.Empty(t.Current!.Absences);
    }

    [Fact]
    public void A_big_hand_belongs_to_the_player_who_won_it_whoever_has_the_seat_since()
    {
        var t = Missing(Rules(TournamentFormat.RoundRobin) with { Showcase = new() { DuringRounds = true } }, out var gone, out var substitute).StartRound(T0);
        var game = GameSession.StartSeated(Guid.NewGuid(), (JapaneseSettings)t.CurrentGame.ToSettings() with { AllowNegativeScores = true }, [.. t.Current!.Tables[0].Seats.Select(t.NameOf)], T0);
        var first = game.Players[0];
        var (hana, ivo) = (new FormerPlayer(substitute, "Hana"), new FormerPlayer(99, "Ivo"));
        void Win(int han) => game = game.RecordRiichiWin(0, null, new RiichiValue(han, 30), [], T0);
        IEnumerable<string> Winners() => Enumerable.Range(0, game.Hands.Count).Select(i => game.PlayersAt(i)[0]);
        IEnumerable<int> Shown() => t.HandsToShow(table => table.Number == 1 ? BigHands.Of(game) : []).Select(h => h.Player);

        // Replaced by Hana before their first hand, back, and then replaced again; Hana by Ivo, and Ivo undone.
        game = game.ChangeSeat(0, new(gone, first), substitute).ChangeSeat(0, hana, gone);
        Assert.Empty(game.SeatChanges);
        Win(13);
        game = game.ChangeSeat(0, new(gone, first), substitute);
        Win(11);
        game = game.ChangeSeat(0, hana, 99).ChangeSeat(0, ivo, gone);
        Win(8);
        Assert.Equal([first, "Hana", first], Winners());
        Assert.Equal([gone, substitute, gone], Shown());

        // It is saved, and a hand put right by a judge is still its player's.
        game = SessionSnapshot.FromJson(SessionSnapshot.From(game).ToJson()).ToSession().UndoLastHand().UndoLastHand();
        Win(12);
        Assert.Equal([first, "Hana"], Winners());

        // Taken back before the seat changes again: played over by whoever comes then.
        game = game.UndoLastHand().ChangeSeat(0, new(gone, first), 99);
        Win(12);
        Assert.Equal((gone, null), (game.FormerAt(0, 0)!.Id, game.FormerAt(0, 1)));
    }

    [Fact]
    public void Replacement_players_fill_the_last_table_when_fewer_than_four_are_left()
    {
        var t = Make(4, Rules(TournamentFormat.RoundRobin)).AddSubstitutes(["Spare"], Code).PairNextRound(new Random(1), Code).StartRound(T0);
        t = t.Replace(1, 5, 0, true);
        t = t.FinishRound(Results(t), T0.AddHours(1));
        Assert.True(t.CanFillTable);
        Assert.Contains(5, t.PairNextRound(new Random(2), Code).Current!.Tables.Single().Seats);

        var alone = t.Remove(5);
        Assert.False(alone.CanFillTable);
        Assert.Throws<InvalidOperationException>(() => alone.PairNextRound(new Random(2), Code));
    }

    [Fact]
    public void A_full_tournament_still_takes_replacement_players()
    {
        var t = Make(Tournament.MaxPlayers, Rules(TournamentFormat.RoundRobin));
        Assert.Throws<InvalidOperationException>(() => t.AddPlayers(["One more"], Code));
        t = t.AddSubstitutes([.. Enumerable.Range(1, Tournament.MaxSubstitutes).Select(i => $"S{i}")], Code);
        Assert.Throws<InvalidOperationException>(() => t.AddSubstitutes(["One more"], Code));

        // Whoever has left makes room, and can't come back once it is taken.
        t = t.PairNextRound(new Random(1), Code).StartRound(T0).Replace(1, 161, 0, false);
        t = t.FinishRound(Results(t), T0.AddHours(1)).Remove(161).AddSubstitutes(["One more"], Code);
        Assert.Throws<InvalidOperationException>(() => t.Restore(161));
    }

    [Theory]
    [InlineData(TournamentFormat.RoundRobin, 1, true, false)]
    [InlineData(TournamentFormat.RoundRobin, 2, false, false)]
    [InlineData(TournamentFormat.RoundRobinThenElimination, 1, false, true)]
    [InlineData(TournamentFormat.Elimination, 1, false, true)]
    public void A_replaced_player_is_told_of_a_next_round_only_when_there_is_one(TournamentFormat format, int rounds, bool last, bool goOut)
    {
        var t = Missing(Rules(format) with { Rounds = rounds }, out _, out _);
        Assert.Equal((last, goOut), (t.IsLastRound, t.PlayersGoOut));
    }
}
