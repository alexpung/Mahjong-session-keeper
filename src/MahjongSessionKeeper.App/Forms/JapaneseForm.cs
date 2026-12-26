using MahjongSessionKeeper.Domain.Rules;
using MahjongSessionKeeper.Domain.Rules.Japanese;

namespace MahjongSessionKeeper.App.Forms;

/// <summary>Editable values behind the riichi settings form; becomes a <see cref="JapaneseSettings"/>.</summary>
public sealed class JapaneseForm
{
    public const int DefaultTimeLimitMinutes = 90;

    /// <summary>The uma choices offered, as (2nd over 3rd, 1st over 4th) in thousands.</summary>
    public static IReadOnlyList<(int Small, int Large)> UmaChoices { get; } = [(10, 20), (10, 30), (5, 15), (20, 30), (5, 10), (15, 45), (0, 0)];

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
    public bool StackYakuman { get; set; } = Defaults.StackYakuman;
    public int? TargetScore { get; set; } = JapaneseSettings.DefaultReturnScore;
    public MultipleRon MultipleRon { get; set; } = Defaults.MultipleRon;
    public bool Renhou { get; set; } = Defaults.Renhou;
    public bool SplitTies { get; set; } = Defaults.SplitTies;
    public bool AbortiveDraws { get; set; } = Defaults.AbortiveDraws;
    public bool TripleRonDraw { get; set; } = Defaults.TripleRonDraw;
    public PaoRule Pao { get; set; } = Defaults.Pao;
    public bool PaoFourKans { get; set; } = Defaults.PaoFourKans;
    public bool PaoPaysHonba { get; set; } = Defaults.PaoPaysHonba;
    public bool NagashiMangan { get; set; } = Defaults.NagashiMangan;
    public bool NagashiAsWin { get; set; } = Defaults.NagashiAsWin;
    public bool DoubleWindPairFourFu { get; set; } = Defaults.DoubleWindPairFourFu;
    public bool DealerMayEndInLead { get; set; } = Defaults.DealerMayEndInLead;
    public bool PlayOnUntilReturnScore { get; set; } = Defaults.PlayOnUntilReturnScore;
    public bool LeftoverSticksToFirst { get; set; } = Defaults.LeftoverSticksToFirst;
    public bool AllowNegativeScores { get; set; } = Defaults.AllowNegativeScores;

    /// <summary>A target score is asked for only when a rule uses it: the extra round or agari-yame, in a game of rounds.</summary>
    public bool NeedsTarget => LengthChoice == SessionLengthChoice.Rounds && (PlayOnUntilReturnScore || DealerMayEndInLead);

    /// <summary>Sets every rule to a well-known ruleset's, keeping the game length.</summary>
    public void Apply(RiichiPreset preset)
    {
        var p = JapaneseSettings.For(preset);
        StartingScore = p.StartingScore;
        ReturnScore = p.ReturnScore;
        TargetScore = p.TargetScore;
        Uma = UmaIndex(p.UmaSmall, p.UmaLarge);
        RedFives = p.RedFives;
        OpenTanyao = p.OpenTanyao;
        KiriageMangan = p.KiriageMangan;
        KazoeYakuman = p.KazoeYakuman;
        DoubleYakuman = p.DoubleYakuman;
        StackYakuman = p.StackYakuman;
        MultipleRon = p.MultipleRon;
        Renhou = p.Renhou;
        SplitTies = p.SplitTies;
        AbortiveDraws = p.AbortiveDraws;
        TripleRonDraw = p.TripleRonDraw;
        Pao = p.Pao;
        PaoFourKans = p.PaoFourKans;
        PaoPaysHonba = p.PaoPaysHonba;
        NagashiMangan = p.NagashiMangan;
        NagashiAsWin = p.NagashiAsWin;
        DoubleWindPairFourFu = p.DoubleWindPairFourFu;
        DealerMayEndInLead = p.DealerMayEndInLead;
        PlayOnUntilReturnScore = p.PlayOnUntilReturnScore;
        LeftoverSticksToFirst = p.LeftoverSticksToFirst;
        AllowNegativeScores = p.AllowNegativeScores;
    }

    /// <summary>The preset whose rules the form holds now, if any.</summary>
    public RiichiPreset? Matching()
    {
        if (Validate().Count > 0) return null;
        return PresetOf(ToSettings());
    }

    /// <summary>The preset whose rules these are, whatever the game length.</summary>
    public static RiichiPreset? PresetOf(JapaneseSettings settings)
    {
        // A target score that no rule uses doesn't matter.
        var needsTarget = settings.Length is RoundLimit && (settings.PlayOnUntilReturnScore || settings.DealerMayEndInLead);
        JapaneseSettings Plain(JapaneseSettings s) => needsTarget ? s : s with { TargetScore = s.ReturnScore };
        var mine = Plain(settings).ToString();
        foreach (var preset in Enum.GetValues<RiichiPreset>())
            if (Plain(JapaneseSettings.For(preset) with { Length = settings.Length }).ToString() == mine) return preset;
        return null;
    }

    private static int UmaIndex(int small, int large)
    {
        for (var i = 0; i < UmaChoices.Count; i++)
            if (UmaChoices[i] == (small, large)) return i;
        throw new ArgumentOutOfRangeException(nameof(small));
    }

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
        if (NeedsTarget && TargetScore is not (>= RulesetSettings.MinStartingScore and <= RulesetSettings.MaxStartingScore))
        {
            errors.Add($"Enter a target score from {RulesetSettings.MinStartingScore} to {RulesetSettings.MaxStartingScore:N0}.");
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
        StackYakuman = StackYakuman,
        TargetScore = NeedsTarget ? TargetScore!.Value : ReturnScore!.Value,
        MultipleRon = MultipleRon,
        Renhou = Renhou,
        SplitTies = SplitTies,
        AbortiveDraws = AbortiveDraws,
        TripleRonDraw = TripleRonDraw && AbortiveDraws && MultipleRon != MultipleRon.HeadBump,
        Pao = Pao,
        PaoFourKans = PaoFourKans && Pao != PaoRule.None,
        PaoPaysHonba = PaoPaysHonba || Pao == PaoRule.None,
        NagashiMangan = NagashiMangan,
        NagashiAsWin = NagashiAsWin,
        DoubleWindPairFourFu = DoubleWindPairFourFu,
        DealerMayEndInLead = DealerMayEndInLead,
        PlayOnUntilReturnScore = PlayOnUntilReturnScore,
        LeftoverSticksToFirst = LeftoverSticksToFirst,
        AllowNegativeScores = AllowNegativeScores,
    };
}
