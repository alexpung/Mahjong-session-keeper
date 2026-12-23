using MahjongSessionKeeper.Domain.Rules;
using MahjongSessionKeeper.Domain.Rules.ZungJung;
using MahjongSessionKeeper.Domain.Sessions;

namespace MahjongSessionKeeper.Domain.Tests;

public class AdjustmentTests
{
    private static readonly string[] Names = ["Ann", "Ben", "Cat", "Dan"];
    private static readonly DateTimeOffset T0 = DateTimeOffset.UnixEpoch;

    private static GameSession NewSession(ZungJungSettings? settings = null) =>
        GameSession.Start(settings ?? ZungJungSettings.Default, Names, new Random(1), T0);

    [Fact]
    public void Paying_each_player_moves_points_and_the_deal_stays()
    {
        var s = NewSession().ApplyAdjustment(1, AdjustmentPayment.PaysEachPlayer, 30, null, AdjustmentReason.FalseWin, null, T0);
        Assert.Equal([1030, 910, 1030, 1030], s.Scores.ToArray());
        Assert.Equal(0, s.HandNumber);
        Assert.Equal(0, s.DealerSeat);
    }

    [Fact]
    public void Chombo_pays_double_to_or_from_the_dealer()
    {
        var s = NewSession(); // seat 0 deals
        Assert.Equal([1004, 992, 1002, 1002], s.ApplyAdjustment(1, AdjustmentPayment.PaysEachDealerDouble, 2, null, AdjustmentReason.FalseWin, null, T0).Scores.ToArray());
        Assert.Equal([988, 1004, 1004, 1004], s.ApplyAdjustment(0, AdjustmentPayment.PaysEachDealerDouble, 2, null, AdjustmentReason.FalseWin, null, T0).Scores.ToArray());
    }

    [Fact]
    public void Paying_one_player_needs_another_seat()
    {
        var s = NewSession().ApplyAdjustment(0, AdjustmentPayment.PaysOnePlayer, 50, 3, AdjustmentReason.ScoreCorrection, null, T0);
        Assert.Equal([950, 1000, 1000, 1050], s.Scores.ToArray());
        Assert.Throws<ArgumentException>(() => NewSession().ApplyAdjustment(0, AdjustmentPayment.PaysOnePlayer, 50, 0, AdjustmentReason.WrongCall, null, T0));
        Assert.Throws<ArgumentException>(() => NewSession().ApplyAdjustment(0, AdjustmentPayment.PaysOnePlayer, 50, null, AdjustmentReason.WrongCall, null, T0));
    }

    [Fact]
    public void Losing_and_gaining_points_change_one_player()
    {
        var s = NewSession()
            .ApplyAdjustment(2, AdjustmentPayment.LosesPoints, 20, null, AdjustmentReason.Conduct, " slow play ", T0)
            .ApplyAdjustment(3, AdjustmentPayment.GainsPoints, 5, null, AdjustmentReason.ScoreCorrection, null, T0);
        Assert.Equal([1000, 1000, 980, 1005], s.Scores.ToArray());
        Assert.Equal("slow play", s.Adjustments[0].Note);
    }

    [Fact]
    public void A_penalty_is_kept_apart_from_the_scores()
    {
        var s = NewSession().ApplyAdjustment(0, AdjustmentPayment.DeductAtEnd, 200, null, AdjustmentReason.NotenRiichi, null, T0);
        Assert.Equal([1000, 1000, 1000, 1000], s.Scores.ToArray());
        Assert.Equal([-200, 0, 0, 0], s.Penalties.ToArray());
        var over = s.EndNow(T0);
        Assert.Equal([1000, 1000, 1000, 1000], over.Scores.ToArray());
        Assert.Equal([-200, 0, 0, 0], over.Penalties.ToArray());
    }

    [Fact]
    public void A_deduction_at_the_end_does_not_end_a_session_without_negative_scores()
    {
        var s = NewSession(ZungJungSettings.Default with { AllowNegativeScores = false })
            .ApplyAdjustment(0, AdjustmentPayment.DeductAtEnd, 5000, null, AdjustmentReason.FalseWin, null, T0);
        Assert.False(s.IsOver);
        Assert.True(s.ApplyAdjustment(1, AdjustmentPayment.LosesPoints, 5000, null, AdjustmentReason.FalseWin, null, T0).IsOver);
    }

    [Fact]
    public void Other_needs_an_explanation_and_amounts_are_checked()
    {
        var s = NewSession();
        Assert.Throws<ArgumentException>(() => s.ApplyAdjustment(0, AdjustmentPayment.LosesPoints, 5, null, AdjustmentReason.Other, "  ", T0));
        Assert.Throws<ArgumentOutOfRangeException>(() => s.ApplyAdjustment(0, AdjustmentPayment.LosesPoints, 0, null, AdjustmentReason.Conduct, null, T0));
        Assert.Throws<ArgumentException>(() => s.ApplyAdjustment(0, AdjustmentPayment.LosesPoints, 5, null, AdjustmentReason.Conduct, new string('x', 201), T0));
        Assert.Equal("Phone at the table", s.ApplyAdjustment(0, AdjustmentPayment.LosesPoints, 5, null, AdjustmentReason.Other, "Phone at the table", T0).Adjustments[0].Note);
    }

    [Fact]
    public void Removing_an_adjustment_restores_the_scores()
    {
        var s = NewSession().ApplyAdjustment(1, AdjustmentPayment.PaysEachPlayer, 30, null, AdjustmentReason.FalseWin, null, T0);
        Assert.Equal([1000, 1000, 1000, 1000], s.RemoveAdjustment(0).Scores.ToArray());
        Assert.Throws<ArgumentOutOfRangeException>(() => s.RemoveAdjustment(1));
    }

    [Fact]
    public void Adjustments_round_trip_and_are_checked()
    {
        var s = NewSession().RecordDraw(T0)
            .ApplyAdjustment(1, AdjustmentPayment.PaysEachPlayer, 30, null, AdjustmentReason.FalseWin, null, T0)
            .ApplyAdjustment(2, AdjustmentPayment.DeductAtEnd, 100, null, AdjustmentReason.Other, "Left early", T0);
        var json = SessionSnapshot.From(s).ToJson();
        var back = SessionSnapshot.FromJson(json).ToSession();
        Assert.Equal(json, SessionSnapshot.From(back).ToJson());
        Assert.Equal(s.Scores.ToArray(), back.Scores.ToArray());
        Assert.Equal(1, back.Adjustments[0].AfterHand);
        Assert.True(back.Adjustments[1].AtEnd);

        Assert.DoesNotContain("adjustments", SessionSnapshot.From(NewSession()).ToJson());

        var bad = SessionSnapshot.From(s) with { Adjustments = [new AdjustmentSnapshot { Seat = 4, Deltas = [0, 0, 0, 0] }] };
        Assert.Throws<FormatException>(() => bad.ToSession());
        var noNote = SessionSnapshot.From(s) with { Adjustments = [new AdjustmentSnapshot { Reason = AdjustmentReason.Other, Deltas = [0, 0, 0, 0] }] };
        Assert.Throws<FormatException>(() => noNote.ToSession());
    }
}
