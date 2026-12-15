using MahjongSessionKeeper.Domain.Rules.ZungJung;
using MahjongSessionKeeper.Domain.Rules.ZungJung.Scoring;
using MahjongSessionKeeper.Domain.Sessions;
using MahjongSessionKeeper.Domain.Tiles;

namespace MahjongSessionKeeper.Domain.Tests;

/// <summary>Scoring a win from patterns the scorekeeper picks, without the tiles.</summary>
public class ZungJungPatternPickTests
{
    private static readonly ZungJungSettings Settings = ZungJungSettings.Default;

    private static (PatternInfo, int) Pick(string number, int count = 1) => (ZungJungPatterns.Get(number), count);

    private static HandScore Score(bool selfDrawn, params (PatternInfo, int)[] picks) =>
        ZungJungPatterns.Score(picks, selfDrawn, Settings);

    [Fact]
    public void Picked_patterns_add_up()
    {
        var score = Score(false, Pick("1.1"), Pick("1.2"), Pick("3.1", 2), Pick("7.1"));
        Assert.Equal(5 + 5 + 20 + 40, score.Value);
        Assert.Equal(["1.1", "1.2", "3.1", "7.1"], score.Patterns.Select(p => p.Number));
        Assert.Equal(2, score.Patterns.Single(p => p.Number == "3.1").Count);
    }

    [Fact]
    public void Picks_score_the_same_as_the_tiles()
    {
        // 123 456 789 dots, red dragon pung, 55 dots pair: Nine-Tile Straight, Mixed One-Suit, Value Honor.
        var hand = new WinningHand(Tile.ParseMany("123p456p789p777z55p"), [], Tile.Parse("5p"), SelfDrawn: false, Wind.South);
        var fromTiles = ZungJungScorer.Score(hand, Settings);

        var fromPicks = ZungJungPatterns.Score(
            [.. fromTiles.Patterns.Select(p => (ZungJungPatterns.Find(p.Name)!, p.Count))], selfDrawn: false, Settings);

        Assert.Equal(fromTiles.Value, fromPicks.Value);
    }

    [Fact]
    public void Nothing_picked_is_a_chicken_hand_by_the_settings()
    {
        Assert.Equal(1, Score(true).Value);
        Assert.Equal("Chicken Hand", Score(true).Patterns.Single().Name);
        Assert.Null(ZungJungPatterns.Score([], true, Settings with { ChickenHand = ChickenHandRule.NotAllowed }).Value);
    }

    [Fact]
    public void The_total_is_capped_and_a_limit_pattern_counts_alone()
    {
        var capped = Score(true, Pick("2.1.2"), Pick("3.2.2"), Pick("4.2.3"), Pick("4.3.3"));
        Assert.Equal(ZungJungScorer.Limit, capped.Value);
        Assert.NotNull(capped.Note);

        var limit = Score(true, Pick("3.3.4"), Pick("1.2"), Pick("3.1", 2));
        Assert.Equal(400, limit.Value);
        Assert.Equal("Big Four Winds", limit.Patterns.Single().Name);
    }

    [Theory]
    [InlineData("2.1.1", "2.1.2")]   // one series
    [InlineData("4.3.1", "4.3.4")]
    [InlineData("10.1", "10.2")]     // both irregular hands
    [InlineData("10.2", "1.1")]      // Seven Pairs has no sequences
    [InlineData("10.2", "3.1")]
    [InlineData("10.2", "1.2")]
    [InlineData("10.1", "1.3")]      // Thirteen Terminals takes only bonuses
    public void Patterns_that_cant_go_together_are_refused(string a, string b)
    {
        Assert.False(ZungJungPatterns.Compatible(ZungJungPatterns.Get(a), ZungJungPatterns.Get(b)));
        Assert.Throws<ArgumentException>(() => Score(true, Pick(a), Pick(b)));
    }

    [Theory]
    [InlineData("10.2", "2.1.2")]
    [InlineData("10.2", "8.1.4")]
    [InlineData("10.1", "9.2")]
    [InlineData("2.1.2", "2.2")]
    public void Patterns_that_can_go_together_are_accepted(string a, string b) =>
        Assert.True(ZungJungPatterns.Compatible(ZungJungPatterns.Get(a), ZungJungPatterns.Get(b)));

    [Theory]
    [InlineData("9.1.2", true)]  // Final Discard, self-drawn
    [InlineData("9.3", true)]    // Robbing a Kong, self-drawn
    [InlineData("9.4.2", true)]  // Blessing of Earth, self-drawn
    [InlineData("9.1.1", false)] // Final Draw, on a discard
    [InlineData("9.2", false)]   // Win on Kong, on a discard
    [InlineData("9.4.1", false)] // Blessing of Heaven, on a discard
    public void Bonuses_must_match_how_the_hand_was_won(string number, bool selfDrawn)
    {
        Assert.False(ZungJungPatterns.FitsWin(ZungJungPatterns.Get(number), selfDrawn));
        Assert.Throws<ArgumentException>(() => Score(selfDrawn, Pick(number)));
        Assert.Equal(ZungJungPatterns.Get(number).Value, Score(!selfDrawn, Pick(number)).Value);
    }

    [Theory]
    [InlineData("3.1", 0)]
    [InlineData("3.1", 5)]
    [InlineData("1.1", 2)]
    public void Counts_must_make_sense(string number, int count) =>
        Assert.Throws<ArgumentException>(() => Score(true, Pick(number, count)));

    [Fact]
    public void Patterns_not_in_the_catalog_are_refused() =>
        Assert.Throws<ArgumentException>(() => Score(true, (new PatternInfo("1.1", "All Sequences", 500), 1)));

    [Fact]
    public void Recorded_names_score_again_for_the_display()
    {
        var picked = Score(false, Pick("3.1", 2), Pick("6.1"), Pick("1.3"));
        var names = picked.Patterns.Select(ZungJungPatterns.RecordedName).ToList();

        Assert.Contains("Value Honor ×2", names);
        var again = ZungJungPatterns.FromNames(names, Settings)!;
        Assert.Equal(picked.Value, again.Value);
        Assert.Equal(20, again.Patterns.Single(p => p.Number == "3.1").Value);

        Assert.Equal(1, ZungJungPatterns.FromNames(["Chicken Hand"], Settings)!.Value);
        Assert.Null(ZungJungPatterns.FromNames(["Made-up Pattern"], Settings));
    }
}
