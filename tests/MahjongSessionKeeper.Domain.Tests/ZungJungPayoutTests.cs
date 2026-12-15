using MahjongSessionKeeper.Domain.Rules;
using MahjongSessionKeeper.Domain.Rules.ZungJung;

namespace MahjongSessionKeeper.Domain.Tests;

public class ZungJungPayoutTests
{
    private static readonly ZungJungSettings Capped = ZungJungSettings.Default;
    private static readonly ZungJungSettings Equal = ZungJungSettings.Default with { DiscardPayout = DiscardPayout.EveryonePaysSame };

    [Theory]
    [InlineData(30)]
    [InlineData(100)]
    public void Self_drawn_win_everyone_pays_hand_value_whatever_the_payout_rule(int value)
    {
        int[] expected = [-value, 3 * value, -value, -value];
        Assert.Equal(expected, ZungJungPayout.Calculate(Capped, value, winner: 1, discarder: null));
        Assert.Equal(expected, ZungJungPayout.Calculate(Equal, value, winner: 1, discarder: null));
    }

    [Fact]
    public void Discard_win_with_equal_payment_everyone_pays_hand_value()
    {
        Assert.Equal([-40, -40, 120, -40], ZungJungPayout.Calculate(Equal, 40, winner: 2, discarder: 0));
    }

    [Fact]
    public void Discard_win_at_or_below_cap_everyone_pays_hand_value()
    {
        Assert.Equal([75, -25, -25, -25], ZungJungPayout.Calculate(Capped, 25, winner: 0, discarder: 3));
        Assert.Equal([30, -10, -10, -10], ZungJungPayout.Calculate(Capped, 10, winner: 0, discarder: 3));
    }

    [Fact]
    public void Discard_win_above_cap_discarder_pays_the_excess_for_everyone()
    {
        // 40-point hand, cap 25: the others pay 25 each; the discarder pays 25 + 3 × 15 = 70.
        Assert.Equal([120, -25, -70, -25], ZungJungPayout.Calculate(Capped, 40, winner: 0, discarder: 2));
    }

    [Fact]
    public void Custom_cap_is_used()
    {
        var settings = Capped with { DiscardCap = 10 };
        // 16-point hand, cap 10: others pay 10; discarder pays 10 + 3 × 6 = 28.
        Assert.Equal([-10, -28, -10, 48], ZungJungPayout.Calculate(settings, 16, winner: 3, discarder: 1));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(25)]
    [InlineData(26)]
    [InlineData(320)]
    public void Payments_add_up_to_zero_and_winner_gets_three_times_value(int value)
    {
        foreach (var settings in new[] { Capped, Equal })
        foreach (int? discarder in new int?[] { null, 0, 2, 3 })
        {
            var deltas = ZungJungPayout.Calculate(settings, value, winner: 1, discarder);
            Assert.Equal(0, deltas.Sum());
            Assert.Equal(3 * value, deltas[1]);
        }
    }

    [Fact]
    public void Invalid_arguments_are_rejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => ZungJungPayout.Calculate(Capped, -1, 0, null));
        Assert.Throws<ArgumentOutOfRangeException>(() => ZungJungPayout.Calculate(Capped, 10, 4, null));
        Assert.Throws<ArgumentOutOfRangeException>(() => ZungJungPayout.Calculate(Capped, 10, 0, -1));
        Assert.Throws<ArgumentException>(() => ZungJungPayout.Calculate(Capped, 10, 2, 2));
    }
}
