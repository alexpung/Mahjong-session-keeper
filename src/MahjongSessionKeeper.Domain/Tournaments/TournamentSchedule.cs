using System.Text.Json.Serialization;

namespace MahjongSessionKeeper.Domain.Tournaments;

/// <summary>A rest for everyone after a round.</summary>
/// <param name="Minutes">Its length; not used with <paramref name="Until"/>.</param>
/// <param name="Name">What it is for ("Lunch"), or null.</param>
/// <param name="Until">When the next round starts, however late the one before ends: for the next day.</param>
public sealed record RoundBreak(int AfterRound, int Minutes, string? Name = null, DateTimeOffset? Until = null);

/// <summary>The planned times, shown before the start. The organizer still starts each round.</summary>
public sealed record TournamentSchedule
{
    public const int MaxBreaks = 20;
    public const int MaxGapMinutes = 120;
    public const int MaxNameLength = 40;

    /// <summary>Two days. A break until a set time can be longer.</summary>
    public const int MaxBreakMinutes = 2880;

    /// <summary>When the first round is to start; null to show only the order.</summary>
    public DateTimeOffset? StartsAt { get; init; }

    /// <summary>Time between rounds without a break, to finish hands and change seats.</summary>
    public int GapMinutes { get; init; } = 10;

    public IReadOnlyList<RoundBreak> Breaks { get; init; } = [];

    public IEnumerable<string> Validate()
    {
        if (GapMinutes is < 0 or > MaxGapMinutes) yield return $"Enter 0 to {MaxGapMinutes} minutes between rounds.";
        if (Breaks is null || Breaks.Count > MaxBreaks || Breaks.Any(b => b is null || b.AfterRound is < 1 or > Tournament.MaxPlayers))
            yield return "A tournament setting is out of range.";
        else
        {
            if (Breaks.Any(b => b.Until is null && b.Minutes is < 1 or > MaxBreakMinutes)) yield return $"Enter a break of 1 to {MaxBreakMinutes} minutes.";
            if (Breaks.Any(b => b.Name?.Length > MaxNameLength)) yield return $"The name of a break can be at most {MaxNameLength} characters.";
            if (Breaks.DistinctBy(b => b.AfterRound).Count() < Breaks.Count) yield return "There can be only one break after a round.";
            // Each day later than the one before.
            var days = Breaks.Where(b => b.Until is not null).OrderBy(b => b.AfterRound).Select(b => b.Until).Prepend(StartsAt).Where(at => at is not null).ToList();
            if (days.Zip(days.Skip(1)).Any(d => d.First >= d.Second)) yield return "A break must end after the first round's start and after the breaks before it.";
        }
    }
}

/// <summary>The break going on, and the time left of it.</summary>
public sealed record TournamentBreak(RoundBreak Break, RoundClock Clock, DateTimeOffset? StartedAt = null);

/// <summary>A line of the timetable: a round, or a break when <see cref="Break"/> is set.</summary>
/// <param name="Number">The round, or the one the break comes after.</param>
/// <param name="StartsAt">When it started or should start; null when that can't be told.</param>
public sealed record ScheduleItem(int Number, bool Elimination, bool Final, RoundBreak? Break, DateTimeOffset? StartsAt, int? Minutes, bool Done, bool Now);

public sealed partial record Tournament
{
    /// <summary>A break between two rounds, until the next one starts.</summary>
    public TournamentBreak? Break { get; init; }

    private int FinishedRounds => Rounds.Count(r => r.State == RoundState.Finished);

    /// <summary>
    /// Changes the planned times and breaks, at any point. A break added after the round just finished starts now:
    /// the moment it would have started by itself has passed. One going on follows its plan.
    /// </summary>
    public Tournament ChangeSchedule(TournamentSchedule? schedule, DateTimeOffset now)
    {
        if (schedule is null) throw new InvalidOperationException("A tournament setting is out of range.");
        var after = this with { Rules = Checked(Rules with { Schedule = schedule }) };
        var (planned, plan) = (PlannedAfter(FinishedRounds), after.PlannedAfter(FinishedRounds));
        if (planned == plan || Current is not { State: not RoundState.Playing }) return after;
        if (Break is null) return planned is null ? after with { Break = after.PlannedBreak(now) } : after;
        return Break.Break == planned ? after with { Break = after.PlannedBreak(Break.StartedAt ?? now) } : after;
    }

    /// <summary>Everyone rests from now: a break that wasn't planned.</summary>
    public Tournament StartBreak(int minutes, string? name, DateTimeOffset now)
    {
        if (!CanStartBreak) throw new InvalidOperationException("A break can start once a round is finished.");
        if (minutes is < 1 or > TournamentSchedule.MaxBreakMinutes) throw new InvalidOperationException($"Enter a break of 1 to {TournamentSchedule.MaxBreakMinutes} minutes.");
        if (name?.Length > TournamentSchedule.MaxNameLength) throw new InvalidOperationException($"The name of a break can be at most {TournamentSchedule.MaxNameLength} characters.");
        return this with { Break = Resting(new RoundBreak(FinishedRounds, minutes, name), now, now.AddMinutes(minutes)) };
    }

    /// <summary>Between two rounds, also once the next is paired.</summary>
    [JsonIgnore] public bool CanStartBreak => !IsOver && Current is { State: not RoundState.Playing } && FinishedRounds > 0;

    public Tournament EndBreak() => this with { Break = null };

    private static TournamentBreak Resting(RoundBreak b, DateTimeOffset now, DateTimeOffset end) => new(b, new RoundClock(end - now, end), now);

    /// <summary>The planned break after the round just finished, starting now.</summary>
    private TournamentBreak? PlannedBreak(DateTimeOffset now) =>
        !IsOver && PlannedAfter(FinishedRounds) is { } b && EndOf(b, now) is var end && end > now ? Resting(b, now, end) : null;

    private RoundBreak? PlannedAfter(int round) => Rules.Schedule.Breaks.FirstOrDefault(b => b.AfterRound == round);

    /// <summary>When a planned break ends that starts then. One until a time that has passed is over at once.</summary>
    private static DateTimeOffset EndOf(RoundBreak b, DateTimeOffset from) =>
        b.Until is not { } until ? from.AddMinutes(b.Minutes) : until > from ? until : from;

    /// <summary>
    /// When a round starts if everything goes to plan, counted from the start of its day. Null when that has no time, and
    /// after untimed rounds, which end when they end.
    /// </summary>
    private DateTimeOffset? Announced(int round)
    {
        var day = Rules.Schedule.Breaks.Where(b => b.Until is not null && b.AfterRound < round).MaxBy(b => b.AfterRound);
        var first = day is null ? 1 : day.AfterRound + 1;
        var start = day is null ? Rules.Schedule.StartsAt : day.Until;
        if (round == first) return start;
        if (Rules.RoundMinutes is not { } minutes) return null;
        return start?.AddMinutes(Enumerable.Range(first, round - first).Sum(r => minutes + (PlannedAfter(r)?.Minutes ?? Rules.Schedule.GapMinutes)));
    }

    private static TournamentBreak Extend(TournamentBreak b, TimeSpan time, DateTimeOffset now)
    {
        var before = b.Clock.Remaining(now);
        var left = before + time;
        if (left < TimeSpan.Zero) left = TimeSpan.Zero;
        // One until a set time may be longer already.
        var most = TimeSpan.FromMinutes(TournamentSchedule.MaxBreakMinutes);
        if (most < before) most = before;
        if (left > most) left = most;
        return b with { Clock = new(left, now + left) };
    }

    /// <summary>
    /// The timetable: the rounds played, then those to come as the rules and the number of players make them. Times that
    /// have passed are the real ones; when play runs late the rest move with it, but never earlier than announced.
    /// </summary>
    /// <param name="now">What is still to come starts no earlier than this, and a round running over its time ends no earlier.</param>
    public IReadOnlyList<ScheduleItem> Timetable(DateTimeOffset now)
    {
        var minutes = Rules.RoundMinutes;
        var rounds = Rounds.Select(r => (r.Number, r.Elimination, r.Final, Actual: (TournamentRound?)r)).ToList();
        if (!IsOver) rounds.AddRange(ToCome().Select(r => (r.Number, r.Elimination, r.Final, Actual: (TournamentRound?)null)));

        var items = new List<ScheduleItem>();
        // When the round or break before ended or should end, with the time between.
        DateTimeOffset? free = null;
        for (var i = 0; i < rounds.Count; i++)
        {
            var (number, elimination, final, actual) = rounds[i];
            var start = actual?.StartedAt ?? NotPast(Later(Announced(number), free));
            items.Add(new(number, elimination, final, null, start, minutes, actual?.State == RoundState.Finished, actual?.State == RoundState.Playing));
            var end = actual?.FinishedAt ?? (minutes is not { } length ? null
                : actual is { State: RoundState.Playing, Clock: { } clock } ? now + clock.Remaining(now)
                : start?.AddMinutes(length));

            if (i == rounds.Count - 1) break;
            var resting = Break is { } on && on.Break.AfterRound == number ? on : null;
            if ((resting?.Break ?? PlannedAfter(number)) is not { } rest)
            {
                free = end?.AddMinutes(Rules.Schedule.GapMinutes);
                continue;
            }
            // Over once the next round has started, or when the organizer ended it.
            var over = resting is null && actual?.State == RoundState.Finished;
            var from = resting is not null ? resting.StartedAt ?? resting.Clock.EndsAt?.AddMinutes(-rest.Minutes)
                : over ? end
                : NotPast(Later(minutes is { } planned ? Announced(number)?.AddMinutes(planned) : null, end));
            items.Add(new(number, elimination, false, rest, from, rest.Until is null ? rest.Minutes : null, over, resting is not null));
            free = resting is not null ? resting.Clock.EndsAt : over ? end : from is { } begins ? EndOf(rest, begins) : rest.Until;
        }
        return items;

        DateTimeOffset? NotPast(DateTimeOffset? at) => at < now ? now : at;
    }

    private static DateTimeOffset? Later(DateTimeOffset? a, DateTimeOffset? b) => a is null ? b : b is null || a > b ? a : b;

    /// <summary>The rounds still to be paired, if nobody leaves. Elimination rounds need the number of players.</summary>
    private IEnumerable<(int Number, bool Elimination, bool Final)> ToCome()
    {
        var left = NextPlayers;
        var number = Rounds.Count;
        var cut = Rules.Format == TournamentFormat.RoundRobinThenElimination;
        if (Rules.HasRoundRobin && Current is not { Elimination: true })
        {
            if (cut && number == Rules.Rounds && Current!.State == RoundState.Finished) cut = false; // made already
            while (number < Rules.Rounds) yield return (++number, false, false);
            if (cut) left = Math.Min(Rules.Qualifiers, WholeTables(left));
        }
        else if (Current is { Elimination: true, State: not RoundState.Finished } playing)
        {
            if (playing.Final) yield break;
            left = Staying(left, playing.Tables.Count, playing.Byes.Count);
        }
        if (!Rules.HasElimination || left < TableSize) yield break;
        while (left > TableSize)
        {
            yield return (++number, true, false);
            left = SubstitutesFor(left) is > 0 and var extra ? Staying(left, (left + extra) / TableSize, 0) : Staying(left, left / TableSize, left % TableSize);
        }
        yield return (++number, true, true);
    }

    /// <summary>How many go on after an elimination round.</summary>
    private int Staying(int players, int tables, int byes)
    {
        if (Rules.Elimination == EliminationRule.LowestTotals) return WholeTables(players - Rules.OutPerRound);
        var stay = (tables * Rules.AdvancePerTable + byes + TableSize - 1) / TableSize * TableSize;
        return Math.Max(TableSize, stay >= players ? WholeTables(players - 1) : stay);
    }
}
