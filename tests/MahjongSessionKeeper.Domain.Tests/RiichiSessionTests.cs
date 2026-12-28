using MahjongSessionKeeper.Domain.Rules;
using MahjongSessionKeeper.Domain.Rules.Japanese;
using MahjongSessionKeeper.Domain.Sessions;

namespace MahjongSessionKeeper.Domain.Tests;

public class RiichiSessionTests
{
    private static readonly string[] Names = ["Ann", "Ben", "Cat", "Dan"];
    private static readonly DateTimeOffset T0 = DateTimeOffset.UnixEpoch;
    private static readonly bool[] Nobody = [false, false, false, false];

    private static GameSession New(JapaneseSettings? settings = null) =>
        GameSession.Start(settings ?? JapaneseSettings.Default, Names, new Random(1), T0);

    private static GameSession Win(GameSession s, int winner, int? discarder, int han = 1, int fu = 30) =>
        s.RecordRiichiWin(winner, discarder, new RiichiValue(han, fu), ["Riichi"], T0);

    [Fact]
    public void Everyone_starts_at_25000_in_East_1()
    {
        var s = New();
        Assert.Equal([25000, 25000, 25000, 25000], s.Scores.ToArray());
        Assert.Equal(new HandPosition(0, 0), s.Position);
    }

    [Fact]
    public void Dealer_keeps_the_deal_after_winning_and_honba_adds_300()
    {
        var s = Win(New(), 0, 1, han: 2); // dealer 2 han 30 fu ron: 2,900
        Assert.Equal(new HandPosition(0, 0, Honba: 1), s.Position);
        Assert.Equal([27900, 22100, 25000, 25000], s.Scores.ToArray());

        s = Win(s, 2, 1); // 1,000 + 300 honba; the deal passes, honba back to 0
        Assert.Equal([27900, 20800, 26300, 25000], s.Scores.ToArray());
        Assert.Equal(new HandPosition(0, 1), s.Position);
    }

    [Fact]
    public void Riichi_sticks_go_to_the_next_winner()
    {
        var s = New().ToggleRiichi(1).ToggleRiichi(3);
        Assert.Equal(2, s.Pot);
        Assert.Equal([25000, 24000, 25000, 24000], s.Scores.ToArray());

        // Exhaustive draw: Ben and Dan ready (in riichi), Ann the dealer not: the deal passes, honba 1, sticks stay.
        s = s.RecordRiichiDraw(Nobody, abortive: false, T0);
        Assert.Equal([23500, 25500, 23500, 25500], s.Scores.ToArray());
        Assert.Equal(new HandPosition(0, 1, Honba: 1, Pot: 2), s.Position);

        // Cat wins by tsumo 1 han 30 fu: 300/500 + 100 honba each, and the two sticks.
        s = s.RecordRiichiWin(2, null, new RiichiValue(1, 30), ["Menzen Tsumo"], T0);
        Assert.Equal([23100, 24900, 26900, 25100], s.Scores.ToArray());
        Assert.Equal(0, s.Pot);
        Assert.Equal(100000, s.Scores.Sum());
    }

    [Fact]
    public void Undo_puts_the_riichi_back()
    {
        var s = New().ToggleRiichi(2);
        var after = s.RecordDraw(T0);
        Assert.False(after.PendingRiichi[2]);
        Assert.True(after.UndoLastHand().PendingRiichi[2]);
    }

    [Fact]
    public void Abortive_draw_keeps_the_dealer()
    {
        var s = New().RecordRiichiDraw(Nobody, abortive: true, T0);
        Assert.Equal(new HandPosition(0, 0, Honba: 1), s.Position);
        Assert.Equal([25000, 25000, 25000, 25000], s.Scores.ToArray());
    }

    [Fact]
    public void East_only_game_ends_after_four_dealers_with_uma_and_oka()
    {
        var s = New(JapaneseSettings.Default with { Length = new RoundLimit(JapaneseSettings.EastOnly) });
        s = Win(s, 1, 0, han: 4); // 7,700 from Ann
        s = Win(s, 2, 3);
        s = Win(s, 3, 1);
        Assert.False(s.IsOver);
        s = Win(s, 1, 2); // Dan (seat 3) is dealer; Ben wins: the deal passes the end of East
        Assert.True(s.IsOver);
        Assert.Equal("The East round is over.", s.EndReason);

        var points = s.FinalPoints!.Value;
        Assert.Equal(0, points.Sum());
        var first = s.Placings[0];
        Assert.Equal(1, first);
        // (score − 30,000) / 1,000 + 20 uma + 20 oka
        Assert.Equal((s.Scores[1] - 30000) / 100 + 200 + 200, points[1]);
    }

    [Fact]
    public void Below_zero_ends_the_game()
    {
        var s = Win(New(), 0, 1, han: 13); // dealer yakuman: 48,000
        Assert.True(s.IsOver);
        Assert.Equal("A player's score went below zero.", s.EndReason);
    }

    [Fact]
    public void Dealer_in_first_place_ends_the_last_hand()
    {
        var s = New(JapaneseSettings.Default with { Length = new RoundLimit(JapaneseSettings.EastOnly) });
        s = Win(s, 1, 0); s = Win(s, 2, 0); s = Win(s, 3, 0);
        Assert.Equal(3, s.DealerSeat);
        s = Win(s, 3, 0, han: 4); // the dealer wins and leads
        Assert.True(s.IsOver);
        Assert.Equal("The dealer finished the last hand in first place.", s.EndReason);

        var on = New(JapaneseSettings.Default with { Length = new RoundLimit(JapaneseSettings.EastOnly), DealerMayEndInLead = false });
        on = Win(on, 1, 0); on = Win(on, 2, 0); on = Win(on, 3, 0); on = Win(on, 3, 0, han: 4);
        Assert.False(on.IsOver);
    }

    private static GameSession AfterEast(bool everyoneLevel)
    {
        // East only; three hands to reach the last one with everyone below 30,000.
        var s = GameSession.StartSeated(Guid.NewGuid(), JapaneseSettings.For(RiichiPreset.Tenhou) with { Length = new RoundLimit(JapaneseSettings.EastOnly) }, Names, T0);
        for (var i = 0; i < 3; i++) s = s.RecordRiichiDraw(Nobody, abortive: false, T0);
        return everyoneLevel ? s.RecordRiichiDraw(Nobody, abortive: false, T0) : s;
    }

    [Fact]
    public void In_the_extra_round_a_dealer_who_keeps_the_deal_plays_on_unless_first()
    {
        var s = AfterEast(everyoneLevel: true);
        Assert.Equal((1, 0), (s.Position.Round, s.DealerSeat));

        var ben = s.RecordRiichiWin(1, 2, new RiichiValue(5, 30), ["Riichi"], T0);
        Assert.True(ben.IsOver); // the dealer lost the deal
        // The dealer is ready and keeps the deal; Ben is then ahead with more than 30,000.
        var kept = s.RecordRiichiDraw([true, false, false, false], abortive: false, T0)
            .ApplyAdjustment(1, AdjustmentPayment.GainsPoints, 9000, null, AdjustmentReason.ScoreCorrection, null, T0);
        Assert.False(kept.IsOver);
        Assert.True(kept.RecordRiichiDraw(Nobody, abortive: false, T0).IsOver); // now the deal passes
        // The dealer passes Ben, and has the points.
        Assert.True(kept.RecordRiichiWin(0, 1, new RiichiValue(4, 30), ["Riichi"], T0).IsOver);
        // First, but short of 30,000.
        Assert.False(AfterEast(everyoneLevel: true).RecordRiichiWin(0, 1, new RiichiValue(1, 30), ["Riichi"], T0).IsOver);
    }

    [Fact]
    public void In_the_last_hand_only_a_dealer_in_first_place_with_enough_points_ends_it()
    {
        var s = AfterEast(everyoneLevel: false);
        Assert.Equal((0, 3), (s.Position.Round, s.DealerSeat));
        Assert.False(s.RecordRiichiWin(3, 1, new RiichiValue(1, 30), ["Riichi"], T0).IsOver);
        Assert.True(s.RecordRiichiWin(3, 1, new RiichiValue(4, 30), ["Riichi"], T0).IsOver);
        // Someone else has 40,000 and the dealer keeps the deal.
        var other = s.ApplyAdjustment(1, AdjustmentPayment.GainsPoints, 15000, null, AdjustmentReason.ScoreCorrection, null, T0);
        Assert.False(other.RecordRiichiDraw([false, false, false, true], abortive: false, T0).IsOver);
        Assert.True(other.RecordRiichiDraw(Nobody, abortive: false, T0).IsOver);
    }

    [Fact]
    public void Three_wins_on_one_discard_are_an_abortive_draw()
    {
        var s = GameSession.StartSeated(Guid.NewGuid(), JapaneseSettings.For(RiichiPreset.Tenhou), Names, T0).ToggleRiichi(1).ToggleRiichi(3);
        Assert.Null(Win(s, 1, 3).ThirdRonWinner);
        var two = Win(s, 1, 3).RecordRiichiWin(0, 3, new RiichiValue(1, 30), ["Riichi"], T0, sameDiscard: true);
        Assert.False(two.CanAddRonWinner);
        Assert.Equal(2, two.ThirdRonWinner);
        Assert.Throws<InvalidOperationException>(() => two.RecordRiichiWin(2, 3, new RiichiValue(1, 30), ["Riichi"], T0, sameDiscard: true));

        var draw = WinDeclaration.ThirdRon(two).ApplyTo(two, 2, two.LastHandStart, T0);
        Assert.True(Assert.IsType<DrawRecord>(Assert.Single(draw.Hands)).Abortive);
        Assert.Equal([25000, 24000, 25000, 24000], draw.Scores.ToArray());
        Assert.Equal(new HandPosition(0, 0, Honba: 1, Pot: 2), draw.Position);
        Assert.Throws<InvalidOperationException>(() => WinDeclaration.ThirdRon(two).ApplyTo(two, 1, two.LastHandStart, T0));

        // Where all three win, nothing changes.
        Assert.True(DoubleRon(JapaneseSettings.For(RiichiPreset.MahjongSoul)).CanAddRonWinner);
    }

    [Fact]
    public void A_third_win_reopens_a_game_the_second_ended()
    {
        var s = GameSession.StartSeated(Guid.NewGuid(), JapaneseSettings.For(RiichiPreset.Tenhou), Names, T0);
        s = Win(s, 1, 3).RecordRiichiWin(0, 3, new RiichiValue(0, 0, 1), ["Kokushi"], T0, sameDiscard: true);
        Assert.True(s.IsOver);
        Assert.Equal(2, s.ThirdRonWinner);
        Assert.False(s.RecordTripleRonDraw().IsOver);
    }

    [Fact]
    public void A_correction_has_to_be_taken_back_before_the_hand_changes()
    {
        var win = new WinDeclaration { Discarder = 3, Han = 1, Fu = 30, Patterns = ["Riichi"], Riichi = true };
        GameSession Corrected(GameSession s) => s.ApplyAdjustment(1, AdjustmentPayment.LosesPoints, 1500, null, AdjustmentReason.ScoreCorrection, null, T0);
        var one = Win(GameSession.StartSeated(Guid.NewGuid(), JapaneseSettings.For(RiichiPreset.Tenhou), Names, T0), 1, 3);
        var two = one.RecordRiichiWin(0, 3, new RiichiValue(1, 30), ["Riichi"], T0, sameDiscard: true);

        var s = Saved(Corrected(one));
        Assert.True(s.CorrectedSinceLastHand);
        Assert.False(s.CanAddRonWinner);
        Assert.Contains("corrected", Assert.Throws<InvalidOperationException>(() => win.ApplyTo(s, 0, 0, T0)).Message);
        Assert.Contains("corrected", Assert.Throws<InvalidOperationException>(() => s.UndoLastHand()).Message);
        Assert.Null(Corrected(two).ThirdRonWinner);
        Assert.Throws<InvalidOperationException>(() => WinDeclaration.ThirdRon(two).ApplyTo(Corrected(two), 2, 0, T0));

        // Without it both work again, and the next hand can be played and undone with it.
        Assert.Equal(2, win.ApplyTo(s.RemoveAdjustment(0), 0, 0, T0).Hands.Count);
        Assert.Empty(s.RemoveAdjustment(0).UndoLastHand().Hands);
        var next = Win(s, 2, 0);
        Assert.False(next.CorrectedSinceLastHand);
        Assert.Single(next.UndoLastHand().Hands);
    }

    [Fact]
    public void Penalties_and_corrections_before_the_hand_do_not_stop_an_undo()
    {
        var s = New().ApplyAdjustment(1, AdjustmentPayment.PaysEachDealerDouble, 2000, null, AdjustmentReason.FalseWin, null, T0);
        s = Win(s, 0, 2).ApplyAdjustment(1, AdjustmentPayment.DeductAtEnd, 20000, null, AdjustmentReason.Conduct, null, T0).Warn(2, null, T0);
        Assert.False(s.CorrectedSinceLastHand);
        Assert.Empty(Stick(s, 3).UndoLastHand().Hands);
    }

    [Fact]
    public void Penalty_sticks_after_the_hand_do_not_stop_another_winner()
    {
        // 1,000 points each: seat 1 wins, then puts more into the pool than they had before the hand.
        GameSession First(JapaneseSettings rules) => Win(GameSession.StartSeated(Guid.NewGuid(), rules with { StartingScore = 1000, AllowNegativeScores = false }, Names, T0), 1, 3);
        var win = new WinDeclaration { Discarder = 3, Han = 1, Fu = 30, Patterns = ["Riichi"], Riichi = true };
        Assert.Equal(2, win.ApplyTo(Stick(First(JapaneseSettings.For(RiichiPreset.MahjongSoul)), 1, 2000), 0, 0, T0).Hands.Count);
        var tenhou = First(JapaneseSettings.For(RiichiPreset.Tenhou)).RecordRiichiWin(0, 3, new RiichiValue(1, 30), ["Riichi"], T0, sameDiscard: true);
        var draw = WinDeclaration.ThirdRon(tenhou).ApplyTo(Stick(tenhou, 1, 2000), 2, 0, T0);
        Assert.True(Assert.IsType<DrawRecord>(Assert.Single(draw.Hands)).Abortive);
    }

    [Fact]
    public void Another_winner_entered_after_the_time_is_up_does_not_end_the_game()
    {
        var s = GameSession.StartSeated(Guid.NewGuid(), JapaneseSettings.For(RiichiPreset.MahjongSoul) with { Length = new TimeLimit(60) }, Names, T0);
        s = s.RecordRiichiWin(1, 3, new RiichiValue(1, 30), ["Riichi"], T0.AddMinutes(59));
        s = s.RecordRiichiWin(0, 3, new RiichiValue(1, 30), ["Riichi"], T0.AddMinutes(61), sameDiscard: true);
        Assert.False(s.IsOver);
        Assert.True(s.RecordRiichiWin(1, 3, new RiichiValue(1, 30), ["Riichi"], T0.AddMinutes(62)).IsOver);
    }

    [Fact]
    public void Hands_after_three_wins_on_one_discard_belong_to_whoever_sits_there()
    {
        var s = Win(GameSession.StartSeated(Guid.NewGuid(), JapaneseSettings.For(RiichiPreset.Tenhou), Names, T0), 1, 3)
            .RecordRiichiWin(0, 3, new RiichiValue(1, 30), ["Riichi"], T0, sameDiscard: true)
            .ChangeSeat(0, new(7, "Gone"), 8);
        s = Win(s.RecordTripleRonDraw(), 0, 2);
        Assert.Equal(7, s.FormerAt(0, 0)?.Id);
        Assert.Null(s.FormerAt(0, 1));
    }

    [Fact]
    public void Leftover_sticks_go_to_first_place()
    {
        var s = New(JapaneseSettings.Default with { Length = new RoundLimit(JapaneseSettings.EastOnly), DealerMayEndInLead = false });
        s = Win(s, 1, 0, han: 3); s = Win(s, 2, 0); s = Win(s, 3, 0);
        s = s.ToggleRiichi(2).RecordRiichiDraw([false, false, true, false], abortive: false, T0);
        Assert.True(s.IsOver);
        Assert.Equal(100000, s.Scores.Sum());
    }

    [Fact]
    public void Riichi_sessions_survive_a_snapshot()
    {
        var s = New().ToggleRiichi(1);
        s = s.RecordRiichiDraw([true, false, false, false], abortive: false, T0);
        s = s.RecordRiichiWin(1, 0, new RiichiValue(3, 40), ["Riichi", "Dora ×2"], T0).ToggleRiichi(3);
        var json = SessionSnapshot.From(s).ToJson();
        var back = SessionSnapshot.FromJson(json).ToSession();
        Assert.Equal(s.Scores.ToArray(), back.Scores.ToArray());
        Assert.Equal(s.Position, back.Position);
        Assert.True(back.PendingRiichi[3]);
        Assert.Equal(new RiichiValue(3, 40), ((WinRecord)back.Hands[1]).HanFu);
        Assert.IsType<JapaneseSettings>(back.Settings);
    }

    [Fact]
    public void A_snapshot_with_wrong_sticks_is_rejected()
    {
        var s = New().ToggleRiichi(1).RecordRiichiDraw(Nobody, abortive: false, T0);
        var snap = SessionSnapshot.From(s);
        var bad = snap with { Hands = [snap.Hands[0] with { Riichi = null }] };
        Assert.Throws<FormatException>(() => bad.ToSession());
    }

    private static GameSession DoubleRon(JapaneseSettings settings)
    {
        // An abortive draw first, for one honba; Ben and Dan in riichi; Dan deals in to Ben and then to Ann.
        var s = New(settings).RecordRiichiDraw(Nobody, abortive: true, T0).ToggleRiichi(1).ToggleRiichi(3);
        s = Win(s, 1, 3);
        Assert.True(s.CanAddRonWinner);
        return s.RecordRiichiWin(0, 3, new RiichiValue(1, 30), ["Riichi"], T0, sameDiscard: true);
    }

    [Fact]
    public void Double_ron_pays_both_and_the_sticks_go_to_the_first_in_turn()
    {
        var s = DoubleRon(JapaneseSettings.Default);
        // Ben 1,000; Ann (dealer) 1,500 with the honba (300) and both sticks, as she sits first after Dan.
        Assert.Equal([28800, 25000, 25000, 21200], s.Scores.ToArray());
        Assert.Equal(2, s.LastRonWinners.Count);
        Assert.Equal([3800, 0, 0, -3800], s.LastHandDeltas.ToArray()); // riichi sticks included
        // The dealer won, so she keeps the deal.
        Assert.Equal(new HandPosition(0, 0, Honba: 2), s.Position);

        var undone = s.UndoLastHand();
        Assert.Equal([25000, 27300, 25000, 22700], undone.Scores.ToArray());
    }

    [Fact]
    public void Under_ema_rules_each_winner_is_paid_the_honba_and_takes_back_their_own_stick()
    {
        var s = DoubleRon(JapaneseSettings.Default with { MultipleRon = MultipleRon.AllWinOwnSticksBack });
        Assert.Equal([27800, 26300, 25000, 20900], s.Scores.ToArray());
    }

    [Fact]
    public void Honba_can_go_to_each_winner_with_all_the_sticks_to_the_first_in_turn()
    {
        var s = DoubleRon(JapaneseSettings.Default with { MultipleRon = MultipleRon.AllWinHonbaEach });
        // Ben was in riichi, but Ann takes his stick; Dan pays the 300 honba twice.
        Assert.Equal([28800, 25300, 25000, 20900], s.Scores.ToArray());

        var back = SessionSnapshot.FromJson(SessionSnapshot.From(s).ToJson()).ToSession();
        Assert.Equal(s.Scores.ToArray(), back.Scores.ToArray());
        Assert.Equal(s.Settings.ToString(), back.Settings.ToString());
    }

    [Fact]
    public void Head_bump_rules_allow_one_winner()
    {
        var s = Win(New(JapaneseSettings.Default with { MultipleRon = MultipleRon.HeadBump }), 1, 3);
        Assert.False(s.CanAddRonWinner);
        Assert.Throws<InvalidOperationException>(() =>
            s.RecordRiichiWin(0, 3, new RiichiValue(1, 30), ["Riichi"], T0, sameDiscard: true));
    }

    [Fact]
    public void Double_ron_survives_a_snapshot()
    {
        var s = DoubleRon(JapaneseSettings.Default);
        var back = SessionSnapshot.FromJson(SessionSnapshot.From(s).ToJson()).ToSession();
        Assert.Equal(s.Scores.ToArray(), back.Scores.ToArray());
        Assert.Equal(s.Position, back.Position);
        Assert.True(((WinRecord)back.Hands[^1]).SameDiscard);

        var ema = JapaneseSettings.For(RiichiPreset.Ema);
        var e = New(ema);
        var eback = SessionSnapshot.FromJson(SessionSnapshot.From(e).ToJson()).ToSession();
        Assert.Equal(ema.ToString(), eback.Settings.ToString());
    }

    [Fact]
    public void A_double_ron_is_saved_whatever_hands_came_before()
    {
        var s = New();
        for (var i = 0; i < 4; i++) s = s.RecordRiichiWin(1, null, new RiichiValue(1, 30), [], T0);
        s = s.RecordRiichiWin(1, 0, new RiichiValue(2, 30), [], T0);
        s = s.RecordRiichiWin(2, 0, new RiichiValue(2, 30), [], T0, sameDiscard: true);
        s = s.RecordRiichiWin(3, 0, new RiichiValue(2, 30), [], T0, sameDiscard: true);
        Assert.Equal([false, true, true, true], Enumerable.Range(0, 4).Select(seat => s.HasWon(seat, s.LastHandStart)));
        Assert.False(s.HasWon(1, s.Hands.Count));
        var back = SessionSnapshot.FromJson(SessionSnapshot.From(s).ToJson()).ToSession();
        Assert.Equal(s.Scores.ToArray(), back.Scores.ToArray());

        // Three winners on one discard are the most there can be.
        var snap = SessionSnapshot.From(s);
        Assert.Throws<FormatException>(() => (snap with { Hands = [.. snap.Hands, snap.Hands[^1]] }).ToSession());
    }

    [Theory]
    [InlineData(1, new[] { -330, 350, 50, -150 })] // the winner, still first
    [InlineData(0, new[] { -410, 430, 50, -150 })]
    public void A_penalty_nobody_receives_costs_the_player_and_helps_nobody(int fined, int[] points)
    {
        var s = Win(New(), 1, 0, han: 5); // Ben 33,000, Ann 17,000
        Assert.Equal([-330, 430, 50, -150], s.EndNow(T0).FinalPoints!.Value.ToArray());
        foreach (var payment in new[] { AdjustmentPayment.LosesPoints, AdjustmentPayment.DeductAtEnd })
            Assert.Equal(points, s.ApplyAdjustment(fined, payment, 8000, null, AdjustmentReason.FalseWin, null, T0).EndNow(T0).FinalPoints!.Value.ToArray());
    }

    [Fact]
    public void Sticks_left_on_the_table_go_to_nobody_under_wrc_rules()
    {
        var s = New(JapaneseSettings.For(RiichiPreset.Wrc)).ToggleRiichi(1).RecordRiichiDraw([true, true, true, true], abortive: false, T0).EndNow(T0);
        Assert.Equal([30000, 29000, 30000, 30000], s.Scores.ToArray());
        // The three level on points share the uma of the first three places.
        Assert.Equal([50, -160, 50, 50], s.FinalPoints!.Value.ToArray());
    }

    [Fact]
    public void A_penalty_comes_off_the_result_and_leaves_the_places()
    {
        var s = Win(New(), 1, 0, han: 5); // Ben 33,000, Ann 17,000
        var plain = s.EndNow(T0);
        var fined = s.ApplyAdjustment(1, AdjustmentPayment.DeductAtEnd, 20000, null, AdjustmentReason.FalseWin, null, T0).EndNow(T0);
        Assert.Equal(plain.Scores.ToArray(), fined.Scores.ToArray());
        Assert.Equal(plain.Placings, fined.Placings);
        Assert.Equal([-330, 230, 50, -150], fined.FinalPoints!.Value.ToArray());

        // Points taken off the table's score do count for the place.
        var corrected = s.ApplyAdjustment(1, AdjustmentPayment.LosesPoints, 20000, null, AdjustmentReason.ScoreCorrection, null, T0).EndNow(T0);
        Assert.Equal(1, corrected.Placings[^1]);
    }

    [Fact]
    public void A_riichi_stick_does_not_end_the_game()
    {
        // The last dealer wins but stays 500 behind Ben; Ben's stick then puts the dealer ahead, in the middle of a hand.
        var s = New(JapaneseSettings.Default with { Length = new RoundLimit(JapaneseSettings.EastOnly) });
        s = Win(s, 1, 0); s = Win(s, 2, 0); s = Win(s, 3, 0);
        s = Win(s, 3, 0);
        s = s.ApplyAdjustment(1, AdjustmentPayment.GainsPoints, s.Scores[3] + 500 - s.Scores[1], null, AdjustmentReason.ScoreCorrection, null, T0);
        Assert.False(s.IsOver);
        s = s.ToggleRiichi(1);
        Assert.True(s.Scores[3] > s.Scores[1]);
        Assert.False(s.IsOver);
        Assert.True(Win(s, 1, 0).IsOver);

        // Nor one that takes a player below zero; and it can be taken back.
        var low = New().ApplyAdjustment(2, AdjustmentPayment.LosesPoints, 24500, null, AdjustmentReason.ScoreCorrection, null, T0);
        Assert.False(low.CanAffordRiichi(2));
        Assert.True(low.CanAffordRiichi(1));
        Assert.False(low.ToggleRiichi(2).IsOver);
        Assert.Equal(500, low.ToggleRiichi(2).ToggleRiichi(2).Scores[2]);
        Assert.True(New(JapaneseSettings.For(RiichiPreset.Wrc)).ApplyAdjustment(2, AdjustmentPayment.LosesPoints, 29500, null, AdjustmentReason.ScoreCorrection, null, T0).CanAffordRiichi(2));
    }

    [Fact]
    public void Abortive_draws_can_be_turned_off()
    {
        var s = New(JapaneseSettings.Default with { AbortiveDraws = false });
        Assert.Throws<InvalidOperationException>(() => s.RecordRiichiDraw(Nobody, abortive: true, T0));
    }

    [Fact]
    public void Tied_players_share_their_uma_under_ema_rules()
    {
        var s = New(JapaneseSettings.For(RiichiPreset.Ema));
        s = Win(s, 1, 2); // Ben 31,000, Cat 29,000; Ben deals next
        s = Win(s, 3, 2); // Dan 31,000, Cat 28,000
        Assert.Equal([30000, 31000, 28000, 31000], s.Scores.ToArray());
        // Ben and Dan split 15 + 5 uma; Ann third, Cat fourth.
        Assert.Equal([-50, 110, -170, 110], s.FinalPoints!.Value.ToArray());
    }

    [Fact]
    public void Nagashi_mangan_pays_a_mangan_tsumo_and_counts_as_a_draw()
    {
        // Ann deals; Ben in riichi; Cai makes nagashi mangan; only Ben is ready.
        var s = New().ToggleRiichi(1);
        s = s.RecordRiichiDraw(Nobody, abortive: false, T0, nagashi: [false, false, true, false]);
        // Cai: 4,000 from the dealer, 2,000 from each other; no noten payments; Ben's stick stays on the table.
        Assert.Equal([21000, 22000, 33000, 23000], s.Scores.ToArray());
        Assert.Equal(new HandPosition(0, 1, Honba: 1, Pot: 1), s.Position);

        var back = SessionSnapshot.FromJson(SessionSnapshot.From(s).ToJson()).ToSession();
        Assert.Equal(s.Scores.ToArray(), back.Scores.ToArray());
        Assert.True(((DrawRecord)back.Hands[0]).Nagashi[2]);

        var snap = SessionSnapshot.From(s);
        var forged = snap with { Hands = [snap.Hands[0] with { Deltas = [-2000, -3000, 6000, -2000] }] };
        Assert.Throws<FormatException>(() => forged.ToSession());

        var ema = New(JapaneseSettings.For(RiichiPreset.Ema));
        Assert.Throws<InvalidOperationException>(() => ema.RecordRiichiDraw(Nobody, abortive: false, T0, nagashi: [true, false, false, false]));
    }

    [Fact]
    public void Nagashi_mangan_can_count_as_a_win()
    {
        var rules = JapaneseSettings.Default with { NagashiAsWin = true };
        // One honba first (abortive draw); Ben in riichi; Cai makes nagashi mangan.
        var s = New(rules).RecordRiichiDraw(Nobody, abortive: true, T0).ToggleRiichi(1);
        s = s.RecordNagashiWin(2, T0);
        // 4,000 from the dealer and 2,000 from each other, 100 honba from each, and Ben's stick.
        Assert.Equal([20900, 21900, 34300, 22900], s.Scores.ToArray());
        // A win by a non-dealer: the deal passes and the honba go back to 0.
        Assert.Equal(new HandPosition(0, 1), s.Position);
        Assert.Throws<InvalidOperationException>(() => s.RecordRiichiDraw(Nobody, false, T0, nagashi: [true, false, false, false]));
        Assert.Throws<InvalidOperationException>(() => New().RecordNagashiWin(2, T0));
    }

    private static GameSession Stick(GameSession s, int seat, int points = 1000) =>
        s.ApplyAdjustment(seat, AdjustmentPayment.IntoPool, points, null, AdjustmentReason.WrongCall, null, T0);

    private static GameSession Saved(GameSession s) => SessionSnapshot.FromJson(SessionSnapshot.From(s).ToJson()).ToSession();

    [Fact]
    public void A_penalty_stick_waits_in_the_pool_for_the_next_winner()
    {
        var s = Stick(New(), 1);
        Assert.Equal([25000, 24000, 25000, 25000], s.Scores.ToArray());
        Assert.Equal(1, s.Pot);

        // It stays through a draw, together with a riichi stick, and the next winner takes both.
        s = Saved(s.ToggleRiichi(3).RecordRiichiDraw(Nobody, abortive: true, T0));
        Assert.Equal(2, s.Pot);
        s = Saved(Win(s, 2, 1)); // 1,000 + 300 honba + 2,000
        Assert.Equal([25000, 22700, 28300, 24000], s.Scores.ToArray());
        Assert.Equal(0, s.Pot);
        Assert.Equal(100000, s.Scores.Sum());
    }

    [Fact]
    public void Penalty_sticks_can_be_taken_back_until_someone_wins_them()
    {
        var s = Stick(New(), 1, 2000);
        Assert.Equal(0, s.RemoveAdjustment(0).Pot);
        s = s.RecordRiichiDraw(Nobody, abortive: true, T0);
        Assert.True(s.CanRemoveAdjustment(0));
        s = Win(s, 0, 2);
        Assert.False(s.CanRemoveAdjustment(0));
        Assert.Throws<InvalidOperationException>(() => s.RemoveAdjustment(0));
        Assert.Equal(25000, s.UndoLastHand().RemoveAdjustment(0).Scores[1]);
    }

    [Fact]
    public void A_penalty_after_the_hand_is_back_on_the_table_when_that_hand_is_undone()
    {
        var s = Stick(Win(New(), 2, 0), 1);
        Assert.Equal(1, s.Pot);
        s = Saved(s.UndoLastHand());
        Assert.Equal(1, s.Pot);
        Assert.Equal(27000, Saved(Win(s, 2, 0)).Scores[2]); // 1,000 and the stick
    }

    [Fact]
    public void A_penalty_between_the_winners_of_one_discard_goes_to_the_next_hand()
    {
        var before = Stick(New(), 3);
        var s = Stick(Win(before, 1, 0), 2).RecordRiichiWin(2, 0, new RiichiValue(1, 30), [], T0, sameDiscard: true);
        s = Saved(s);
        Assert.Equal([23000, 27000, 25000, 24000], s.Scores.ToArray()); // Ben, first in turn, takes only Dan's stick
        Assert.Equal(1, s.Pot);
        Assert.True(s.CanRemoveAdjustment(1));
        Assert.Equal(1, Saved(s.UndoLastHand()).Pot);
    }

    [Fact]
    public void Penalty_sticks_left_at_the_end_follow_the_rule_for_riichi_sticks()
    {
        Assert.Equal([26000, 24000, 25000, 25000], Stick(New(), 1).EndNow(T0).Scores.ToArray());
        Assert.Equal([25000, 24000, 25000, 25000], Stick(New(JapaneseSettings.Default with { LeftoverSticksToFirst = false }), 1).EndNow(T0).Scores.ToArray());
    }

    [Fact]
    public void Only_whole_sticks_and_only_in_riichi()
    {
        Assert.Throws<ArgumentException>(() => Stick(New(), 1, 500));
        var zungJung = GameSession.Start(MahjongSessionKeeper.Domain.Rules.ZungJung.ZungJungSettings.Default, Names, new Random(1), T0);
        Assert.Throws<InvalidOperationException>(() => Stick(zungJung, 1));
        var snapshot = SessionSnapshot.From(Stick(New(), 1));
        Assert.Throws<FormatException>(() => (snapshot with { Adjustments = [snapshot.Adjustments![0] with { Deltas = [0, 1000, 0, 0] }] }).ToSession());
        Assert.Throws<FormatException>(() => (snapshot with { Adjustments = [snapshot.Adjustments![0] with { AfterHand = 3 }] }).ToSession());
    }

    [Fact]
    public void A_dead_hand_cannot_win_or_declare_riichi_until_the_hand_is_over()
    {
        var s = New().RuleHandDead(1, "Too few tiles", T0);
        Assert.Equal([25000, 25000, 25000, 25000], s.Scores.ToArray());
        Assert.Throws<InvalidOperationException>(() => Win(s, 1, 0));
        Assert.Throws<InvalidOperationException>(() => s.ToggleRiichi(1));
        Assert.Throws<InvalidOperationException>(() => s.RuleHandDead(1, null, T0));

        // They still pay, and the next hand is a new one.
        var next = Win(s, 2, 1);
        Assert.False(next.HasDeadHand(1));
        Assert.Equal(1, Win(next, 1, 0).Hands.OfType<WinRecord>().Last().Winner);
        // Taken back only by undoing the hand first; played over, the hand is still dead.
        Assert.Throws<InvalidOperationException>(() => next.RemoveAdjustment(0));
        Assert.True(next.UndoLastHand().HasDeadHand(1));
        Assert.False(next.UndoLastHand().RemoveAdjustment(0).HasDeadHand(1));
        Assert.True(SessionSnapshot.FromJson(SessionSnapshot.From(s).ToJson()).ToSession().HasDeadHand(1));
    }

    [Fact]
    public void A_dead_hand_is_not_ready_at_a_draw_even_after_riichi()
    {
        var s = New().ToggleRiichi(1).RuleHandDead(1, null, T0).RecordRiichiDraw([false, true, true, false], abortive: false, T0);
        Assert.Equal([24000, 23000, 28000, 24000], s.Scores.ToArray());
        Assert.Equal(1, s.Pot);
        var saved = SessionSnapshot.From(s);
        Assert.Equal(s.Scores.ToArray(), saved.ToSession().Scores.ToArray());
        // Without the ruling, a player in riichi was ready.
        Assert.Throws<FormatException>(() => (saved with { Adjustments = null }).ToSession());
    }

    [Fact]
    public void A_dead_hand_stays_with_its_hand_when_a_second_ron_is_recorded_or_undone()
    {
        var first = Win(Win(New(), 1, 0), 1, 0); // hand 2
        var s = first.RuleHandDead(3, null, T0); // in hand 3
        RiichiValue value = new(1, 30);
        // Dan's hand was good in hand 2.
        var both = s.RecordRiichiWin(3, 0, value, [], T0, sameDiscard: true);
        Assert.True(both.HasDeadHand(3));
        Assert.True(both.UndoLastHand().HasDeadHand(3));
        Assert.False(Win(both, 2, 0).HasDeadHand(3));

        // Undoing hand 2 itself: it is played over with a good hand, and hand 3 with the dead one.
        var over = s.UndoLastHand();
        Assert.False(over.HasDeadHand(3));
        Assert.True(Win(over, 1, 0).HasDeadHand(3));

        // Dead in the hand that was won: no second ron.
        var dead = Win(New().RuleHandDead(3, null, T0), 1, 0);
        Assert.Throws<InvalidOperationException>(() => dead.RecordRiichiWin(3, 0, value, [], T0, sameDiscard: true));
    }

    [Fact]
    public void A_dead_hand_of_a_hand_taken_back_waits_for_that_hand_when_the_one_before_gets_or_loses_a_second_ron()
    {
        RiichiValue value = new(1, 30);
        // Hand 1 is won, hand 2 too, Dan's hand is dead in hand 3. Then hand 2 is taken back: hand 1 had a second winner.
        var one = Win(New(), 1, 0);
        var over = Win(one, 2, 0).RuleHandDead(3, null, T0).UndoLastHand();
        var both = over.RecordRiichiWin(2, 0, value, [], T0, sameDiscard: true);
        Assert.False(both.HasDeadHand(3)); // hand 2
        Assert.True(Win(both, 1, 0).HasDeadHand(3));
        Assert.False(both.UndoLastHand().HasDeadHand(3));
        Assert.True(Win(both.UndoLastHand(), 1, 0).HasDeadHand(3));

        // The other way round: hand 1's second winner was a mistake.
        var alone = Win(one.RecordRiichiWin(2, 0, value, [], T0, sameDiscard: true), 1, 0).RuleHandDead(3, null, T0).UndoLastHand().UndoLastHand();
        Assert.False(alone.HasDeadHand(3));
        Assert.True(Win(alone, 1, 0).HasDeadHand(3));

        // A riichi of the second winner that the first record missed: hand 1 is worked out again, the rulings stay.
        var late = new WinDeclaration { Discarder = 0, Han = 1, Fu = 30, Riichi = true }.ApplyTo(over, 2, over.LastHandStart, T0);
        Assert.False(late.HasDeadHand(3));
        Assert.True(Win(late, 1, 0).HasDeadHand(3));
    }

}
