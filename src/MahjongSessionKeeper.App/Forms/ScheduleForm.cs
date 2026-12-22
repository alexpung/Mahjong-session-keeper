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
    }

    public string StartsAt { get; set; } = "";
    public int? GapMinutes { get; set; } = 10;
    public List<BreakRow> Breaks { get; } = [];

    public static ScheduleForm From(TournamentSchedule s)
    {
        var form = new ScheduleForm { StartsAt = s.StartsAt?.ToLocalTime().ToString(Format, CultureInfo.InvariantCulture) ?? "", GapMinutes = s.GapMinutes };
        form.Breaks.AddRange(s.Breaks.Select(b => new BreakRow { AfterRound = b.AfterRound, Minutes = b.Minutes, Name = b.Name ?? "" }));
        return form;
    }

    public void AddBreak() => Breaks.Add(new() { AfterRound = (Breaks.Max(b => b.AfterRound) ?? 0) + 1 });

    /// <summary>A number left empty counts as one <see cref="TournamentSchedule.Validate"/> refuses.</summary>
    public TournamentSchedule ToSchedule() => new()
    {
        StartsAt = DateTime.TryParse(StartsAt, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var at) ? new DateTimeOffset(at) : null,
        GapMinutes = GapMinutes ?? -1,
        Breaks = [.. Breaks.Select(b => new RoundBreak(b.AfterRound ?? 0, b.Minutes ?? 0, string.IsNullOrWhiteSpace(b.Name) ? null : b.Name.Trim())).OrderBy(b => b.AfterRound)],
    };
}
