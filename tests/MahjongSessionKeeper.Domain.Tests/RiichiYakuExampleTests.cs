using MahjongSessionKeeper.Domain.Rules.Japanese;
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

    /// <summary>Each local yaku is scored by its own setting and not without it.</summary>
    [Fact]
    public void Local_yaku_count_only_when_the_table_plays_them()
    {
        foreach (var (setting, yaku) in RiichiYaku.Local)
        {
            var hand = RiichiYakuExamples.All[yaku.Name];
            var rules = RiichiYakuExamples.Settings;
            Assert.Contains(RiichiScorer.Score(hand, rules with { LocalYaku = setting }).Yaku, y => y.Name == yaku.Name);
            Assert.DoesNotContain(RiichiScorer.Score(hand, rules with { LocalYaku = LocalYaku.All & ~setting }).Yaku, y => y.Name == yaku.Name);
        }
    }

    [Fact]
    public void Every_yaku_has_an_example() =>
        Assert.DoesNotContain(RiichiYaku.All.Concat(RiichiYaku.Local.Select(l => l.Yaku)), y => RiichiYakuExamples.For(y.Name) is null);
}
