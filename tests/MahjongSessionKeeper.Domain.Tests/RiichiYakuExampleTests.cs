using MahjongSessionKeeper.Domain.Rules.Japanese.Scoring;

namespace MahjongSessionKeeper.Domain.Tests;

public class RiichiYakuExampleTests
{
    public static TheoryData<string> Names() => [.. RiichiYakuExamples.All.Keys];

    [Theory]
    [MemberData(nameof(Names))]
    public void Each_example_scores_its_yaku(string name)
    {
        var hand = RiichiYakuExamples.All[name];
        Assert.Empty(hand.Validate());
        var score = RiichiScorer.Score(hand, RiichiYakuExamples.Settings);
        Assert.Contains(score.Yaku, y => y.Name == name);
    }

    [Fact]
    public void Every_yaku_has_an_example() =>
        Assert.Empty(RiichiYaku.All.Where(y => RiichiYakuExamples.For(y.Name) is null));
}
