using System.Globalization;
using MahjongSessionKeeper.Domain.Tournaments;

namespace MahjongSessionKeeper.App.Forms;

/// <summary>The planned times and breaks as the organizer types them, in this device's time zone.</summary>
public sealed class ScheduleForm
{
    private const string Format = "yyyy-MM-dd'T'HH:mm"; // what a datetime-local box holds

    public sealed class BreakRow
    {
        public int? AfterRound { get; set; }
        public int? Minutes { get; set; } = 15;
        public string Name { get; set; } = "";

        /// <summary>The next round starts at <see cref="Until"/>, whatever the length: for the next day.</summary>
        public bool UntilSet { get; set; }
        public string Until { get; set; } = "";
    }

    public sealed class LengthRow
    {
        public PlannedRounds For { get; set; }
        public int? Round { get; set; }
        public bool Clock { get; set; }
        public int? Minutes { get; set; }
        public int ExtraHands { get; set; }
        public int? GameRounds { get; set; }
    }

    public sealed class CarryRow
    {
        /// <summary>After the last round-robin round, whichever that is.</summary>
        public bool RoundRobin { get; set; }
        public int? AfterRound { get; set; }
        public int? Percent { get; set; } = 50;
    }

    public string StartsAt { get; set; } = "";
    public int? GapMinutes { get; set; } = 10;
    public List<BreakRow> Breaks { get; } = [];

    /// <summary>The rounds with a length of their own.</summary>
    public List<LengthRow> Lengths { get; } = [];

    public List<CarryRow> CarryOvers { get; } = [];

    public static ScheduleForm From(TournamentSchedule s)
    {
        var form = new ScheduleForm { StartsAt = Typed(s.StartsAt), GapMinutes = s.GapMinutes };
        form.Breaks.AddRange(s.Breaks.Select(b => new BreakRow
        {
            AfterRound = b.AfterRound, Minutes = b.Until is null ? b.Minutes : 15, Name = b.Name ?? "", UntilSet = b.Until is not null, Until = Typed(b.Until),
        }));
        form.Lengths.AddRange(s.Rounds.Select(r => new LengthRow
        {
            For = r.For, Round = r.Round, Clock = r.Length.Minutes is not null, Minutes = r.Length.Minutes ?? TournamentForm.DefaultMinutes,
            ExtraHands = r.Length.ExtraHands, GameRounds = r.Length.GameRounds,
        }));
        form.CarryOvers.AddRange(s.CarryOvers.Select(c => new CarryRow { RoundRobin = c.AfterRound is null, AfterRound = c.AfterRound, Percent = c.Percent }));
        return form;
    }

    /// <summary>Starts out between the round robin and the elimination rounds, or in the middle where there is only one kind.</summary>
    public void AddCarryOver(TournamentRules rules) => CarryOvers.Add(new()
    {
        RoundRobin = rules.Format == TournamentFormat.RoundRobinThenElimination && CarryOvers.All(c => !c.RoundRobin),
        AfterRound = CarryOvers.Max(c => c.AfterRound) + 1 ?? (rules.HasRoundRobin ? Math.Max(1, rules.Rounds / 2) : 1),
    });

    /// <summary>Starts out as an untimed final, or as the last round where there is none.</summary>
    public void AddLength(TournamentRules rules)
    {
        var final = rules.HasElimination && Lengths.All(r => r.For != PlannedRounds.Final);
        Lengths.Add(new()
        {
            For = final ? PlannedRounds.Final : PlannedRounds.One,
            Round = rules.HasRoundRobin ? rules.Rounds : 1,
            Minutes = rules.RoundMinutes ?? TournamentForm.DefaultMinutes,
            ExtraHands = rules.ExtraHands,
        });
    }

    public void AddBreak() => Breaks.Add(new() { AfterRound = (Breaks.Max(b => b.AfterRound) ?? 0) + 1 });

    /// <summary>Chooses between a length and a set time; the time starts out as the next day at the hour of the last start.</summary>
    public void SetUntil(BreakRow row, bool on)
    {
        row.UntilSet = on;
        if (!on || row.Until.Length > 0) return;
        var before = Breaks.Where(b => b.UntilSet && b != row && b.AfterRound < row.AfterRound).OrderBy(b => b.AfterRound).Select(b => b.Until)
            .Prepend(StartsAt).Select(Time).LastOrDefault(at => at is not null);
        row.Until = Typed(before is { } start ? start.AddDays(1) : new DateTimeOffset(DateTime.Today.AddDays(1).AddHours(10)));
    }

    private static string Typed(DateTimeOffset? at) => at?.ToLocalTime().ToString(Format, CultureInfo.InvariantCulture) ?? "";

    private static DateTimeOffset? Time(string typed) =>
        DateTime.TryParse(typed, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var at) ? new DateTimeOffset(at) : null;

    /// <summary>A number left empty counts as one <see cref="TournamentSchedule.Validate"/> refuses.</summary>
    public TournamentSchedule ToSchedule() => new()
    {
        StartsAt = Time(StartsAt),
        GapMinutes = GapMinutes ?? -1,
        Breaks = [.. Breaks.Select(b => new RoundBreak(b.AfterRound ?? 0, b.UntilSet ? 0 : b.Minutes ?? 0,
            string.IsNullOrWhiteSpace(b.Name) ? null : b.Name.Trim(), b.UntilSet ? Time(b.Until) : null)).OrderBy(b => b.AfterRound)],
        Rounds = [.. Lengths.Select(r => new RoundPlan(r.For, new(r.Clock ? r.Minutes ?? 0 : null, r.Clock ? r.ExtraHands : 0, r.GameRounds),
            r.For == PlannedRounds.One ? r.Round : null))],
        CarryOvers = [.. CarryOvers.Select(c => new CarryOver(c.Percent ?? -1, c.RoundRobin ? null : c.AfterRound ?? 0))],
    };
}
