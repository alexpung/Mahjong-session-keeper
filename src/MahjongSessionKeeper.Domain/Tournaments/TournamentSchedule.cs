using System.Text.Json.Serialization;
using MahjongSessionKeeper.Domain.Sessions;

namespace MahjongSessionKeeper.Domain.Tournaments;

/// <summary>A rest for everyone after a round.</summary>
/// <param name="Minutes">Its length; not used with <paramref name="Until"/>.</param>
/// <param name="Name">What it is for ("Lunch"), or null.</param>
/// <param name="Until">When the next round starts, however late the one before ends: for the next day.</param>
public sealed record RoundBreak(int AfterRound, int Minutes, string? Name = null, DateTimeOffset? Until = null);

/// <summary>Which rounds a <see cref="RoundPlan"/> is for.</summary>
public enum PlannedRounds
{
    /// <summary>The round with a number.</summary>
    One,
    /// <summary>Every elimination round, the final too unless it has its own.</summary>
    Elimination,
    Final,
}

/// <summary>How long a round is.</summary>
/// <param name="Minutes">Its time on the clock; null for no clock.</param>
/// <param name="ExtraHands">Hands played after the one in progress when the clock runs out.</param>
/// <param name="GameRounds">The length of the games in rounds of play; null for the length in the game's rules.</param>
public sealed record RoundLength(int? Minutes, int ExtraHands = 0, int? GameRounds = null);

/// <summary>A length of its own for one round, the elimination rounds or the final.</summary>
/// <param name="Round">The round's number, with <see cref="PlannedRounds.One"/>.</param>
public sealed record RoundPlan(PlannedRounds For, RoundLength Length, int? Round = null);

/// <summary>The end of a stage: everyone's points so far are added up, and this much of them counts from then on.</summary>
/// <param name="AfterRound">The last round of the stage; null for the last round-robin round, where elimination rounds follow.</param>
public sealed record CarryOver(int Percent, int? AfterRound = null);

/// <summary>The planned times, shown before the start. The organizer still starts each round.</summary>
public sealed record TournamentSchedule
{
    public const int MaxBreaks = 20;
    public const int MaxRoundPlans = 20;
    public const int MaxCarryOvers = 20;
    public const int MaxGapMinutes = 120;
    public const int MaxNameLength = 40;

    /// <summary>Two days. A break until a set time can be longer.</summary>
    public const int MaxBreakMinutes = 2880;

    /// <summary>When the first round is to start; null to show only the order.</summary>
    public DateTimeOffset? StartsAt { get; init; }

    /// <summary>Time between rounds without a break, to finish hands and change seats.</summary>
    public int GapMinutes { get; init; } = 10;

    public IReadOnlyList<RoundBreak> Breaks { get; init; } = [];

    /// <summary>The rounds that are longer, shorter or untimed, unlike the others.</summary>
    public IReadOnlyList<RoundPlan> Rounds { get; init; } = [];

    /// <summary>Where only part of the points goes on to the next stage.</summary>
    public IReadOnlyList<CarryOver> CarryOvers { get; init; } = [];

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
        if (CarryOvers is null || CarryOvers.Count > MaxCarryOvers || CarryOvers.Any(c => c is null or { AfterRound: < 1 or > Tournament.MaxPlayers }))
            yield return "A tournament setting is out of range.";
        else if (CarryOvers.Any(c => c.Percent is < 0 or > 100)) yield return "Enter a carry-over from 0 to 100 percent.";
        if (Rounds is null || Rounds.Count > MaxRoundPlans || Rounds.Any(r => r is not { Length: not null } || !Enum.IsDefined(r.For)))
        {
            yield return "A tournament setting is out of range.";
            yield break;
        }
        if (Rounds.Any(r => r.For == PlannedRounds.One && r.Round is null or < 1 or > Tournament.MaxPlayers)) yield return "Enter the number of the round with its own length.";
        if (Rounds.Any(r => r.Length.Minutes is < 5 or > TournamentRules.MaxRoundMinutes)) yield return $"Enter a round time from 5 to {TournamentRules.MaxRoundMinutes} minutes.";
        if (Rounds.Any(r => r.Length.ExtraHands is < 0 or > GameSession.MaxExtraHands)) yield return "The extra hands are out of range.";
        if (Rounds.DistinctBy(r => (r.For, r.For == PlannedRounds.One ? r.Round : null)).Count() < Rounds.Count) yield return "A round can have only one length of its own.";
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
    /// Changes the planned times and breaks, and the length of rounds not yet started, at any point. A break added after the round just finished starts now:
    /// the moment it would have started by itself has passed. One going on follows its plan.
    /// </summary>
    public Tournament ChangeSchedule(TournamentSchedule? schedule, DateTimeOffset now)
    {
        if (schedule is null) throw new InvalidOperationException("A tournament setting is out of range.");
        var after = (this with { Rules = Checked(Rules with { Schedule = schedule }) }).WithPlannedLength();
        var (planned, plan) = (PlannedAfter(FinishedRounds), after.PlannedAfter(FinishedRounds));
        if (planned == plan || Current is not { State: not RoundState.Playing }) return after;
        if (Break is null) return planned is null ? after with { Break = after.PlannedBreak(now) } : after;
        return Break.Break == planned ? after with { Break = after.PlannedBreak(Break.StartedAt ?? now) } : after;
    }

    /// <summary>The length of a round: the one it was paired with, or the planned one.</summary>
    public RoundLength LengthOf(TournamentRound round) => round.Length ?? Rules.LengthOf(round.Number, round.Elimination, round.Final);

    /// <summary>The length of the current round's games.</summary>
    [JsonIgnore] public SettingsSnapshot CurrentGame => Current is { } round && LengthOf(round).GameRounds is { } rounds ? Rules.Game with { Rounds = rounds } : Rules.Game;

    /// <summary>A round that is paired but hasn't started takes the length planned now.</summary>
    private Tournament WithPlannedLength() =>
        Current is { State: RoundState.Paired } round && Rules.LengthOf(round.Number, round.Elimination, round.Final) is var length && length != LengthOf(round)
            ? WithCurrent(round with { Length = length, Clock = ClockFor(length) })
            : this;

    private static RoundClock? ClockFor(RoundLength length) => length.Minutes is { } minutes ? new RoundClock(TimeSpan.FromMinutes(minutes)) : null;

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
    /// <param name="minutes">The time of each round from the first on; null for an untimed one.</param>
    private DateTimeOffset? Announced(int round, IReadOnlyList<int?> minutes)
    {
        var day = Rules.Schedule.Breaks.Where(b => b.Until is not null && b.AfterRound < round).MaxBy(b => b.AfterRound);
        var first = day is null ? 1 : day.AfterRound + 1;
        var start = day is null ? Rules.Schedule.StartsAt : day.Until;
        if (round == first) return start;
        var before = Enumerable.Range(first, round - first).ToList();
        if (before.Any(r => minutes[r - 1] is null)) return null;
        return start?.AddMinutes(before.Sum(r => minutes[r - 1]!.Value + (PlannedAfter(r)?.Minutes ?? Rules.Schedule.GapMinutes)));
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
        var rounds = Rounds.Select(r => (r.Number, r.Elimination, r.Final, Actual: (TournamentRound?)r)).ToList();
        if (!IsOver) rounds.AddRange(ToCome().Select(r => (r.Number, r.Elimination, r.Final, Actual: (TournamentRound?)null)));

        List<int?> lengths = [.. rounds.Select(r => (r.Actual is { } a ? LengthOf(a) : Rules.LengthOf(r.Number, r.Elimination, r.Final)).Minutes)];

        var items = new List<ScheduleItem>();
        // When the round or break before ended or should end, with the time between.
        DateTimeOffset? free = null;
        for (var i = 0; i < rounds.Count; i++)
        {
            var (number, elimination, final, actual) = rounds[i];
            var minutes = lengths[i];
            var start = actual?.StartedAt ?? NotPast(Later(Announced(number, lengths), free));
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
                : NotPast(Later(minutes is { } planned ? Announced(number, lengths)?.AddMinutes(planned) : null, end));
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
        if (!Rules.HasElimination || left + SubstitutesFor(left) < TableSize) yield break;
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
