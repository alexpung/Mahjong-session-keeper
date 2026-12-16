using MahjongSessionKeeper.Domain.Rules;
using MahjongSessionKeeper.Domain.Rules.ZungJung;

namespace MahjongSessionKeeper.App.Forms;

public enum SessionLengthChoice
{
    Rounds,
    Time,
}

/// <summary>Editable values behind the Zung Jung settings form; becomes a <see cref="ZungJungSettings"/>.</summary>
public sealed class ZungJungForm
{
    public const int DefaultTimeLimitMinutes = 90;

    public DiscardPayout DiscardPayout { get; set; } = ZungJungSettings.Default.DiscardPayout;
    public int? DiscardCap { get; set; } = ZungJungSettings.Default.DiscardCap;
    public ChickenHandRule ChickenHand { get; set; } = ZungJungSettings.Default.ChickenHand;
    public SessionLengthChoice LengthChoice { get; set; } = SessionLengthChoice.Rounds;
    public int Rounds { get; set; } = RoundLimit.DefaultRounds;
    public int? TimeLimitMinutes { get; set; } = DefaultTimeLimitMinutes;
    public int? StartingScore { get; set; } = ZungJungSettings.DefaultStartingScore;
    public bool AllowNegativeScores { get; set; } = ZungJungSettings.Default.AllowNegativeScores;

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (DiscardPayout == DiscardPayout.DiscarderPaysExcess &&
            DiscardCap is not (>= ZungJungSettings.MinDiscardCap and <= ZungJungSettings.MaxDiscardCap))
        {
            errors.Add($"Enter a payment cap from {ZungJungSettings.MinDiscardCap} to {ZungJungSettings.MaxDiscardCap} points.");
        }
        if (LengthChoice == SessionLengthChoice.Time &&
            TimeLimitMinutes is not (>= TimeLimit.MinMinutes and <= TimeLimit.MaxMinutes))
        {
            errors.Add($"Enter a time limit from {TimeLimit.MinMinutes} to {TimeLimit.MaxMinutes} minutes.");
        }
        if (StartingScore is not (>= RulesetSettings.MinStartingScore and <= RulesetSettings.MaxStartingScore))
        {
            errors.Add($"Enter starting chips from {RulesetSettings.MinStartingScore} to {RulesetSettings.MaxStartingScore:N0}.");
        }
        return errors;
    }

    /// <summary>Builds the settings. Call only when <see cref="Validate"/> returns no errors.</summary>
    public ZungJungSettings ToSettings() => ZungJungSettings.Default with
    {
        DiscardPayout = DiscardPayout,
        // The cap only matters in "discarder pays the excess" mode; keep the default otherwise.
        DiscardCap = DiscardPayout == DiscardPayout.DiscarderPaysExcess
            ? DiscardCap!.Value
            : ZungJungSettings.DefaultDiscardCap,
        ChickenHand = ChickenHand,
        Length = LengthChoice == SessionLengthChoice.Rounds
            ? new RoundLimit(Rounds)
            : new TimeLimit(TimeLimitMinutes!.Value),
        StartingScore = StartingScore!.Value,
        AllowNegativeScores = AllowNegativeScores,
    };
}
