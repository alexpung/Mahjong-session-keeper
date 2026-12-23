using System.Globalization;
using MahjongSessionKeeper.Domain.Rules;
using MahjongSessionKeeper.Domain.Sessions;
using MahjongSessionKeeper.Domain.Tournaments;

namespace MahjongSessionKeeper.App.Forms;

/// <summary>The tournament's own rules as the organizer types them; the game's rules have their own form.</summary>
public sealed class TournamentForm
{
    public const int DefaultMinutes = 90;

    public TournamentFormat Format { get; set; }
    public int? Rounds { get; set; } = 4;
    public int? Qualifiers { get; set; } = 8;
    public EliminationRule Elimination { get; set; }
    public int? OutPerRound { get; set; } = 4;
    public int AdvancePerTable { get; set; } = 2;
    public RankingRule Ranking { get; set; }
    public bool UsePlacePoints { get; set; }

    /// <summary>The points for 1st to 4th place, as typed. Those of the Chinese Official rules to begin with.</summary>
    public string[] PlacePoints { get; } = ["4", "2", "1", "0"];
    public bool Clock { get; set; } = true;
    public int? Minutes { get; set; } = DefaultMinutes;
    public int ExtraHands { get; set; } = 1;

    public static TournamentForm From(TournamentRules r)
    {
        var form = Copy(r);
        for (var i = 0; i < r.PlacePoints?.Count; i++) form.PlacePoints[i] = (r.PlacePoints[i] / 10m).ToString("0.#", CultureInfo.InvariantCulture);
        return form;
    }

    /// <summary>In tenths; what isn't a number with at most one decimal is out of range, so <see cref="TournamentRules.Validate"/> refuses it.</summary>
    private static int Tenths(string typed) =>
        decimal.TryParse(typed.Trim().Replace('−', '-').Replace(',', '.'), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var n)
            && Math.Abs(n) <= TournamentRules.MaxPlacePoints && n * 10 == decimal.Truncate(n * 10) ? (int)(n * 10) : int.MaxValue;

    private static TournamentForm Copy(TournamentRules r) => new()
    {
        Format = r.Format,
        Rounds = r.Rounds,
        Qualifiers = r.Qualifiers,
        Elimination = r.Elimination,
        OutPerRound = r.OutPerRound,
        AdvancePerTable = r.AdvancePerTable,
        Ranking = r.Ranking,
        UsePlacePoints = r.PlacePoints is not null,
        Clock = r.RoundMinutes is not null,
        Minutes = r.RoundMinutes ?? DefaultMinutes,
        ExtraHands = r.ExtraHands,
    };

    /// <summary>A number left empty counts as 0, which <see cref="TournamentRules.Validate"/> refuses where it matters.</summary>
    public TournamentRules ToRules(SettingsSnapshot game, TournamentSchedule schedule, HandShowcase showcase) => new()
    {
        Game = game,
        // Rules the app doesn't score have neither a length it knows nor hands to show.
        Schedule = game.Ruleset == RulesetKind.Custom ? schedule with { Rounds = [.. schedule.Rounds.Select(p => p with { Length = p.Length with { GameRounds = null } })] } : schedule,
        Showcase = game.Ruleset == RulesetKind.Custom ? new() { DuringBreaks = false, AtEnd = 0 } : showcase,
        Format = Format,
        Rounds = Rounds ?? 0,
        Qualifiers = Qualifiers ?? 0,
        Elimination = Elimination,
        OutPerRound = OutPerRound ?? 0,
        AdvancePerTable = AdvancePerTable,
        Ranking = Format == TournamentFormat.RoundRobin ? RankingRule.TotalScore : Ranking,
        PlacePoints = UsePlacePoints ? [.. PlacePoints.Select(Tenths)] : null,
        RoundMinutes = Clock ? Minutes ?? 0 : null,
        ExtraHands = Clock ? ExtraHands : 0,
    };
}
