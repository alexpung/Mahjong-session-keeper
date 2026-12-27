using MahjongSessionKeeper.Domain.Rules.Japanese;
using MahjongSessionKeeper.Domain.Sessions;

namespace MahjongSessionKeeper.Domain.Tests;

public class DeltaPartsTests
{
    private static readonly DateTimeOffset T0 = DateTimeOffset.UnixEpoch;
    private static readonly RiichiValue Small = new(1, 30);

    /// <summary>One honba and Ann's riichi stick on the table; Ben now deals.</summary>
    private static GameSession OneHonbaOneStick(MultipleRon multipleRon = MultipleRon.AllWin) =>
        GameSession.Start(JapaneseSettings.Default with { MultipleRon = multipleRon }, ["Ann", "Ben", "Cat", "Dan"], new Random(1), T0)
            .ToggleRiichi(0).RecordRiichiDraw([true, false, false, false], false, T0);

    [Fact]
    public void A_draw_splits_ready_payments_from_riichi_sticks()
    {
        var p = OneHonbaOneStick().LastHandParts;
        Assert.Equal([3000, -1000, -1000, -1000], p.Hand.ToArray());
        Assert.Equal([0, 0, 0, 0], p.Honba.ToArray());
        Assert.Equal([-1000, 0, 0, 0], p.Sticks.ToArray());
    }

    [Fact]
    public void A_ron_splits_the_hand_honba_and_sticks()
    {
        var before = OneHonbaOneStick();
        var p = before.ToggleRiichi(2).ToggleRiichi(3).RecordRiichiWin(2, 1, Small, [], T0).LastHandParts;
        Assert.Equal([0, -1000, 1000, 0], p.Hand.ToArray());
        Assert.Equal([0, -300, 300, 0], p.Honba.ToArray());
        Assert.Equal([0, 0, 2000, -1000], p.Sticks.ToArray()); // three on the table, one of them Cat's own
    }

    [Fact]
    public void A_tsumo_shares_the_honba()
    {
        var s = OneHonbaOneStick();
        var p = s.RecordRiichiWin((s.DealerSeat + 1) % 4, null, Small, [], T0).LastHandParts;
        Assert.Equal(300, p.Honba.Max());
        Assert.Equal(3, p.Honba.Count(v => v == -100));
        Assert.Equal(1000, p.Sticks.Sum());
    }

    [Theory]
    [InlineData(MultipleRon.AllWin, 0, 300)]
    [InlineData(MultipleRon.AllWinHonbaEach, 300, 300)]
    [InlineData(MultipleRon.AllWinOwnSticksBack, 300, 300)]
    public void A_double_ron_adds_up_whoever_is_recorded_first(MultipleRon rule, int second, int first)
    {
        foreach (var (a, b) in new[] { (2, 3), (3, 2) })
        {
            var s = OneHonbaOneStick(rule).ToggleRiichi(3).RecordRiichiWin(a, 1, Small, [], T0).RecordRiichiWin(b, 1, Small, [], T0, sameDiscard: true);
            var p = s.LastHandParts;
            Assert.Equal([0, -2000, 1000, 1000], p.Hand.ToArray());
            Assert.Equal([0, -first - second, first, second], p.Honba.ToArray());
            Assert.Equal(rule == MultipleRon.AllWinOwnSticksBack ? [0, 0, 1000, 0] : [0, 0, 2000, -1000], p.Sticks.ToArray());
        }
    }

    [Fact]
    public void The_hand_part_is_always_the_value_of_the_hand()
    {
        var random = new Random(7);
        for (var game = 0; game < 200; game++)
        {
            var s = GameSession.Start(JapaneseSettings.Default with { MultipleRon = MultipleRon.AllWin }, ["Ann", "Ben", "Cat", "Dan"], random, T0);
            for (var hand = 0; hand < 6 && !s.IsOver; hand++)
            {
                for (var seat = 0; seat < 4; seat++)
                    if (random.Next(3) == 0 && s.CanAffordRiichi(seat)) s = s.ToggleRiichi(seat);
                if (random.Next(3) == 0) { s = s.RecordRiichiDraw([.. Enumerable.Range(0, 4).Select(_ => random.Next(2) == 0)], false, T0); continue; }
                var winner = random.Next(4);
                int? discarder = random.Next(2) == 0 ? null : (winner + random.Next(1, 4)) % 4;
                var value = new RiichiValue(random.Next(1, 9), 30);
                var preview = DeltaParts.OfWin(RiichiPoints.BasePoints(value, JapaneseSettings.Default), winner, discarder, s.Position, s.PendingRiichi, (JapaneseSettings)s.Settings);
                s = s.RecordRiichiWin(winner, discarder, value, [], T0);
                var win = (WinRecord)s.Hands[^1];
                var p = s.PartsOf(s.Hands.Count - 1);
                Assert.Equal(win.HandValue, p.Hand[winner]);
                Assert.Equal(win.Deltas.ToArray(), preview.Total);
                Assert.Equal(p.Hand.ToArray(), preview.Hand.ToArray());
                Assert.Equal(p.Honba.ToArray(), preview.Honba.ToArray());
                Assert.Equal(p.Sticks.ToArray(), preview.Sticks.ToArray());
                Assert.Equal(0, p.Hand.Sum());
                Assert.Equal(0, p.Honba.Sum());
            }
        }
    }
}
