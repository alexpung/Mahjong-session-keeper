using MahjongSessionKeeper.Domain.Tiles;

namespace MahjongSessionKeeper.Domain.Rules.Japanese.Scoring;

/// <summary>The chips a hand earns from each player who pays, by what earned them (<see cref="ChipRules"/>).</summary>
public sealed record HandChips(int Ippatsu, int Ura, int RedFives, int Yakuman)
{
    public int Total => Ippatsu + Ura + RedFives + Yakuman;

    /// <summary>
    /// Counts them from the tiles and not from the yaku, as a yakuman hides the ippatsu and the dora but not their chips.
    /// None where the rules have no chips.
    /// </summary>
    public static HandChips Of(ScoredRiichiHand scored, JapaneseSettings settings)
    {
        ArgumentNullException.ThrowIfNull(scored);
        ArgumentNullException.ThrowIfNull(settings);
        var (hand, score) = scored;
        if (settings.Chips is not { } rules || !score.IsValid) return new(0, 0, 0, 0);
        var riichi = hand.Riichi != RiichiCall.None;
        var red = rules.RedFives == RedFiveChips.AnyHand || (rules.RedFives == RedFiveChips.ClosedHand && hand.IsClosed);
        return new(
            riichi && hand.Bonuses.HasFlag(RiichiBonus.Ippatsu) ? 1 : 0,
            riichi ? hand.Ura.Sum(hand.CountPointedTo) : 0,
            red ? hand.RedFives : 0,
            rules.ForYakuman(score.Value, hand.SelfDrawn, settings));
    }
}
