using System.Text.Json.Serialization;

namespace MahjongSessionKeeper.Domain.Rules.Japanese;

/// <summary>When red fives in a winning hand earn chips.</summary>
public enum RedFiveChips
{
    None,

    /// <summary>Only in a closed hand (menzen).</summary>
    ClosedHand,

    /// <summary>In an open hand too (naki shuugi; Tenhou).</summary>
    AnyHand,
}

/// <summary>
/// Chips (shuugi, 祝儀), as in Japanese parlors: a win with ippatsu, ura dora, red fives or a yakuman earns chips apart
/// from the points. On a ron the discarder pays them, on a tsumo each of the others pays that many. They leave the
/// scores and the places alone, and are added to the result at the end.
/// </summary>
/// <param name="Value">The points a chip is worth in the result; 0 when chips are only counted.</param>
/// <param name="YakumanRon">Chips from the discarder for each yakuman.</param>
/// <param name="YakumanTsumo">Chips from each player for each yakuman won by tsumo.</param>
/// <param name="Kazoe">A yakuman counted from 13 han (kazoe) earns the yakuman chips too.</param>
/// <param name="Bust">Chips a player whom a win takes below zero pays the winner (tobi); 0 for none.</param>
public sealed record ChipRules(int Value = 2000, RedFiveChips RedFives = RedFiveChips.AnyHand, int YakumanRon = 10, int YakumanTsumo = 5,
    bool Kazoe = false, int Bust = 0)
{
    public const int MaxValue = 20_000;
    public const int MaxYakumanChips = 50;
    public const int MaxBust = 20;

    /// <summary>The most chips one win can cost a player, those for going below zero aside: above six yakuman at the usual 10.</summary>
    public const int MaxPerWin = 400;

    /// <summary>Tenhou's parlor tables (雀荘戦), 喰赤祝2; 喰赤祝5 differs only in the value, 5,000. Source: tenhou.net/man.</summary>
    public static ChipRules Tenhou { get; } = new();

    [JsonIgnore]
    public bool IsValid => Value is >= 0 and <= MaxValue && Value % 100 == 0 && Enum.IsDefined(RedFives)
        && YakumanRon is >= 0 and <= MaxYakumanChips && YakumanTsumo is >= 0 and <= MaxYakumanChips && Bust is >= 0 and <= MaxBust;

    /// <summary>The chips each payer owes for the yakuman in a hand; none for an ordinary one.</summary>
    public int ForYakuman(RiichiValue value, bool selfDrawn, JapaneseSettings settings)
    {
        ArgumentNullException.ThrowIfNull(value);
        var count = value.Yakuman > 0 ? value.Yakuman : Kazoe && RiichiPoints.Limit(value, settings) == RiichiLimit.Yakuman ? 1 : 0;
        return count * (selfDrawn ? YakumanTsumo : YakumanRon);
    }
}
