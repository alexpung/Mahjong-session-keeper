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
    [InlineData(5)]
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
    public void Starting_a_session_keeps_the_settings()
    {
        var settings = ZungJungSettings.Default with { Length = new TimeLimit(90) };
        var now = DateTimeOffset.UnixEpoch;
        var session = GameSession.Start(settings, now);
        Assert.Equal(RulesetKind.ZungJung, session.Ruleset);
        Assert.Same(settings, session.Settings);
        Assert.Equal(now, session.StartedAt);
        Assert.NotEqual(Guid.Empty, session.Id);
    }
}
