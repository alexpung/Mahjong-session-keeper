using MahjongSessionKeeper.Domain.Rules;
using MahjongSessionKeeper.Domain.Rules.Japanese;

namespace MahjongSessionKeeper.App.Forms;

/// <summary>Editable values behind the riichi settings form; becomes a <see cref="JapaneseSettings"/>.</summary>
public sealed class JapaneseForm
{
    public const int DefaultTimeLimitMinutes = 90;

    /// <summary>The uma choices offered, as (2nd over 3rd, 1st over 4th) in thousands.</summary>
    public static IReadOnlyList<(int Small, int Large)> UmaChoices { get; } = [(10, 20), (10, 30), (20, 30), (5, 10), (15, 45), (0, 0)];

    private static readonly JapaneseSettings Defaults = JapaneseSettings.Default;

    public SessionLengthChoice LengthChoice { get; set; } = SessionLengthChoice.Rounds;
    public int Rounds { get; set; } = JapaneseSettings.EastSouth;
    public int? TimeLimitMinutes { get; set; } = DefaultTimeLimitMinutes;
    public int? StartingScore { get; set; } = JapaneseSettings.DefaultStartingScore;
    public int? ReturnScore { get; set; } = JapaneseSettings.DefaultReturnScore;
    public int Uma { get; set; } // index into UmaChoices
    public int RedFives { get; set; } = Defaults.RedFives;
    public bool OpenTanyao { get; set; } = Defaults.OpenTanyao;
    public bool KiriageMangan { get; set; } = Defaults.KiriageMangan;
    public bool KazoeYakuman { get; set; } = Defaults.KazoeYakuman;
    public bool DoubleYakuman { get; set; } = Defaults.DoubleYakuman;
    public bool DoubleWindPairFourFu { get; set; } = Defaults.DoubleWindPairFourFu;
    public bool DealerMayEndInLead { get; set; } = Defaults.DealerMayEndInLead;
    public bool PlayOnUntilReturnScore { get; set; } = Defaults.PlayOnUntilReturnScore;
    public bool LeftoverSticksToFirst { get; set; } = Defaults.LeftoverSticksToFirst;
    public bool AllowNegativeScores { get; set; } = Defaults.AllowNegativeScores;

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (LengthChoice == SessionLengthChoice.Time &&
            TimeLimitMinutes is not (>= TimeLimit.MinMinutes and <= TimeLimit.MaxMinutes))
        {
            errors.Add($"Enter a time limit from {TimeLimit.MinMinutes} to {TimeLimit.MaxMinutes} minutes.");
        }
        if (StartingScore is not (>= RulesetSettings.MinStartingScore and <= RulesetSettings.MaxStartingScore))
        {
            errors.Add($"Enter starting points from {RulesetSettings.MinStartingScore} to {RulesetSettings.MaxStartingScore:N0}.");
        }
        if (ReturnScore is not (>= RulesetSettings.MinStartingScore and <= RulesetSettings.MaxStartingScore))
        {
            errors.Add($"Enter a return score from {RulesetSettings.MinStartingScore} to {RulesetSettings.MaxStartingScore:N0}.");
        }
        else if (StartingScore is { } start && ReturnScore < start)
        {
            errors.Add("The return score can't be below the starting points.");
        }
        return errors;
    }

    /// <summary>Builds the settings. Call only when <see cref="Validate"/> returns no errors.</summary>
    public JapaneseSettings ToSettings() => Defaults with
    {
        Length = LengthChoice == SessionLengthChoice.Rounds ? new RoundLimit(Rounds) : new TimeLimit(TimeLimitMinutes!.Value),
        StartingScore = StartingScore!.Value,
        ReturnScore = ReturnScore!.Value,
        UmaSmall = UmaChoices[Uma].Small,
        UmaLarge = UmaChoices[Uma].Large,
        RedFives = RedFives,
        OpenTanyao = OpenTanyao,
        KiriageMangan = KiriageMangan,
        KazoeYakuman = KazoeYakuman,
        DoubleYakuman = DoubleYakuman,
        DoubleWindPairFourFu = DoubleWindPairFourFu,
        DealerMayEndInLead = DealerMayEndInLead,
        PlayOnUntilReturnScore = PlayOnUntilReturnScore,
        LeftoverSticksToFirst = LeftoverSticksToFirst,
        AllowNegativeScores = AllowNegativeScores,
    };
}
