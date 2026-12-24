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

    private CutTie? OpenCut
    {
        get
        {
            if (IsOver || Current is not { State: RoundState.Finished, Tie: { Through: null } tie }) return null;
            var left = tie.Players.Where(p => Player(p) is { Withdrawn: false }).ToList();
            return left.Count > tie.Places ? tie with { Players = left } : null; // else there is room for all of them
        }
    }

    /// <summary>Whether the organizer decided a tie and can still change that.</summary>
    [JsonIgnore] public bool TieDecided => !IsOver && Current is { State: RoundState.Finished } last && (last.Tie?.Through is not null || FreePlaces().Tie?.Through is not null);

    /// <summary>The organizer chooses who of the players in <see cref="OpenTie"/> goes on.</summary>
    public Tournament DecideTie(IReadOnlyList<int> players)
    {
        ArgumentNullException.ThrowIfNull(players);
        if (OpenTie is not { } tie) throw new InvalidOperationException("There is no tie to decide.");
        var chosen = players.Distinct().ToList();
        if (chosen.Count != tie.Places || chosen.Except(tie.Players).Any()) throw new InvalidOperationException("Choose as many of the level players as there are places.");
        var round = Current!;
        if (OpenCut is null) return WithCurrent(round with { Returning = chosen });
        // Also those who left meanwhile are out, should they come back.
        return WithCurrent(round with { Tie = round.Tie! with { Through = chosen }, Out = [.. round.Tie.Players.Except(chosen), .. round.Out], Returning = [] });
    }

    /// <summary>Takes back the last such choice, until the next round is paired.</summary>
    public Tournament UndoTieDecision()
    {
        if (!TieDecided) throw new InvalidOperationException("There is no tie to decide.");
        var round = Current!;
        if (FreePlaces().Tie?.Through is not null || round.Tie is not { } tie) return WithCurrent(round with { Returning = [] });
        return WithCurrent(round with { Tie = tie with { Through = null }, Out = [.. round.Out.Except(tie.Players)], Returning = [] });
    }

    /// <summary>
    /// Who takes the places of players who qualified and left, and the tie there was for the last of these places. While
    /// that is open, those returned are only as many as there will be.
    /// </summary>
    private (IReadOnlyList<int> Back, CutTie? Tie) FreePlaces()
    {
        var free = (TableSize - In.Count % TableSize) % TableSize;
        if (free == 0 || IsOver || !NextIsElimination || OpenCut is not null || Current is not { State: RoundState.Finished, Out.Count: > 0 } last) return ([], null);
        var rows = Standings().Where(r => last.Out.Contains(r.Player) && !r.Withdrawn).ToList();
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
}
