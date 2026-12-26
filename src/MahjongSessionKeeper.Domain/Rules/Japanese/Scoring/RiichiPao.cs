using MahjongSessionKeeper.Domain.Rules.ZungJung.Scoring;
using MahjongSessionKeeper.Domain.Tiles;

namespace MahjongSessionKeeper.Domain.Rules.Japanese.Scoring;

/// <summary>A yakuman in a hand that another player may be liable for.</summary>
/// <param name="Name">As the scorer names it.</param>
/// <param name="Yakuman">How many yakuman it counts for.</param>
public sealed record PaoSet(string Name, int Yakuman);

/// <summary>Finds what pao (<see cref="PaoRule"/>) may apply to. The tiles don't show who fed the last set: that has to be asked.</summary>
public static class RiichiPao
{
    /// <summary>The yakuman these rules have pao for.</summary>
    public static IReadOnlyList<string> Names(JapaneseSettings settings) => settings.Pao == PaoRule.None ? []
        : [RiichiYaku.Daisangen.Name, RiichiYaku.Daisuushii.Name, .. settings.PaoFourKans ? [RiichiYaku.Suukantsu.Name] : Array.Empty<string>()];

    /// <summary>
    /// The yakuman in a winning hand whose every set was laid down before the win, at least one of them with another
    /// player's tile. A set finished by the winning tile itself has no pao: its discarder pays the hand anyway.
    /// </summary>
    public static IReadOnlyList<PaoSet> Of(RiichiHand hand, JapaneseSettings settings)
    {
        ArgumentNullException.ThrowIfNull(hand);
        ArgumentNullException.ThrowIfNull(settings);
        if (settings.Pao == PaoRule.None) return [];
        var sets = hand.Melds.Where(m => m.Kind != MeldKind.Chow).ToList();
        var found = new List<PaoSet>();
        void Add(YakuInfo yaku, int count, IEnumerable<Meld> of)
        {
            var melds = of.ToList();
            if (melds.Count == count && melds.Any(m => !m.Concealed)) found.Add(new(yaku.Name, settings.DoubleYakuman ? yaku.Yakuman : 1));
        }
        Add(RiichiYaku.Daisangen, 3, sets.Where(m => m.First.Suit == Suit.Dragon));
        Add(RiichiYaku.Daisuushii, 4, sets.Where(m => m.First.Suit == Suit.Wind));
        if (settings.PaoFourKans) Add(RiichiYaku.Suukantsu, 4, sets.Where(m => m.Kind == MeldKind.Kong));
        return found;
    }
}
