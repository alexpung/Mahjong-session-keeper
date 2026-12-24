using System.Text.Json.Serialization;
using MahjongSessionKeeper.Domain.Rules.Custom;
using MahjongSessionKeeper.Domain.Sessions;

namespace MahjongSessionKeeper.Domain.Tournaments;

public enum PenaltyKind
{
    /// <summary>Points off the result.</summary>
    Points,
    /// <summary>Riichi sticks into the pool.</summary>
    Pool,
    /// <summary>The player couldn't win the hand.</summary>
    DeadHand,
    /// <summary>A warning: it costs nothing.</summary>
    Warning,
    /// <summary>Points off the result for being replaced.</summary>
    Replaced,
}

/// <summary>A penalty or a ruling given at a table. Corrections of the score aren't among them.</summary>
/// <param name="Former">The player's number in the tournament, when someone else has taken their seat since.</param>
/// <param name="Points">Points it cost; 0 for a dead hand or a warning.</param>
/// <param name="Hand">The hand being played when it was given; null when the game was over, or has no hands.</param>
public sealed record TablePenalty(int Seat, PenaltyKind Kind, int Points, AdjustmentReason Reason, string? Note, HandPosition? Hand, DateTimeOffset At,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Former = null)
{
    public static IReadOnlyList<TablePenalty> Of(GameSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        return [.. session.Adjustments.Where(a => a.IsPenalty).Select(a => new TablePenalty(a.Seat,
            a.Warning ? PenaltyKind.Warning : a.DeadHand ? PenaltyKind.DeadHand : a.ToPool ? PenaltyKind.Pool : PenaltyKind.Points, -a.Deltas[a.Seat], a.Reason, a.Note, HandOf(session, a), a.At, a.Former?.Id))];
    }

    private static HandPosition? HandOf(GameSession s, PointAdjustment a)
    {
        var hand = Math.Min(a.AfterHand, s.Hands.Count);
        // Another winner of the hand before may have been recorded since.
        while (hand < s.Hands.Count && s.Hands[hand] is WinRecord { SameDiscard: true }) hand++;
        // Once the rules have ended the game, there is no next hand.
        return s.Settings is CustomSettings || (hand == s.Hands.Count && s.IsOver && s.EndedEarlyAt is null) ? null : s.PositionOf(hand);
    }
}

/// <summary>A penalty in the organizer's record.</summary>
/// <param name="Reason">Null when they were replaced.</param>
/// <param name="At">Null when the time wasn't kept.</param>
public sealed record PenaltyEntry(int Round, int Table, int Player, PenaltyKind Kind, int Points, AdjustmentReason? Reason, string? Note, HandPosition? Hand, DateTimeOffset? At);

public sealed partial record Tournament
{
    /// <summary>Every penalty, dead hand and warning of the tournament, in the order of the rounds and of time.</summary>
    /// <param name="live">The tables of the round being played, as the organizer and the judges get them.</param>
    public IReadOnlyList<PenaltyEntry> PenaltyRecord(IReadOnlyList<LiveTable> live)
    {
        ArgumentNullException.ThrowIfNull(live);
        var record = new List<PenaltyEntry>();
        foreach (var round in Rounds)
        {
            var given = round.Tables.SelectMany(t =>
                ((round.State == RoundState.Finished ? t.Result?.Penalties : live.FirstOrDefault(l => l.Number == t.Number)?.Penalties) ?? [])
                .Select(p => new PenaltyEntry(round.Number, t.Number, p.Former ?? t.Seats[p.Seat], p.Kind, p.Points, p.Reason, p.Note, p.Hand, p.At)));
            var replaced = round.Absences.Where(a => a is { Substitute: not null, Penalty: > 0 })
                .Select(a => new PenaltyEntry(round.Number, round.TableOf(a.Substitute!.Value)?.Number ?? 0, a.Player, PenaltyKind.Replaced, a.Penalty, null, null, null, null));
            record.AddRange(given.OrderBy(p => p.At).Concat(replaced));
        }
        return record;
    }
}
