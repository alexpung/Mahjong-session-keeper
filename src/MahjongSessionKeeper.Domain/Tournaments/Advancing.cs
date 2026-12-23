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

    /// <summary>They would go on if the round ended now; null when it is too early to say.</summary>
    public bool? GoingOn { get; init; }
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
            Tables = [.. round.Tables.Select(t => t with { Result = live.FirstOrDefault(l => l.Number == t.Number) is { Points: { } points, Places: { } places } l ? new(l.Scores, points, places) { FormerPenalties = l.FormerPenalties } : null })],
        });
        var order = now.Standings().Where(r => left.Contains(r.Player)).ToList();
        var at = order.FindIndex(r => r.Player == player);
        // In the first round, a player whose own game hasn't begun has nothing to be ranked by yet.
        var mine = now.Current!.TableOf(player);
        var ranked = Rounds.Count > 1 || (mine is null ? now.Current.Tables.Any(t => t.Result is not null) : mine.Result is not null);
        var me = new Advancing(left.Count, order[at].Total) { Place = ranked ? at + 1 : null };

        if (!round.Elimination)
        {
            if (Rules.Format != TournamentFormat.RoundRobinThenElimination) return me;
            var stay = Qualifying(left.Count);
            return me with
            {
                Cut = stay < left.Count, Stay = stay, AfterRound = round.Number < Rules.Rounds ? Rules.Rounds : null,
                GoingOn = ranked ? at < stay : null,
            };
        }

        me = me with { Cut = true, Stay = Staying(left.Count, round.Tables.Count, round.Byes.Count) };
        if (Rules.Elimination == EliminationRule.LowestTotals) return me with { GoingOn = ranked ? at < me.Stay : null };

        var places = me.Stay - round.Byes.Count(left.Contains);
        me = me with { ByTable = true, PerTable = places / round.Tables.Count, BestOfNext = places % round.Tables.Count };
        if (mine is not { } table) return me with { GoingOn = true }; // sits out, and goes on
        if (table.Result is not { } result) return me;
        var place = PlaceOf(result, Seat(table, player));
        // Ahead of them: the better places at every table (without players who left since the round began, so there may be
        // fewer than one a table), and at the tables with a result the same place with more points.
        var ahead = now.Current.Tables.Where(t => t.Result is null).Sum(t => Math.Min(place - 1, t.Seats.Count(left.Contains)))
            + order.Select((r, i) => (r.Player, Index: i)).Count(o => o.Player != player && now.Current.TableOf(o.Player) is { Result: { } other } t
                && (-PlaceOf(other, Seat(t, o.Player)), other.Points[Seat(t, o.Player)], -o.Index).CompareTo((-place, result.Points[Seat(table, player)], -at)) > 0);
        return me with { TablePlace = place, GoingOn = ahead < places };
    }

    private static int Seat(TournamentTable table, int player) => table.Seats.ToList().IndexOf(player);

    /// <summary>How many of the players left go on from the round robin.</summary>
    private int Qualifying(int left) => Math.Max(TableSize, Math.Min(Rules.Qualifiers, WholeTables(left)));
}
