namespace MahjongSessionKeeper.Domain.Tournaments;

/// <summary>Where a player stands in a round being played, and what takes them to the next stage.</summary>
/// <param name="Of">How many players are still in.</param>
/// <param name="Total">Their total so far, in tenths, with this round as it stands.</param>
public sealed record Advancing(int Of, int Total)
{
    /// <summary>Their place by total among those still in, with this round as it stands. Null before there is anything to rank.</summary>
    public int? Place { get; init; }

    /// <summary>Someone goes out: after this round, or after round <see cref="AfterRound"/>.</summary>
    public bool Cut { get; init; }

    /// <summary>How many go on.</summary>
    public int Stay { get; init; }

    /// <summary>The round of the cut, when it is a later one than this.</summary>
    public int? AfterRound { get; init; }

    /// <summary>The place at the table decides, not the total.</summary>
    public bool ByTable { get; init; }

    /// <summary>With <see cref="ByTable"/>: the first this many at each table go on (0 when not even every first place does)…</summary>
    public int PerTable { get; init; }

    /// <summary>…and this many of the next places, the best by this round's points.</summary>
    public int BestOfNext { get; init; }

    /// <summary>Their place at their table as it stands; null before its first hand, or when they sit out.</summary>
    public int? TablePlace { get; init; }

    /// <summary>They would go on if the round ended now; null when it is too early to say, or when <see cref="Level"/>.</summary>
    public bool? GoingOn { get; init; }

    /// <summary>Level on everything with others at the cut as it stands: the organizer would decide.</summary>
    public bool Level { get; init; }
}

public sealed partial record Tournament
{
    /// <summary>
    /// What a player needs in the current round, from the tables as they stand. Null when there is nothing to tell:
    /// they are out, no round is paired or being played, or it is the final.
    /// </summary>
    public Advancing? AdvancingOf(int player, IReadOnlyList<LiveTable> live)
    {
        ArgumentNullException.ThrowIfNull(live);
        if (Current is not { State: not RoundState.Finished, Final: false } round) return null;
        var left = In.Select(p => p.Id).ToHashSet();
        if (!left.Contains(player) || round.ReplacementOf(player) is not null) return null;

        // The round as if it ended now; tables that haven't begun have no result.
        var now = WithCurrent(round with
        {
            State = RoundState.Finished,
            Tables = [.. round.Tables.Select(t => t with { Result = live.FirstOrDefault(l => l.Number == t.Number) is { Points: { } points, Places: { } places } l ? new(l.Scores, points, places) { FormerPenalties = l.FormerPenalties, Level = l.Level } : null })],
        });
        var order = now.Standings().Where(r => left.Contains(r.Player)).ToList();
        var at = order.FindIndex(r => r.Player == player);
        // In the first round, a player whose own game hasn't begun has nothing to be ranked by yet.
        var mine = now.Current!.TableOf(player);
        var ranked = Rounds.Count > 1 || (mine is null ? now.Current.Tables.Any(t => t.Result is not null) : mine.Result is not null);
        // Players level on everything share a place.
        var me = new Advancing(left.Count, order[at].Total) { Place = ranked ? order.FindIndex(r => r.Rank == order[at].Rank) + 1 : null };
        Advancing AtCut(Advancing a) => !ranked || a.Stay >= order.Count ? a with { GoingOn = ranked ? true : null }
            : order[a.Stay - 1].Rank == order[a.Stay].Rank && order[at].Rank == order[a.Stay].Rank ? a with { Level = true }
            : a with { GoingOn = at < a.Stay };

        if (!round.Elimination)
        {
            if (Rules.Format != TournamentFormat.RoundRobinThenElimination) return me;
            var stay = Qualifying(left.Count);
            return AtCut(me with { Cut = stay < left.Count, Stay = stay, AfterRound = round.Number < Rules.Rounds ? Rules.Rounds : null });
        }

        me = me with { Cut = true, Stay = Staying(left.Count, round.Tables.Count, round.Byes.Count) };
        if (Rules.Elimination == EliminationRule.LowestTotals) return AtCut(me);

        var places = me.Stay - round.Byes.Count(left.Contains);
        me = me with { ByTable = true, PerTable = places / round.Tables.Count, BestOfNext = places % round.Tables.Count };
        if (mine is not { } table) return me with { GoingOn = true }; // sits out, and goes on
        if (table.Result is null) return me;
        // Where someone sat doesn't count for going on: level players have the same place here.
        now = now.LevelByTable();
        order = [.. now.Standings().Where(r => left.Contains(r.Player))];
        var place = now.PlaceOf(now.Current!.TableOf(player)!.Result!, Seat(table, player));
        // Ahead of them: the better places at every table (without players who left since the round began, so there may be
        // fewer than one a table), and at the tables with a result the same place with more points, then a better rank.
        var slots = now.TableSlots(now.Current, order.ToDictionary(r => r.Player, r => r.Rank)).Where(s => s.Slot > 0).ToList();
        int Unplayed(TableSlot mine) => now.Current.Tables.Where(t => t.Result is null).Sum(t => Math.Min(mine.Slot - 1, t.Seats.Count(left.Contains)));
        // Level with others at their table, they may have the first or the last of the places these share.
        var my = slots.Single(s => s.Player == player);
        var shared = slots.Where(s => s.Group == my.Group).OrderBy(s => s.Slot).ToList();
        var inAnyway = Unplayed(shared[^1]) + slots.Count(s => s.Against(shared[^1]) >= 0) <= places;
        var tied = !inAnyway && Unplayed(shared[0]) + slots.Count(s => s.Against(shared[0]) > 0) < places;
        return me with { TablePlace = place, Level = tied, GoingOn = tied ? null : inAnyway };
    }

    private static int Seat(TournamentTable table, int player) => table.Seats.ToList().IndexOf(player);

    /// <summary>How many of the players left go on from the round robin.</summary>
    private int Qualifying(int left) => Math.Max(TableSize, Math.Min(Rules.Qualifiers, WholeTables(left)));
}
