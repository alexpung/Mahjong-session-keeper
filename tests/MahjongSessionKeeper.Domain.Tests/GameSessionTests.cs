using MahjongSessionKeeper.Domain.Rules;
using MahjongSessionKeeper.Domain.Rules.ZungJung;
using MahjongSessionKeeper.Domain.Sessions;

namespace MahjongSessionKeeper.Domain.Tests;

public class GameSessionTests
{
    private static readonly string[] Names = ["Ann", "Ben", "Cat", "Dan"];
    private static readonly DateTimeOffset T0 = DateTimeOffset.UnixEpoch;

    private static GameSession NewSession(ZungJungSettings? settings = null, int seed = 1) =>
        GameSession.Start(settings ?? ZungJungSettings.Default, Names, new Random(seed), T0);

    [Fact]
    public void Start_seats_every_player_once_in_random_order()
    {
        var orders = Enumerable.Range(0, 20).Select(seed => string.Join(",", NewSession(seed: seed).Players)).ToHashSet();
        foreach (var order in orders)
            Assert.Equal(Names.Order(), order.Split(',').Order());
        Assert.True(orders.Count > 1, "Different seeds should give different seatings.");
    }

    [Fact]
    public void Start_trims_names_and_everyone_starts_with_the_starting_score()
    {
        var s = GameSession.Start(ZungJungSettings.Default with { StartingScore = 500 }, [" Ann ", "Ben", "Cat", "Dan"], new Random(3), T0);
        Assert.Contains("Ann", s.Players);
        Assert.Equal([500, 500, 500, 500], s.Scores.ToArray());
        Assert.Equal(0, s.DealerSeat);
        Assert.Equal(Wind.East, s.SeatWind(0));
        Assert.Equal(Wind.North, s.SeatWind(3));
    }

    [Theory]
    [InlineData(new[] { "Ann", "Ben", "Cat" }, "exactly 4")]
    [InlineData(new[] { "Ann", "", "Cat", "Dan" }, "every player")]
    [InlineData(new[] { "Ann", "ann", "Cat", "Dan" }, "different name")]
    public void Invalid_names_are_reported(string[] names, string expected)
    {
        Assert.Contains(GameSession.ValidateNames(names), e => e.Contains(expected));
        Assert.Throws<ArgumentException>(() => GameSession.Start(ZungJungSettings.Default, names, new Random(1), T0));
    }

    [Fact]
    public void Win_applies_payout_and_deal_passes()
    {
        var s = NewSession().RecordWin(winner: 2, selfDrawn: false, discarder: 0, handValue: 40, ["Mixed One-Suit"], T0);
        Assert.Equal([1000 - 70, 1000 - 25, 1000 + 120, 1000 - 25], s.Scores.ToArray());
        Assert.Equal(1, s.DealerSeat);
        Assert.Equal(Wind.East, s.SeatWind(1));
        Assert.Equal(Wind.North, s.SeatWind(0));
    }

    [Fact]
    public void Self_drawn_win_everyone_pays()
    {
        var s = NewSession().RecordWin(1, selfDrawn: true, discarder: null, 30, [], T0);
        Assert.Equal([970, 1090, 970, 970], s.Scores.ToArray());
    }

    [Fact]
    public void Draw_changes_no_score_but_passes_the_deal()
    {
        var s = NewSession().RecordDraw(T0);
        Assert.Equal([1000, 1000, 1000, 1000], s.Scores.ToArray());
        Assert.Equal(1, s.DealerSeat);
    }

    [Fact]
    public void Undo_removes_the_last_hand()
    {
        var s = NewSession().RecordWin(0, true, null, 10, [], T0).RecordDraw(T0).UndoLastHand();
        Assert.Single(s.Hands);
        Assert.Equal([1030, 990, 990, 990], s.Scores.ToArray());
        Assert.Equal(1, s.DealerSeat);
        Assert.Same(NewSession().UndoLastHand().Hands, NewSession().UndoLastHand().Hands);
    }

    [Fact]
    public void Round_limit_ends_the_session_after_all_hands()
    {
        var s = NewSession(ZungJungSettings.Default with { Length = new RoundLimit(1) });
        for (var i = 0; i < 4; i++)
        {
            Assert.False(s.IsOver);
            s = s.RecordDraw(T0);
        }
        Assert.True(s.IsOver);
        Assert.Contains("1 round", s.EndReason);
        Assert.Throws<InvalidOperationException>(() => s.RecordDraw(T0));
    }

    [Fact]
    public void Round_number_advances_every_four_hands()
    {
        var s = NewSession();
        for (var i = 0; i < 5; i++) s = s.RecordDraw(T0);
        Assert.Equal(1, s.RoundNumber);
        Assert.Equal(1, s.DealerSeat);
    }

    [Fact]
    public void Time_limit_lets_the_current_hand_finish_then_ends()
    {
        var s = NewSession(ZungJungSettings.Default with { Length = new TimeLimit(60) });
        var late = T0.AddMinutes(61);
        Assert.False(s.IsLastHand(T0.AddMinutes(59)));
        Assert.True(s.IsLastHand(late));
        Assert.False(s.IsOver);
        s = s.RecordDraw(late);
        Assert.True(s.IsOver);
        Assert.Contains("time limit", s.EndReason);
    }

    [Fact]
    public void Negative_score_ends_the_session_only_when_not_allowed()
    {
        var strict = ZungJungSettings.Default with { StartingScore = 50, AllowNegativeScores = false };
        var s = NewSession(strict).RecordWin(0, false, 1, 40, [], T0); // discarder pays 25 + 3 × 15 = 70
        Assert.Equal(-20, s.Scores[1]);
        Assert.True(s.IsOver);
        Assert.Contains("below zero", s.EndReason);

        var lenient = NewSession(strict with { AllowNegativeScores = true }).RecordWin(0, false, 1, 40, [], T0);
        Assert.False(lenient.IsOver);
    }

    [Fact]
    public void Self_drawn_win_with_a_discarder_is_rejected()
    {
        Assert.Throws<ArgumentException>(() => NewSession().RecordWin(0, true, 1, 10, [], T0));
    }

    [Fact]
    public void Discard_win_needs_a_discarder_only_when_payment_depends_on_it()
    {
        Assert.Throws<ArgumentException>(() => NewSession().RecordWin(0, false, null, 10, [], T0));

        var equal = NewSession(ZungJungSettings.Default with { DiscardPayout = DiscardPayout.EveryonePaysSame })
            .RecordWin(0, false, null, 10, [], T0);
        Assert.Equal([1030, 990, 990, 990], equal.Scores.ToArray());
    }

    [Fact]
    public void Ending_early_is_over_until_undone()
    {
        var played = NewSession().RecordWin(0, true, null, 10, [], T0);
        var ended = played.EndNow(T0.AddMinutes(30));
        Assert.True(ended.IsOver);
        Assert.Equal("The session was ended early.", ended.EndReason);
        Assert.Equal(T0.AddMinutes(30), ended.EndedEarlyAt);
        Assert.Throws<InvalidOperationException>(() => ended.RecordDraw(T0));
        Assert.Same(ended, ended.EndNow(T0.AddHours(1)));

        var reopened = ended.UndoLastHand();
        Assert.False(reopened.IsOver);
        Assert.Empty(reopened.Hands);
        Assert.False(NewSession().EndNow(T0).UndoLastHand().IsOver);
    }

    private static GameSession Draws(GameSession s, int count)
    {
        for (var i = 0; i < count; i++) s = s.RecordDraw(T0.AddMinutes(i + 1));
        return s;
    }

    [Fact]
    public void Rounds_can_be_cut_to_the_round_in_play_and_no_further()
    {
        var s = Draws(NewSession(ZungJungSettings.Default with { Length = new RoundLimit(4) }), 5); // South 2
        Assert.Equal(2, s.FewestRounds);

        var cut = s.ChangeRounds(2);
        Assert.Equal(new RoundLimit(2), cut.Settings.Length);
        Assert.False(cut.IsOver);
        Assert.Equal("All 2 rounds have been played.", Draws(cut, 3).EndReason);
        Assert.Throws<ArgumentOutOfRangeException>(() => s.ChangeRounds(1));
        Assert.Throws<ArgumentOutOfRangeException>(() => s.ChangeRounds(RoundLimit.MaxRounds + 1));

        // Longer again, and the start of a round counts as that round being in play.
        Assert.Equal(new RoundLimit(3), cut.ChangeRounds(3).Settings.Length);
        Assert.Equal(new RoundLimit(16), cut.ChangeRounds(16).Settings.Length);
        Assert.Equal(3, Draws(s, 3).FewestRounds);
        Assert.Equal(1, NewSession().FewestRounds);
    }

    [Fact]
    public void A_long_session_runs_past_the_fourth_round()
    {
        var s = Draws(NewSession(ZungJungSettings.Default with { Length = new RoundLimit(4) }), 15).ChangeRounds(8);
        s = Draws(s, 1); // hand 16 done: round 5 begins, and seat 0 deals again
        Assert.False(s.IsOver);
        Assert.Equal(4, s.RoundNumber);
        Assert.Equal(0, s.DealerSeat);
        Assert.Equal(5, s.FewestRounds);
        Assert.False(Draws(s, 15).IsOver);
        Assert.Equal("All 8 rounds have been played.", Draws(s, 16).EndReason);
    }

    [Fact]
    public void Rounds_cant_change_in_a_timed_or_finished_session()
    {
        Assert.Throws<InvalidOperationException>(() => NewSession(ZungJungSettings.Default with { Length = new TimeLimit(60) }).ChangeRounds(2));
        Assert.Throws<InvalidOperationException>(() => NewSession().EndNow(T0).ChangeRounds(4));
    }

    [Fact]
    public void A_timed_session_can_be_given_a_new_end()
    {
        var s = NewSession(ZungJungSettings.Default with { Length = new TimeLimit(60) }).RecordDraw(T0.AddMinutes(20));
        Assert.Equal(T0.AddMinutes(60), s.Deadline);
        var now = T0.AddMinutes(30);

        var later = s.SetDeadline(T0.AddMinutes(75), now);
        Assert.Equal(T0.AddMinutes(75), later.Deadline);
        Assert.False(later.IsLastHand(T0.AddMinutes(70)));
        Assert.True(later.IsLastHand(T0.AddMinutes(75)));

        // Ending now makes the hand in play the last one; the end can't go back before now.
        var lastHand = s.SetDeadline(now, now);
        Assert.True(lastHand.IsLastHand(now));
        Assert.False(lastHand.IsOver);
        Assert.True(lastHand.RecordDraw(now.AddMinutes(5)).IsOver);
        Assert.Throws<ArgumentOutOfRangeException>(() => s.SetDeadline(now.AddMinutes(-1), now));
        Assert.Throws<ArgumentOutOfRangeException>(() => s.SetDeadline(s.LatestDeadline.AddMinutes(1), now));
        Assert.Equal(s.LatestDeadline, s.SetDeadline(s.LatestDeadline, now).Deadline);

        // Undoing a hand keeps the new end.
        Assert.Equal(T0.AddMinutes(75), later.UndoLastHand().Deadline);
    }

    [Fact]
    public void A_round_limited_session_has_no_end_time_to_set() =>
        Assert.Throws<InvalidOperationException>(() => NewSession().SetDeadline(T0.AddMinutes(30), T0));
}
