using MahjongSessionKeeper.Api.Sessions;
using MahjongSessionKeeper.Domain.Rules.Custom;
using MahjongSessionKeeper.Domain.Rules.Japanese;
using MahjongSessionKeeper.Domain.Sessions;
using MahjongSessionKeeper.Domain.Tournaments;

namespace MahjongSessionKeeper.Api.Tournaments;

/// <summary>
/// What players and judges may do to a tournament table's game. There is no scorekeeper: what a player declares is
/// recorded at once, and only a judge can take anything back. Refusals are exceptions whose messages are fit to show:
/// <see cref="InvalidOperationException"/> when it can't be done (any more), <see cref="FormatException"/> when it makes no sense.
/// </summary>
public static class TableRules
{
    private const string MovedOn = "The table has moved on since. Look at it again.";
    private const string TooFewForRiichi = "Riichi needs 1,000 points under these rules.";
    private const string OnlyScores = "Hands aren't entered in the app under these rules. A judge enters the final scores.";
    private const string AskJudge = "Only a judge can take back a riichi.";

    /// <summary>The table after a player's call.</summary>
    public static SessionDocument Apply(SessionDocument table, int seat, PlayerCall call, DateTimeOffset now)
    {
        switch (call.Action)
        {
            case PlayerAction.CallJudge:
                return table.JudgeWanted is { Coming: false } ? table : table with { JudgeWanted = new(seat, now) };
            case PlayerAction.CancelJudge:
                return table.JudgeWanted is null ? table : table with { JudgeWanted = null };
        }

        var s = table.Snapshot.ToSession();
        if (s.Settings is CustomSettings) throw new InvalidOperationException(OnlyScores);
        var here = call.Hand == s.Hands.Count;
        switch (call.Action)
        {
            case PlayerAction.Win:
                if (call.Win is not { } win) throw new FormatException("The declared win is empty.");
                // Saying "no riichi" after declaring one would take the stick back.
                var declared = here ? s.PendingRiichi[seat] : s.IsLastRonHand(call.Hand) && s.LastRonWinners[0].RiichiSeats[seat];
                if (declared && win.Riichi == false) throw new InvalidOperationException(AskJudge);
                return Saved(table, win.ApplyTo(s, seat, call.Hand, now), null);

            case PlayerAction.CancelDraw:
                return here && s.DrawCalled ? Saved(table, s.CallDraw(false), null) : table;
        }

        if (s.IsOver) throw new InvalidOperationException("The session is over.");
        if (!here) throw new InvalidOperationException("That hand is already over.");
        switch (call.Action)
        {
            case PlayerAction.Riichi:
                return s.PendingRiichi[seat] ? table : Saved(table, Riichi(s, seat), table.Calls);

            case PlayerAction.Draw when s.Settings is not JapaneseSettings:
                return Saved(table, s.RecordDraw(now), null);

            case PlayerAction.Draw:
                return s.DrawCalled ? table : WhenAllAnswered(table, s.CallDraw(true), [], now);

            case PlayerAction.AbortiveDraw:
                return Saved(table, s.RecordRiichiDraw(new bool[GameSession.MaxPlayers], abortive: true, now), null);

            case PlayerAction.Tenpai:
                if (!s.DrawCalled) throw new InvalidOperationException("Nobody is asking who was ready.");
                var answers = (table.Calls ?? []).Where(c => c.Kind == TableCallKind.Tenpai && c.Hand == call.Hand && c.Seat != seat)
                    .Append(new TableCall(Guid.NewGuid(), seat, call.Hand, now, TableCallKind.Tenpai, Ready: call.Ready)).ToList();
                return WhenAllAnswered(table, s, answers, now);

            default:
                throw new FormatException("Unknown action.");
        }
    }

    /// <summary>Records the draw once everyone has said whether they were ready; players in riichi were, and a dead hand wasn't.</summary>
    private static SessionDocument WhenAllAnswered(SessionDocument table, GameSession s, IReadOnlyList<TableCall> answers, DateTimeOffset now)
    {
        var ready = new bool[GameSession.MaxPlayers];
        for (var seat = 0; seat < ready.Length; seat++)
        {
            if (s.HasDeadHand(seat)) continue; // not ready, whatever they say
            if (s.PendingRiichi[seat]) ready[seat] = true;
            else if (answers.LastOrDefault(a => a.Seat == seat) is { } answer) ready[seat] = answer.Ready;
            else return Saved(table, s, answers);
        }
        return Saved(table, s.RecordRiichiDraw(ready, abortive: false, now), null);
    }

    /// <summary>The table after a judge's correction.</summary>
    public static SessionDocument Apply(SessionDocument table, JudgeCall call, DateTimeOffset now)
    {
        if (call.Action == JudgeAction.ClearCall)
            // Called again since the judge looked: that call is still to be answered.
            return table.JudgeWanted switch
            {
                null => table,
                { Coming: false } => throw new InvalidOperationException("The table has called a judge again."),
                _ => table with { JudgeWanted = null },
            };
        if (call.Action == JudgeAction.Answer)
            return table.JudgeWanted switch
            {
                null => throw new InvalidOperationException("The table no longer needs a judge."),
                { Coming: true } => throw new InvalidOperationException("Another judge is already on the way."),
                var wanted => table with { JudgeWanted = wanted with { Coming = true } },
            };

        var s = table.Snapshot.ToSession();
        // A win may also be for the hand just over, on the same discard.
        if (call.Hand != s.Hands.Count && !(call.Action == JudgeAction.Win && (s.IsLastRonHand(call.Hand) || (call.Hand == s.LastHandStart && s.CorrectedSinceLastHand))))
            throw new InvalidOperationException(MovedOn);
        if (s.Settings is CustomSettings && call.Action is not (JudgeAction.SetScores or JudgeAction.Undo or JudgeAction.Penalty or JudgeAction.Warn or JudgeAction.CancelPenalty))
            throw new InvalidOperationException(OnlyScores);
        try
        {
            var after = call.Action switch
            {
                JudgeAction.Undo when s is { Settings: CustomSettings, EndedEarlyAt: not null } => WithoutScores(s),
                JudgeAction.Undo when s.EndedEarlyAt is not null => s.Reopen(),
                JudgeAction.Undo when s.Hands.Count == 0 => throw new InvalidOperationException("There is nothing to take back."),
                JudgeAction.Undo => s.UndoLastHand().CallDraw(false),
                JudgeAction.Riichi => Riichi(s, Seat(call)),
                JudgeAction.Win => (call.Win ?? throw new FormatException("The declared win is empty.")).ApplyTo(s, Seat(call), call.Hand, now),
                JudgeAction.Draw when s.Settings is JapaneseSettings => s.RecordRiichiDraw(call.Tenpai ?? new bool[GameSession.MaxPlayers], abortive: false, now),
                JudgeAction.Draw => s.RecordDraw(now),
                JudgeAction.AbortiveDraw => s.RecordRiichiDraw(new bool[GameSession.MaxPlayers], abortive: true, now),
                JudgeAction.Nagashi when s.Settings is JapaneseSettings { NagashiAsWin: true } => s.RecordNagashiWin(Seat(call), now),
                JudgeAction.Nagashi => s.RecordRiichiDraw(call.Tenpai ?? new bool[GameSession.MaxPlayers], abortive: false, now,
                    [.. Enumerable.Range(0, GameSession.MaxPlayers).Select(i => i == Seat(call))]),
                JudgeAction.CancelDraw => s.CallDraw(false),
                JudgeAction.Adjust => Adjust(s, Seat(call), call.Amount, call.Note, now),
                JudgeAction.Penalty => Penalize(s, Seat(call), call.Amount, call.Note, now),
                JudgeAction.PoolPenalty => IntoPool(s, Seat(call), call.Amount, call.Note, now),
                JudgeAction.DeadHand => s.RuleHandDead(Seat(call), call.Note, now),
                JudgeAction.Warn => s.Warn(Seat(call), call.Note, now),
                JudgeAction.CancelPenalty => CancelPenalty(s, call.Given),
                JudgeAction.SetScores => SetScores(s, call.Scores, now),
                JudgeAction.End => s.EndNow(now),
                _ => throw new FormatException("Unknown action."),
            };
            // Theirs may have been the only answer still missing.
            if (call.Action == JudgeAction.DeadHand && after.DrawCalled)
                return WhenAllAnswered(table, after, [.. (table.Calls ?? []).Where(c => c.Kind == TableCallKind.Tenpai && c.Hand == call.Hand)], now) with { JudgeWanted = null };
            return Saved(table, after, call.Action is JudgeAction.Riichi or JudgeAction.Adjust or JudgeAction.Penalty or JudgeAction.PoolPenalty or JudgeAction.DeadHand or JudgeAction.Warn or JudgeAction.CancelPenalty ? table.Calls : null)
                with { JudgeWanted = null }; // a judge is there
        }
        catch (ArgumentException e)
        {
            var note = e.Message.IndexOf(" (Parameter '", StringComparison.Ordinal);
            throw new FormatException(note < 0 ? e.Message : e.Message[..note], e);
        }
    }

    private static GameSession Riichi(GameSession s, int seat) =>
        s.Settings is not JapaneseSettings || s.CanAffordRiichi(seat) ? s.ToggleRiichi(seat) : throw new InvalidOperationException(TooFewForRiichi);

    private static int Seat(JudgeCall call) =>
        call.Seat is >= 0 and < GameSession.MaxPlayers ? call.Seat.Value : throw new FormatException("There is no such seat.");

    private static GameSession Adjust(GameSession s, int seat, int amount, string? note, DateTimeOffset now)
    {
        if (amount == 0 || Math.Abs((long)amount) > PointAdjustment.MaxAmount) throw new FormatException("Enter the points to add or take off.");
        return string.IsNullOrWhiteSpace(note)
            ? s.ApplyAdjustment(seat, amount > 0 ? AdjustmentPayment.GainsPoints : AdjustmentPayment.LosesPoints, Math.Abs(amount), null, AdjustmentReason.ScoreCorrection, null, now)
            : s.ApplyAdjustment(seat, amount > 0 ? AdjustmentPayment.GainsPoints : AdjustmentPayment.LosesPoints, Math.Abs(amount), null, AdjustmentReason.Other, note, now);
    }

    internal static GameSession Penalize(GameSession s, int seat, int amount, string? note, DateTimeOffset now) =>
        amount is < 1 or > PointAdjustment.MaxAmount ? throw new FormatException("Enter the points of the penalty.")
            : s.ApplyAdjustment(seat, AdjustmentPayment.DeductAtEnd, amount, null, string.IsNullOrWhiteSpace(note) ? AdjustmentReason.Conduct : AdjustmentReason.Other, note, now);

    private static GameSession IntoPool(GameSession s, int seat, int amount, string? note, DateTimeOffset now) =>
        amount is < 1 or > PointAdjustment.MaxAmount ? throw new FormatException("Enter the points of the penalty.")
            : s.ApplyAdjustment(seat, AdjustmentPayment.IntoPool, amount, null, string.IsNullOrWhiteSpace(note) ? AdjustmentReason.WrongCall : AdjustmentReason.Other, note, now);

    private static GameSession CancelPenalty(GameSession s, DateTimeOffset? given)
    {
        // Where only the final scores are entered, they are taken back with an undo.
        var at = s.Adjustments.FindIndex(a => a.At == given && (a.IsPenalty || s.Settings is not CustomSettings));
        if (at < 0) throw new InvalidOperationException("That has already been taken back.");
        var penalty = s.Adjustments[at].IsPenalty;
        s = s.RemoveAdjustment(at);
        // Final scores are one correction for each player, given together.
        while (!penalty && s.Adjustments.FindIndex(a => a.At == given && !a.IsPenalty) is >= 0 and var next) s = s.RemoveAdjustment(next);
        return s;
    }

    /// <summary>The scores a judge entered are the whole game: without them it is as it was at the start, but for the penalties.</summary>
    private static GameSession WithoutScores(GameSession s) =>
        s.Adjustments.All(a => a.IsPenalty) ? s.Reopen()
            : (SessionSnapshot.From(s) is var table ? table with { EndedEarlyAt = null, Adjustments = [.. table.Adjustments!.Where((_, i) => s.Adjustments[i].IsPenalty)] } : table).ToSession();

    private static GameSession SetScores(GameSession s, IReadOnlyList<int>? scores, DateTimeOffset now)
    {
        if (scores is not { Count: GameSession.MaxPlayers } || scores.Any(x => Math.Abs((long)x) > PointAdjustment.MaxAmount / 2))
            throw new FormatException("Enter a score for every player.");
        if (s.Settings is CustomSettings) s = WithoutScores(s);
        if (!s.IsOver)
        {
            for (var seat = 0; seat < GameSession.MaxPlayers; seat++)
                if (s.PendingRiichi[seat]) s = s.ToggleRiichi(seat);
            s = s.EndNow(now);
        }
        // Riichi sticks left on the table go to first place, which the correction may change: a second look settles that.
        var entered = Corrected(s);
        // Not when the lead is smaller than the sticks. The scores entered are the final ones, with the sticks in them.
        if (!entered.Scores.SequenceEqual(scores) && s.Settings is JapaneseSettings { LeftoverSticksToFirst: true })
        {
            var table = SessionSnapshot.From(s);
            entered = Corrected((table with { Settings = table.Settings with { LeftoverSticksToFirst = false } }).ToSession());
        }
        s = entered;
        return s.Scores.SequenceEqual(scores) ? s : throw new InvalidOperationException("Those scores can't be entered. Correct the players one by one.");

        GameSession Corrected(GameSession game)
        {
            for (var look = 0; look < 3 && !game.Scores.SequenceEqual(scores); look++)
            {
                var before = game.Scores;
                for (var seat = 0; seat < GameSession.MaxPlayers; seat++)
                    if (scores[seat] != before[seat]) game = Adjust(game, seat, scores[seat] - before[seat], null, now);
                // Points moved can open the game again under the rules (a dealer no longer first, a score back above zero).
                game = game.EndNow(now);
            }
            return game;
        }
    }

    private static SessionDocument Saved(SessionDocument table, GameSession s, IReadOnlyList<TableCall>? calls)
    {
        var snapshot = SessionSnapshot.From(s);
        if (SessionEndpoints.Problem(snapshot) is { } problem) throw new FormatException(problem);
        // Once a judge was on the way, the next hand played means that the matter is settled.
        var settled = table.JudgeWanted is { Coming: true } && snapshot.Hands.Count != table.Snapshot.Hands.Count;
        return table with { Snapshot = snapshot, Calls = calls is { Count: > 0 } ? calls : null, JudgeWanted = settled ? null : table.JudgeWanted };
    }
}
