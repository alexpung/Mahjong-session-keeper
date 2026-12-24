using MahjongSessionKeeper.Domain.Rules.Japanese;
using MahjongSessionKeeper.Domain.Rules.ZungJung;
using MahjongSessionKeeper.Domain.Sessions;

namespace MahjongSessionKeeper.Domain.Tests;

/// <summary>Wins declared from a player's phone, recorded for the seat and the hand they were declared in.</summary>
public class WinDeclarationTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);
    private static readonly string[] Names = ["Ann", "Ben", "Cai", "Dee"];

    private static GameSession Riichi(MultipleRon multiple = MultipleRon.AllWin) =>
        GameSession.Start(JapaneseSettings.Default with { MultipleRon = multiple }, Names, new Random(1), Now).LetPlayersDeclare(true);

    private static WinDeclaration Ron(int discarder, int han = 2, int fu = 30) => new() { Discarder = discarder, Han = han, Fu = fu };

    [Fact]
    public void A_declared_win_scores_as_one_the_keeper_records()
    {
        var s = Riichi();
        var declared = Ron(0).ApplyTo(s, 1, 0, Now);
        Assert.Equal(s.RecordRiichiWin(1, 0, new RiichiValue(2, 30), [], Now).Scores.AsEnumerable(), declared.Scores.AsEnumerable());
        Assert.True(declared.PlayersDeclare);
    }

    [Fact]
    public void Riichi_in_the_declaration_puts_the_stick_out()
    {
        var after = (Ron(0) with { Riichi = true }).ApplyTo(Riichi(), 1, 0, Now);
        Assert.True(((WinRecord)after.Hands[0]).RiichiSeats[1]);
    }

    [Fact]
    public void A_second_phone_on_the_same_discard_is_a_double_ron()
    {
        var first = Ron(0).ApplyTo(Riichi(), 1, 0, Now);
        var both = Ron(0).ApplyTo(first, 2, 0, Now);
        Assert.Equal([1, 2], both.LastRonWinners.Select(w => w.Winner));
        Assert.Equal(0, both.Scores.Sum() - 100_000);
    }

    [Fact]
    public void A_win_for_a_hand_that_is_over_is_refused()
    {
        var first = Ron(0).ApplyTo(Riichi(), 1, 0, Now);
        Assert.Throws<InvalidOperationException>(() => Ron(3).ApplyTo(first, 2, 0, Now)); // another discard
        Assert.Throws<InvalidOperationException>(() => new WinDeclaration { SelfDrawn = true, Han = 2, Fu = 30 }.ApplyTo(first, 2, 0, Now));
        var bumped = Ron(0).ApplyTo(Riichi(MultipleRon.HeadBump), 1, 0, Now);
        Assert.Throws<InvalidOperationException>(() => Ron(0).ApplyTo(bumped, 2, 0, Now));
    }

    [Fact]
    public void Nonsense_is_refused()
    {
        var s = Riichi();
        Assert.Throws<FormatException>(() => new WinDeclaration { Han = 2, Fu = 30 }.ApplyTo(s, 1, 0, Now)); // neither drawn nor discarded
        Assert.Throws<FormatException>(() => Ron(1).ApplyTo(s, 1, 0, Now)); // from themselves
        Assert.Throws<FormatException>(() => Ron(9).ApplyTo(s, 1, 0, Now));
        Assert.Throws<FormatException>(() => Ron(0, han: 0).ApplyTo(s, 1, 0, Now));
        var zj = GameSession.Start(ZungJungSettings.Default, Names, new Random(1), Now);
        Assert.Throws<FormatException>(() => new WinDeclaration { SelfDrawn = true, HandValue = int.MaxValue }.ApplyTo(zj, 1, 0, Now));
        Assert.Throws<FormatException>(() => new WinDeclaration { SelfDrawn = true, HandValue = -5 }.ApplyTo(zj, 1, 0, Now));
    }

    [Fact]
    public void A_called_draw_is_over_once_the_hand_is_recorded()
    {
        var called = Riichi().CallDraw(true);
        Assert.True(SessionSnapshot.FromJson(SessionSnapshot.From(called).ToJson()).ToSession().DrawCalled);
        Assert.False(called.RecordRiichiDraw([true, false, false, false], false, Now).DrawCalled);
        Assert.False(called.RecordRiichiWin(1, 0, new RiichiValue(2, 30), [], Now).DrawCalled);
        Assert.Throws<InvalidOperationException>(() => GameSession.Start(ZungJungSettings.Default, Names, new Random(1), Now).CallDraw(true));
    }

    /// <summary>
    /// Honba 1 and a stick left on the table; seats 1, 2 and 3 in riichi; seat 0 (the dealer) deals into seats 1 and 2,
    /// 1,000 points each. Seat 1 is first in turn. Phones may declare in either order, and seat 2's riichi may be
    /// known only from their declaration.
    /// </summary>
    [Theory]
    [InlineData(MultipleRon.AllWin, true, true)]
    [InlineData(MultipleRon.AllWin, true, false)]
    [InlineData(MultipleRon.AllWin, false, true)]
    [InlineData(MultipleRon.AllWin, false, false)]
    [InlineData(MultipleRon.AllWinOwnSticksBack, true, true)]
    [InlineData(MultipleRon.AllWinOwnSticksBack, true, false)]
    [InlineData(MultipleRon.AllWinOwnSticksBack, false, true)]
    [InlineData(MultipleRon.AllWinOwnSticksBack, false, false)]
    [InlineData(MultipleRon.AllWinHonbaEach, true, true)]
    [InlineData(MultipleRon.AllWinHonbaEach, true, false)]
    [InlineData(MultipleRon.AllWinHonbaEach, false, true)]
    [InlineData(MultipleRon.AllWinHonbaEach, false, false)]
    public void Honba_and_sticks_of_a_double_ron_from_two_phones(MultipleRon rule, bool firstInTurnDeclaresFirst, bool riichiOnTable)
    {
        // The dealer, in riichi, is ready at a draw: honba 1, one stick left, and 3,000 paid to them.
        var s = Riichi(rule).ToggleRiichi(0).RecordRiichiDraw([true, false, false, false], false, Now).ToggleRiichi(1).ToggleRiichi(3);
        if (riichiOnTable) s = s.ToggleRiichi(2);
        Assert.Equal((1, 1), (s.Position.Honba, s.Position.Pot));
        var start = s.UndoStart();

        var ron = Ron(0, han: 1) with { Riichi = true };
        int[] order = firstInTurnDeclaresFirst ? [1, 2] : [2, 1];
        foreach (var seat in order) s = ron.ApplyTo(s, seat, 1, Now);

        // Tenhou: seat 1 takes the honba (300) and all four sticks. EMA: 300 each, own sticks back, the other two to seat 1.
        // Honba each: 300 each, all four sticks to seat 1.
        int[] expected = rule switch
        {
            MultipleRon.AllWin => [-2300, 1000 + 300 + 4000 - 1000, 1000 - 1000, -1000],
            MultipleRon.AllWinHonbaEach => [-2600, 1000 + 300 + 4000 - 1000, 1000 + 300 - 1000, -1000],
            _ => [-2600, 1000 + 300 + 3000 - 1000, 1000 + 300 + 1000 - 1000, -1000],
        };
        Assert.Equal(expected, s.Scores.Select((x, i) => x - start[i]).ToArray());
        Assert.Equal(100_000, s.Scores.Sum());
        Assert.Equal((0, 0), (s.Position.Honba, s.Position.Pot));
    }
}

file static class Scoring
{
    /// <summary>The scores before the riichi sticks of the hand being played went out.</summary>
    public static int[] UndoStart(this GameSession s) => [.. s.Scores.Select((x, i) => x + (s.PendingRiichi[i] ? 1000 : 0))];
}
