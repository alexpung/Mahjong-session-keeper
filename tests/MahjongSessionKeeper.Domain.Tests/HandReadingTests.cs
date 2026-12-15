using MahjongSessionKeeper.Domain.Rules.ZungJung;
using MahjongSessionKeeper.Domain.Rules.ZungJung.Scoring;
using MahjongSessionKeeper.Domain.Sessions;
using MahjongSessionKeeper.Domain.Tiles;

namespace MahjongSessionKeeper.Domain.Tests;

public class HandReadingTests
{
    private static HandReading? Read(string concealed, string winning, bool selfDrawn = false, Meld[]? melds = null) =>
        ZungJungScorer.BestReading(
            new WinningHand(Tile.ParseMany(concealed), melds ?? [], Tile.Parse(winning), selfDrawn, Wind.South),
            ZungJungSettings.Default);

    private static string[] Groups(HandReading r) => [.. r.Groups.Select(g => string.Concat(g.Select(t => t.ToString())))];

    [Fact]
    public void Sets_come_in_order_with_the_pair_last()
    {
        var r = Read("55p234m678s345p567s", "5p")!;
        Assert.Equal(["2m3m4m", "3p4p5p", "5s6s7s", "6s7s8s", "5p5p"], Groups(r));
    }

    [Fact]
    public void Runs_of_three_read_as_triplets_when_that_scores_more()
    {
        // 111 222 333: three concealed triplets (30) and three consecutive triplets (100) beat
        // three identical sequences (120) and all sequences (5).
        var r = Read("111222333m456p99s", "9s")!;
        Assert.Equal(["1m1m1m", "2m2m2m", "3m3m3m", "4p5p6p", "9s9s"], Groups(r));
        Assert.Equal(4, r.WinningGroup);
    }

    [Fact]
    public void Pairs_read_as_sequences_when_that_scores_more()
    {
        // Seven Pairs, or 123 123 456 456 77: two identical sequences twice (60) is worth more.
        var r = Read("112233m445566p77s", "7s")!;
        Assert.Equal(["1m2m3m", "1m2m3m", "4p5p6p", "4p5p6p", "7s7s"], Groups(r));
    }

    [Fact]
    public void Four_in_a_run_read_as_triplets()
    {
        // With a fourth triplet, four concealed triplets and all triplets beat the sequences.
        var r = Read("111222333444m55z", "5z", selfDrawn: true)!;
        Assert.Equal(["1m1m1m", "2m2m2m", "3m3m3m", "4m4m4m", "5z5z"], Groups(r));
    }

    [Fact]
    public void A_triplet_the_winning_discard_completed_holds_the_winning_tile()
    {
        // 777s on the hand's own draws; the discarded Red Dragon made the dragon triplet.
        var r = Read("123m456p777s777z99s", "7z")!;
        Assert.Equal(["1m2m3m", "4p5p6p", "7s7s7s", "7z7z7z", "9s9s"], Groups(r));
        Assert.Equal(3, r.WinningGroup);
    }

    [Fact]
    public void Declared_melds_are_left_out()
    {
        var r = Read("123m456p55s", "5s", melds: [Meld.Pung(Tile.Parse("7z")), Meld.Kong(Tile.Parse("9m"), concealed: true)])!;
        Assert.Equal(["1m2m3m", "4p5p6p", "5s5s"], Groups(r));
        Assert.Equal(2, r.WinningGroup);
    }

    [Fact]
    public void Seven_pairs_reads_as_pairs()
    {
        var r = Read("1122m3344p5566s77z", "7z")!;
        Assert.Equal(["1m1m", "2m2m", "3p3p", "4p4p", "5s5s", "6s6s", "7z7z"], Groups(r));
        Assert.Equal(6, r.WinningGroup);
    }

    [Fact]
    public void Thirteen_terminals_and_unfinished_hands_have_no_reading()
    {
        Assert.Null(Read("19m19p19s12345677z", "7z"));
        Assert.Null(Read("123m456p789s11z2468s", "8s"));
    }
}
