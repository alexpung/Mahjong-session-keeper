using System.Text.Json.Serialization;
using MahjongSessionKeeper.Domain.Rules;
using MahjongSessionKeeper.Domain.Sessions;

namespace MahjongSessionKeeper.Domain.Tournaments;

/// <summary>A player missing from their table: waited for, or replaced for the rest of the round.</summary>
/// <param name="GraceMinutes">How long the table waits, from the start of the round.</param>
/// <param name="Substitute">Who plays in their place, or null while they are waited for.</param>
/// <param name="Penalty">Points off their tournament result for the round, for being replaced. Those they were given at the table come on top.</param>
/// <param name="Hands">How many hands their table had played by then: what was won in those is still theirs.</param>
public sealed record Absence(int Player, int GraceMinutes, int? Substitute = null, int Penalty = 0, int Hands = 0);

public sealed partial record TournamentRound
{
    /// <summary>Players missing from their table, and those replaced.</summary>
    public IReadOnlyList<Absence> Absences { get; init; } = [];

    /// <summary>The players still waited for.</summary>
    [JsonIgnore] public IEnumerable<Absence> Awaited => Absences.Where(a => a.Substitute is null);

    /// <summary>The replaced player's part of this round, or null.</summary>
    public Absence? ReplacementOf(int player) => Absences.FirstOrDefault(a => a.Player == player && a.Substitute is not null);

    /// <summary>Who won a hand at a table: whoever sat there at the time.</summary>
    public int WinnerOf(TournamentTable table, TableHand hand)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(hand);
        var seated = table.Seats[hand.Seat];
        return Absences.FirstOrDefault(a => a.Substitute == seated && hand.Hand < a.Hands)?.Player ?? seated;
    }

    /// <summary>Points of the penalties a replaced player had been given at the table: those are still theirs.</summary>
    /// <param name="live">The tables as they stand, while the round is being played.</param>
    public int EarlierPenalty(Absence absence, IReadOnlyList<LiveTable>? live = null)
    {
        ArgumentNullException.ThrowIfNull(absence);
        if (absence.Substitute is not { } substitute || TableOf(substitute) is not { } table) return 0;
        var former = table.Result is { } result ? result.FormerPenalties : live?.FirstOrDefault(l => l.Number == table.Number)?.FormerPenalties;
        return former?.GetValueOrDefault(absence.Player) ?? 0;
    }

    /// <summary>When the wait for a missing player is over; null until the round starts.</summary>
    public DateTimeOffset? WaitEnds(Absence absence) => StartedAt?.AddMinutes(absence.GraceMinutes);
}

public sealed partial record Tournament
{
    public const int MaxGraceMinutes = 60;

    /// <summary>Whether the current round is certainly the last: a replaced player has no next one to come back in.</summary>
    [JsonIgnore] public bool IsLastRound => Current is { } round && (round.Final || (Rules.Format == TournamentFormat.RoundRobin && round.Number >= Rules.Rounds));

    /// <summary>Whether players go out after the current round.</summary>
    [JsonIgnore] public bool PlayersGoOut => Current is { Final: false } round &&
        (round.Elimination || (Rules.Format == TournamentFormat.RoundRobinThenElimination && round.Number >= Rules.Rounds));

    /// <summary>A player hasn't turned up: their table waits this long from the start of the round.</summary>
    public Tournament WaitFor(int player, int minutes)
    {
        var round = Unfinished();
        if (round.TableOf(player) is null) throw new InvalidOperationException("That player isn't at a table in this round.");
        if (minutes is < 1 or > MaxGraceMinutes) throw new InvalidOperationException($"Enter a wait of 1 to {MaxGraceMinutes} minutes.");
        return WithCurrent(round with { Absences = [.. round.Absences.Where(a => a.Player != player), new(player, minutes)] });
    }

    /// <summary>The missing player is at their table.</summary>
    public Tournament Arrived(int player)
    {
        var round = Unfinished();
        if (round.ReplacementOf(player) is not null) throw new InvalidOperationException("Someone else plays in their place already.");
        return WithCurrent(round with { Absences = [.. round.Absences.Where(a => a.Player != player)] });
    }

    /// <summary>
    /// Someone else plays on in a player's seat for the rest of the round, with the score as it is. The player gets only
    /// the penalties for the round, and is back in the next one unless they are disqualified.
    /// </summary>
    /// <param name="substitute">A replacement player who isn't at a table.</param>
    /// <param name="hands">How many hands their table has played.</param>
    public Tournament Replace(int player, int substitute, int penalty, bool disqualify, int hands = 0)
    {
        if (Current is not { State: RoundState.Playing } round) throw new InvalidOperationException("No round is being played.");
        if (round.TableOf(player) is null) throw new InvalidOperationException("That player isn't at a table in this round.");
        if (Need(substitute) is not { Substitute: true, Withdrawn: false } || round.Has(substitute)) throw new InvalidOperationException("Choose a replacement player who isn't at a table.");
        if (penalty is < 0 or > PointAdjustment.MaxAmount) throw new InvalidOperationException("Enter the points of the penalty.");
        var tables = Seated(round, player, substitute);
        // A replacement player who has to go in turn: it is still the first player's place.
        if (Need(player).Substitute)
            return WithCurrent(round with { Tables = tables, Absences = [.. round.Absences.Where(a => a.Player != player).Select(a => a.Substitute == player ? a with { Substitute = substitute } : a)] });

        var grace = round.Absences.FirstOrDefault(a => a.Player == player)?.GraceMinutes ?? 0;
        var after = WithCurrent(round with { Tables = tables, Absences = [.. round.Absences.Where(a => a.Player != player), new(player, grace, substitute, penalty, hands)] });
        return disqualify ? after.With(Need(player) with { WithdrawnAfter = Need(player).WithdrawnAfter ?? FinishedRounds, Disqualified = true }) : after;
    }

    /// <summary>Undoes a replacement, and a disqualification with it: the player takes the seat with the score as it is.</summary>
    public Tournament PutBack(int player)
    {
        if (Current is not { State: RoundState.Playing } round) throw new InvalidOperationException("No round is being played.");
        if (round.ReplacementOf(player) is not { Substitute: { } substitute }) throw new InvalidOperationException("Nobody plays in that player's place.");
        var after = WithCurrent(round with { Tables = Seated(round, substitute, player), Absences = [.. round.Absences.Where(a => a.Player != player && a.Player != substitute)] });
        return Need(player) is { Disqualified: true } out_ ? after.With(out_ with { WithdrawnAfter = null, Disqualified = false }) : after;
    }

    private static IReadOnlyList<TournamentTable> Seated(TournamentRound round, int gone, int instead) =>
        [.. round.Tables.Select(t => t.Seats.Contains(gone) ? t with { Seats = [.. t.Seats.Select(p => p == gone ? instead : p)] } : t)];

    private TournamentRound Unfinished() => Current is { State: not RoundState.Finished } round ? round : throw new InvalidOperationException("No round is being played.");

    /// <summary>A replaced player's result for the round, in tenths.</summary>
    private int PenaltyOf(TournamentRound round, Absence absence)
    {
        var points = absence.Penalty + round.EarlierPenalty(absence);
        return Rules.Game.Ruleset == RulesetKind.Japanese ? -points / 100 : -points * 10;
    }
}
