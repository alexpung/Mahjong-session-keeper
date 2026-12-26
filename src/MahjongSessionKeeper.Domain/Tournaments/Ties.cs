using System.Text.Json.Serialization;

namespace MahjongSessionKeeper.Domain.Tournaments;

/// <summary>Players level on everything at a cut, with places for only some of them: the organizer decides who goes on.</summary>
/// <param name="Places">How many of them go on.</param>
/// <param name="Through">Those the organizer chose; null until then.</param>
public sealed record CutTie(IReadOnlyList<int> Players, int Places, IReadOnlyList<int>? Through = null);

public sealed partial record TournamentRound
{
    /// <summary>The tie at the cut after this round, or null when there was none. Until it is decided its players aren't in <see cref="Out"/>.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CutTie? Tie { get; init; }

    /// <summary>
    /// Further ties, each on its own: where the first places at each table go on, players can be level at several tables.
    /// They are decided one after another.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<CutTie>? MoreTies { get; init; }

    [JsonIgnore] public IReadOnlyList<CutTie> Ties => Tie is null ? [] : [Tie, .. MoreTies ?? []];

    internal TournamentRound WithTies(IReadOnlyList<CutTie> ties) => this with { Tie = ties.FirstOrDefault(), MoreTies = ties.Count > 1 ? [.. ties.Skip(1)] : null };

    /// <summary>Of level players who went out, those the organizer chose to take the places of players who left.</summary>
    public IReadOnlyList<int> Returning { get; init; } = [];
}

public sealed partial record Tournament
{
    /// <summary>
    /// The tie the organizer has to decide before the next round can be paired, or null: at the cut itself, or among those
    /// who went out when a player who qualified has left. Players who left no longer count.
    /// </summary>
    [JsonIgnore] public CutTie? OpenTie => OpenCut ?? (FreePlaces().Tie is { Through: null } tie ? tie : null);

    private CutTie? OpenCut => OpenCuts.FirstOrDefault().Tie;

    /// <summary>The ties at the cut still to decide, with their number in <see cref="TournamentRound.Ties"/>.</summary>
    private IReadOnlyList<(int At, CutTie Tie)> OpenCuts
    {
        get
        {
            if (IsOver || Current is not { State: RoundState.Finished } last) return [];
            return [.. last.Ties.Select((tie, i) => (At: i, Tie: tie with { Players = [.. tie.Players.Where(p => Player(p) is { Withdrawn: false })] }))
                .Where(x => x.Tie.Through is null && x.Tie.Players.Count > x.Tie.Places)]; // else there is room for all of them
        }
    }

    /// <summary>Whether the organizer decided a tie and can still change that.</summary>
    [JsonIgnore] public bool TieDecided => !IsOver && Current is { State: RoundState.Finished } last && (last.Ties.Any(t => t.Through is not null) || FreePlaces().Tie?.Through is not null);

    /// <summary>The organizer chooses who of the players in <see cref="OpenTie"/> goes on.</summary>
    public Tournament DecideTie(IReadOnlyList<int> players)
    {
        ArgumentNullException.ThrowIfNull(players);
        if (OpenTie is not { } tie) throw new InvalidOperationException("There is no tie to decide.");
        var chosen = players.Distinct().ToList();
        if (chosen.Count != tie.Places || chosen.Except(tie.Players).Any()) throw new InvalidOperationException("Choose as many of the level players as there are places.");
        var round = Current!;
        if (OpenCuts is not [var (at, _), ..]) return WithCurrent(round with { Returning = chosen });
        // Also those who left meanwhile are out, should they come back.
        return WithCurrent(round.WithTies([.. round.Ties.Select((t, i) => i == at ? t with { Through = chosen } : t)]) with
        {
            Out = [.. round.Ties[at].Players.Except(chosen), .. round.Out],
            Returning = [],
        });
    }

    /// <summary>Takes back the last such choice, until the next round is paired.</summary>
    public Tournament UndoTieDecision()
    {
        if (!TieDecided) throw new InvalidOperationException("There is no tie to decide.");
        var round = Current!;
        var at = round.Ties.ToList().FindLastIndex(t => t.Through is not null);
        if (FreePlaces().Tie?.Through is not null || at < 0) return WithCurrent(round with { Returning = [] });
        return WithCurrent(round.WithTies([.. round.Ties.Select((t, i) => i == at ? t with { Through = null } : t)]) with
        {
            Out = [.. round.Out.Except(round.Ties[at].Players)],
            Returning = [],
        });
    }

    /// <summary>
    /// Who takes the places of players who qualified and left, and the tie there was for the last of these places. While
    /// that is open, those returned are only as many as there will be.
    /// </summary>
    private (IReadOnlyList<int> Back, CutTie? Tie) FreePlaces()
    {
        var free = (TableSize - In.Count % TableSize) % TableSize;
        if (free == 0 || IsOver || !NextIsElimination || OpenCut is not null || Current is not { State: RoundState.Finished, Out.Count: > 0 } last) return ([], null);
        var rows = StandingsForPlaces().Where(r => last.Out.Contains(r.Player) && !r.Withdrawn).ToList();
        if (rows.Count < free) return ([], null);
        if (rows.Count == free || rows[free - 1].Rank != rows[free].Rank) return ([.. rows.Take(free).Select(r => r.Player)], null);
        var level = rows.Where(r => r.Rank == rows[free].Rank).Select(r => r.Player).ToList();
        var ahead = rows.TakeWhile(r => r.Rank != rows[free].Rank).Select(r => r.Player).ToList();
        var chosen = level.Intersect(last.Returning).ToList();
        var tie = new CutTie(level, free - ahead.Count);
        return chosen.Count == tie.Places ? ([.. ahead, .. chosen], tie with { Through = chosen }) : ([.. ahead, .. level.Take(tie.Places)], tie);
    }

    /// <summary>Who goes out for certain when this many stay, best first in <paramref name="order"/>, and the tie at the cut if there is one.</summary>
    private static (IReadOnlyList<int> Out, CutTie? Tie) Cut<T>(IReadOnlyList<int> order, int stay, Func<int, T> result) where T : notnull
    {
        if (order.Count <= stay) return ([], null);
        var last = result(order[stay]);
        if (!result(order[stay - 1]).Equals(last)) return ([.. order.Skip(stay)], null);
        var level = order.Where(p => result(p).Equals(last)).ToList();
        var first = order.TakeWhile(p => !result(p).Equals(last)).Count();
        return ([.. order.Skip(first + level.Count)], new(level, stay - first));
    }

    /// <summary>
    /// A place at a table as it counts for going on: players who share second place take the second and the third, the
    /// better total ahead.
    /// </summary>
    /// <param name="Group">The same for players at one table who are level on their total too: which of these places is whose is open.</param>
    private sealed record TableSlot(int Player, int Slot, int Points, int Rank, (int Table, int Place, int Rank) Group)
    {
        /// <summary>How this place compares with another: above 0 when it is ahead.</summary>
        public int Against(TableSlot other) => (-Slot, Points, -Rank).CompareTo((-other.Slot, other.Points, -other.Rank));
    }

    /// <summary>
    /// The tournament with level players sharing their places in the round just finished, also where the rules put the
    /// earlier seat ahead: where one sat never decides who goes on from a table.
    /// </summary>
    private Tournament LevelByTable()
    {
        if (Rules.Game.TiesShared) return this;
        var round = Current!;
        return WithCurrent(round with
        {
            Tables = [.. round.Tables.Select(t => t.Result is not { } r ? t : t with
            {
                Result = r with
                {
                    Scores = r.Level?.Scores ?? r.Scores,
                    Points = r.Level?.Points ?? r.Points,
                    Places = [.. (r.Level?.Scores ?? r.Scores).Select(score => (r.Level?.Scores ?? r.Scores).Count(s => s > score) + 1)],
                },
            })],
        });
    }

    /// <summary>The standings that say who goes on: <see cref="LevelByTable"/> after a round decided by the places at the tables.</summary>
    private IReadOnlyList<StandingRow> StandingsForPlaces() =>
        (Current is { Elimination: true } && Rules.Elimination == EliminationRule.RoundPlacing ? LevelByTable() : this).Standings();

    private (IReadOnlyList<int> Out, IReadOnlyList<CutTie> Ties) CutByTable(HashSet<int> left, int stay) =>
        CutByTable(TableSlots(Current!, Standings().Where(r => left.Contains(r.Player)).ToDictionary(r => r.Player, r => r.Rank)), stay);

    /// <summary>The places of the players still in, by <paramref name="ranks"/> in the standings: 0 without a result at a table, and behind the last where someone replaced them.</summary>
    private List<TableSlot> TableSlots(TournamentRound round, IReadOnlyDictionary<int, int> ranks)
    {
        var slots = new List<TableSlot>();
        foreach (var (player, rank) in ranks)
        {
            if (round.ReplacementOf(player) is { } absence) slots.Add(new(player, TableSize + 1, PenaltyOf(round, absence), rank, (-player, 0, 0)));
            else if (round.TableOf(player) is not { Result: { } result } table) slots.Add(new(player, 0, 0, rank, (-player, 0, 0)));
            else
            {
                var place = PlaceOf(result, Seat(table, player));
                var level = table.Seats.Where((p, seat) => p != player && ranks.ContainsKey(p) && PlaceOf(result, seat) == place).ToList();
                var before = level.Count(p => ranks[p] < rank) + slots.Count(s => s.Group == (table.Number, place, rank));
                slots.Add(new(player, place + before, result.Points[Seat(table, player)], rank, (table.Number, place, rank)));
            }
        }
        return slots;
    }

    /// <summary>Who goes out when this many stay by their places at the tables, and the ties: at one table for its last place, or between tables for the last of all.</summary>
    private static (IReadOnlyList<int> Out, IReadOnlyList<CutTie> Ties) CutByTable(List<TableSlot> slots, int stay)
    {
        if (slots.Count <= stay) return ([], []);
        var order = slots.OrderByDescending(s => s, Comparer<TableSlot>.Create((a, b) => a.Against(b))).ToList();
        var ties = new List<CutTie>();
        void Add(IEnumerable<TableSlot> level, int places) => ties.Add(new([.. level.Select(s => s.Player)], places));

        // The last place of all, between players of different tables who are level: with whoever could swap places with them.
        var last = order[stay].Against(order[stay - 1]) == 0 ? order.Where(s => s.Against(order[stay]) == 0).Select(s => s.Group).ToHashSet() : [];
        var stays = order.Take(stay).ToHashSet();
        if (last.Count > 0) Add(order.Where(s => last.Contains(s.Group)), order.Take(stay).Count(s => last.Contains(s.Group)));
        foreach (var group in order.GroupBy(s => s.Group).Where(g => !last.Contains(g.Key)))
            if (group.Count(stays.Contains) is var places && places > 0 && places < group.Count()) Add(group, places);
        var open = ties.SelectMany(t => t.Players).ToHashSet();
        return ([.. order.Skip(stay).Select(s => s.Player).Where(p => !open.Contains(p))], ties);
    }
}
