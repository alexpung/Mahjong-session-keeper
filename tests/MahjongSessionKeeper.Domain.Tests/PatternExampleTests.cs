using MahjongSessionKeeper.Domain.Rules.ZungJung;
using MahjongSessionKeeper.Domain.Rules.ZungJung.Scoring;

namespace MahjongSessionKeeper.Domain.Tests;

public class PatternExampleTests
{
    public static TheoryData<string> Numbers() => [.. ZungJungPatternExamples.All.Keys];

    [Theory]
    [MemberData(nameof(Numbers))]
    public void Each_example_scores_its_pattern(string number)
    {
        var score = ZungJungScorer.Score(ZungJungPatternExamples.All[number], ZungJungSettings.Default);
        Assert.Contains(score.Patterns, p => p.Number == number);
    }

    [Fact]
    public void Every_pattern_but_the_bonuses_has_an_example()
    {
        var missing = ZungJungPatterns.All.Where(p => !p.IsBonus && ZungJungPatternExamples.For(p.Number) is null);
        Assert.Empty(missing);
    }
}
