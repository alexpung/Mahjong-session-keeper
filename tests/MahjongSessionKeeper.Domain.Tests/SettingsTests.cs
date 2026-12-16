using MahjongSessionKeeper.Domain.Rules;
using MahjongSessionKeeper.Domain.Rules.ZungJung;
using MahjongSessionKeeper.Domain.Sessions;

namespace MahjongSessionKeeper.Domain.Tests;

public class SettingsTests
{
    [Fact]
    public void Zung_Jung_defaults_are_the_standard_rules()
    {
        var s = ZungJungSettings.Default;
        Assert.Equal(RulesetKind.ZungJung, s.Kind);
        Assert.Equal(DiscardPayout.DiscarderPaysExcess, s.DiscardPayout);
        Assert.Equal(25, s.DiscardCap);
        Assert.Equal(ChickenHandRule.OnePoint, s.ChickenHand);
        Assert.Equal(new RoundLimit(4), s.Length);
    }

    [Theory]
    [InlineData(ChickenHandRule.OnePoint, 1)]
    [InlineData(ChickenHandRule.ZeroPoints, 0)]
    [InlineData(ChickenHandRule.NotAllowed, null)]
    public void Chicken_hand_value_follows_the_rule(ChickenHandRule rule, int? expected)
    {
        Assert.Equal(expected, (ZungJungSettings.Default with { ChickenHand = rule }).ChickenHandValue);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1001)]
    public void Discard_cap_out_of_range_is_rejected(int cap)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => ZungJungSettings.Default with { DiscardCap = cap });
    }

    [Theory]
    [InlineData(0)]
    [InlineData(17)]
    public void Round_limit_out_of_range_is_rejected(int rounds)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new RoundLimit(rounds));
    }

    [Theory]
    [InlineData(9)]
    [InlineData(601)]
    public void Time_limit_out_of_range_is_rejected(int minutes)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new TimeLimit(minutes));
    }

    [Theory]
    [InlineData(90, "90 minutes")]
    [InlineData(60, "1 hour")]
    [InlineData(120, "2 hours")]
    public void Time_limit_describes_itself(int minutes, string expected)
    {
        Assert.Equal(expected, new TimeLimit(minutes).ToString());
    }

    [Fact]
    public void Only_Zung_Jung_is_available_for_now()
    {
        Assert.True(Rulesets.Get(RulesetKind.ZungJung).IsAvailable);
        Assert.False(Rulesets.Get(RulesetKind.Japanese).IsAvailable);
    }

    [Fact]
    public void Round_limit_describes_hands()
    {
        Assert.Equal("1 round (4 hands)", RoundLimit.Describe(1));
        Assert.Equal("4 rounds (16 hands)", new RoundLimit(4).ToString());
        Assert.Equal(16, new RoundLimit(4).TotalHands);
        Assert.Equal("16 rounds (64 hands)", new RoundLimit(16).ToString());
        Assert.Equal([1, 2, 3, 4, 8, 12, 16], RoundLimit.SetupChoices);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1_000_001)]
    public void Starting_score_out_of_range_is_rejected(int score)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => ZungJungSettings.Default with { StartingScore = score });
    }

    [Fact]
    public void Zung_Jung_default_chips_and_negative_scores()
    {
        Assert.Equal(1000, ZungJungSettings.Default.StartingScore);
        Assert.True(ZungJungSettings.Default.AllowNegativeScores);
    }
}
