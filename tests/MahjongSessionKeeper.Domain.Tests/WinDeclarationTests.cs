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
}
