namespace MahjongSessionKeeper.Domain.Tournaments;

/// <summary>A rest for everyone after a round.</summary>
/// <param name="Name">What it is for ("Lunch"), or null.</param>
public sealed record RoundBreak(int AfterRound, int Minutes, string? Name = null);

/// <summary>The planned times, shown before the start. The organizer still starts each round.</summary>
public sealed record TournamentSchedule
{
    public const int MaxBreaks = 20;
    public const int MaxGapMinutes = 120;
    public const int MaxNameLength = 40;

    /// <summary>Two days: the "break" between the days of a longer tournament.</summary>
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
            if (Breaks.Any(b => b.Minutes is < 1 or > MaxBreakMinutes)) yield return $"Enter a break of 1 to {MaxBreakMinutes} minutes.";
            if (Breaks.Any(b => b.Name?.Length > MaxNameLength)) yield return $"The name of a break can be at most {MaxNameLength} characters.";
            if (Breaks.DistinctBy(b => b.AfterRound).Count() < Breaks.Count) yield return "There can be only one break after a round.";
        }
    }
}

/// <summary>The break going on, and the time left of it.</summary>
public sealed record TournamentBreak(RoundBreak Break, RoundClock Clock);

/// <summary>A line of the timetable: a round, or a break when <see cref="Break"/> is set.</summary>
/// <param name="Number">The round, or the one the break comes after.</param>
/// <param name="StartsAt">When it started or should start; null when that can't be told.</param>
public sealed record ScheduleItem(int Number, bool Elimination, bool Final, RoundBreak? Break, DateTimeOffset? StartsAt, int? Minutes, bool Done, bool Now);

public sealed partial record Tournament
{
    /// <summary>A break between two rounds, until the next one starts.</summary>
    public TournamentBreak? Break { get; init; }

    /// <summary>Changes the planned times and breaks, at any point.</summary>
    public Tournament ChangeSchedule(TournamentSchedule? schedule)
    {
        if (schedule is null) throw new InvalidOperationException("A tournament setting is out of range.");
        return this with { Rules = Checked(Rules with { Schedule = schedule }) };
    }

    /// <summary>Everyone rests from now: a break that wasn't planned.</summary>
    public Tournament StartBreak(int minutes, string? name, DateTimeOffset now)
    {
        if (!Started || IsOver || Current!.State == RoundState.Playing) throw new InvalidOperationException("A break can start once a round is finished.");
        if (minutes is < 1 or > TournamentSchedule.MaxBreakMinutes) throw new InvalidOperationException($"Enter a break of 1 to {TournamentSchedule.MaxBreakMinutes} minutes.");
        if (name?.Length > TournamentSchedule.MaxNameLength) throw new InvalidOperationException($"The name of a break can be at most {TournamentSchedule.MaxNameLength} characters.");
        return this with { Break = Resting(new RoundBreak(Rounds.Count(r => r.State == RoundState.Finished), minutes, name), now) };
    }

    public Tournament EndBreak() => this with { Break = null };

    private static TournamentBreak Resting(RoundBreak b, DateTimeOffset now)
    {
        var length = TimeSpan.FromMinutes(b.Minutes);
        return new(b, new RoundClock(length, now + length));
    }

    /// <summary>The planned break after the round just finished, starting now.</summary>
    private TournamentBreak? PlannedBreak(DateTimeOffset now) =>
        !IsOver && Rules.Schedule.Breaks.FirstOrDefault(b => b.AfterRound == Rounds.Count) is { } b ? Resting(b, now) : null;

    private static TournamentBreak Extend(TournamentBreak b, TimeSpan time, DateTimeOffset now)
    {
        var left = b.Clock.Remaining(now) + time;
        if (left < TimeSpan.Zero) left = TimeSpan.Zero;
        var most = TimeSpan.FromMinutes(TournamentSchedule.MaxBreakMinutes);
        if (left > most) left = most;
        return b with { Clock = new(left, now + left) };
    }

    /// <summary>
    /// The timetable: the rounds played, then those to come as the rules and the number of players make them. Times that
    /// have passed are the real ones; when play runs late the rest move with it, but never earlier than announced.
    /// </summary>
    public IReadOnlyList<ScheduleItem> Timetable()
    {
        var plan = Rules.Schedule;
        var rounds = Rounds.Select(r => (r.Number, r.Elimination, r.Final, Actual: (TournamentRound?)r)).ToList();
        if (!IsOver) rounds.AddRange(ToCome().Select(r => (r.Number, r.Elimination, r.Final, Actual: (TournamentRound?)null)));

        var items = new List<ScheduleItem>();
        DateTimeOffset? planned = plan.StartsAt, expected = null;
        for (var i = 0; i < rounds.Count; i++)
        {
            var (number, elimination, final, actual) = rounds[i];
            var minutes = Rules.RoundMinutes;
            var start = actual?.StartedAt ?? Later(planned, expected);
            items.Add(new(number, elimination, final, null, start, minutes, actual?.State == RoundState.Finished, actual?.State == RoundState.Playing));
            expected = actual?.FinishedAt ?? actual?.Clock?.EndsAt ?? start?.AddMinutes(minutes ?? 0);
            planned = planned?.AddMinutes(minutes ?? 0);
            // Untimed rounds end when they end: nothing after them can be told.
            if (minutes is null) (planned, expected) = (null, actual?.FinishedAt);

            if (i == rounds.Count - 1) break;
            var resting = Break is { } now && now.Break.AfterRound == number ? now : null;
            if ((resting?.Break ?? plan.Breaks.FirstOrDefault(b => b.AfterRound == number)) is { } rest)
            {
                var from = resting is null ? Later(planned, expected) : resting.Clock.EndsAt?.AddMinutes(-rest.Minutes);
                items.Add(new(number, elimination, false, rest, from, rest.Minutes, rounds[i + 1].Actual?.State is RoundState.Playing or RoundState.Finished, resting is not null));
                expected = resting?.Clock.EndsAt ?? from?.AddMinutes(rest.Minutes);
                planned = planned?.AddMinutes(rest.Minutes);
            }
            else
            {
                expected = expected?.AddMinutes(plan.GapMinutes);
                planned = planned?.AddMinutes(plan.GapMinutes);
            }
        }
        return items;
    }

    private static DateTimeOffset? Later(DateTimeOffset? a, DateTimeOffset? b) => a is null ? b : b is null || a > b ? a : b;

    /// <summary>The rounds still to be paired, if nobody leaves. Elimination rounds need the number of players.</summary>
    private IEnumerable<(int Number, bool Elimination, bool Final)> ToCome()
    {
        var left = In.Count;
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
