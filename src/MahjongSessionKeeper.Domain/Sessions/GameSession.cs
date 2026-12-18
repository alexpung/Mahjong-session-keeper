using System.Collections.Immutable;
using MahjongSessionKeeper.Domain.Rules;

namespace MahjongSessionKeeper.Domain.Sessions;

/// <summary>
/// A session: its settings, the players by seat, and every hand played so far.
/// Immutable: recording a hand returns a new session. Scores and the dealer are worked out
/// from the hand history, so undo is just dropping the last hand.
/// </summary>
public sealed record GameSession
{
    public const int PlayerCount = 4;
    public const int MaxNameLength = 30;

    private GameSession(Guid id, RulesetSettings settings, DateTimeOffset startedAt, ImmutableArray<string> players)
    {
        Id = id;
        Settings = settings;
        StartedAt = startedAt;
        Players = players;
    }

    public Guid Id { get; }
    /// <summary>The rules. The scorekeeper may change the number of rounds while the session runs.</summary>
    public RulesetSettings Settings { get; private init; }
    public DateTimeOffset StartedAt { get; }

    /// <summary>Player names by seat. Seat 0 deals the first hand (East); turn order is seat 0, 1, 2, 3.</summary>
    public ImmutableArray<string> Players { get; }

    public ImmutableList<HandRecord> Hands { get; private init; } = [];

    /// <summary>Penalties and corrections the scorekeeper applied outside the hands, oldest first.</summary>
    public ImmutableList<PointAdjustment> Adjustments { get; private init; } = [];

    /// <summary>
    /// When the scorekeeper moved the end of a timed session: the new end. Null keeps the end set by the
    /// time limit, counted from the start.
    /// </summary>
    public DateTimeOffset? EndsAt { get; private init; }

    /// <summary>When the scorekeeper ended the session before the rules did, or null.</summary>
    public DateTimeOffset? EndedEarlyAt { get; private init; }

    /// <summary>
    /// How the big-screen display is turned, 0–3: the seat at the bottom of the screen, so each name faces
    /// its player. Set from the scorekeeper's phone; it doesn't affect play.
    /// </summary>
    public int ScreenTurn { get; private init; }

    public RulesetKind Ruleset => Settings.Kind;

    /// <summary>
    /// Starts a session, seating the players in random order.
    /// </summary>
    /// <param name="names">The four player names, in the order entered.</param>
    public static GameSession Start(RulesetSettings settings, IReadOnlyList<string> names, Random random, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(random);
        var errors = ValidateNames(names);
        if (errors.Count > 0) throw new ArgumentException(string.Join(" ", errors), nameof(names));

        var seats = names.Select(n => n.Trim()).ToArray();
        random.Shuffle(seats);
        return new GameSession(Guid.NewGuid(), settings, now, [.. seats]);
    }

    /// <summary>Rebuilds a saved session exactly as it was; see <see cref="SessionSnapshot"/>.</summary>
    internal static GameSession Restore(Guid id, RulesetSettings settings, DateTimeOffset startedAt,
        IEnumerable<string> players, IEnumerable<HandRecord> hands, DateTimeOffset? endedEarlyAt = null, int screenTurn = 0,
        DateTimeOffset? endsAt = null, IEnumerable<PointAdjustment>? adjustments = null) =>
        new(id, settings, startedAt, [.. players])
        {
            Hands = [.. hands], EndedEarlyAt = endedEarlyAt, ScreenTurn = screenTurn, EndsAt = endsAt,
            Adjustments = [.. adjustments ?? []],
        };

    /// <summary>Problems with a set of player names; empty when they are fine.</summary>
    public static IReadOnlyList<string> ValidateNames(IReadOnlyList<string?>? names)
    {
        var errors = new List<string>();
        if (names is null || names.Count != PlayerCount)
        {
            errors.Add($"Enter exactly {PlayerCount} players.");
            return errors;
        }

        var trimmed = names.Select(n => n?.Trim() ?? "").ToArray();
        if (trimmed.Any(n => n.Length == 0)) errors.Add("Enter a name for every player.");
        if (trimmed.Any(n => n.Length > MaxNameLength)) errors.Add($"Names can be at most {MaxNameLength} characters.");
        if (trimmed.Where(n => n.Length > 0).GroupBy(n => n, StringComparer.CurrentCultureIgnoreCase).Any(g => g.Count() > 1))
            errors.Add("Each player needs a different name.");
        return errors;
    }

    // ---- Derived state ----

    /// <summary>
    /// Current score of each seat. Deductions kept for the end (<see cref="PointAdjustment.AtEnd"/>) count
    /// once the session is over.
    /// </summary>
    public ImmutableArray<int> Scores => Sum(IsOver ? Adjustments : Adjustments.Where(a => !a.AtEnd));

    /// <summary>Points each seat will lose when the session ends (zero or negative).</summary>
    public ImmutableArray<int> EndDeductions
    {
        get
        {
            var total = new int[PlayerCount];
            foreach (var a in Adjustments.Where(a => a.AtEnd))
                for (var seat = 0; seat < PlayerCount; seat++)
                    total[seat] += a.Deltas[seat];
            return [.. total];
        }
    }

    /// <summary>The scores of play: hands and adjustments, without deductions kept for the end.</summary>
    private ImmutableArray<int> PlayScores => Sum(Adjustments.Where(a => !a.AtEnd));

    private ImmutableArray<int> Sum(IEnumerable<PointAdjustment> adjustments)
    {
        var scores = Enumerable.Repeat(Settings.StartingScore, PlayerCount).ToArray();
        foreach (var deltas in Hands.Select(h => h.Deltas).Concat(adjustments.Select(a => a.Deltas)))
            for (var seat = 0; seat < PlayerCount; seat++)
                scores[seat] += deltas[seat];
        return [.. scores];
    }

    /// <summary>
    /// Zero-based number of the hand being played now. Zung Jung passes the deal after every hand,
    /// so the dealer is simply the next seat each hand.
    /// </summary>
    public int HandNumber => Hands.Count;

    /// <summary>Zero-based round; every player deals once per round.</summary>
    public int RoundNumber => HandNumber / PlayerCount;

    public int DealerSeat => HandNumber % PlayerCount;

    /// <summary>Seat wind of a seat in the current hand (the dealer is East).</summary>
    public Wind SeatWind(int seat) => (Wind)((seat - DealerSeat + PlayerCount) % PlayerCount);

    /// <summary>When a timed session ends: the time limit after the start, or the end the scorekeeper set.</summary>
    public DateTimeOffset? Deadline => Settings.Length is TimeLimit t ? EndsAt ?? StartedAt + t.Duration : null;

    /// <summary>The latest end a timed session can be given: the longest time limit after the start.</summary>
    public DateTimeOffset LatestDeadline => StartedAt + TimeSpan.FromMinutes(TimeLimit.MaxMinutes);

    /// <summary>
    /// The fewest rounds a round-limited session can be cut to: the round being played, so the hands
    /// already started still count and every player deals the same number of times.
    /// </summary>
    public int FewestRounds => Math.Max(RoundLimit.MinRounds, RoundNumber + 1);

    /// <summary>Why the session is over, or null while play continues.</summary>
    public string? EndReason
    {
        get
        {
            if (!Settings.AllowNegativeScores && PlayScores.Any(s => s < 0))
                return "A player's score went below zero.";
            if (Settings.Length is RoundLimit r && HandNumber >= r.TotalHands)
                return $"All {r.Rounds} round{(r.Rounds == 1 ? "" : "s")} have been played.";
            if (Deadline is { } deadline && Hands.Count > 0 && Hands[^1].FinishedAt >= deadline)
                return "The time limit has passed.";
            if (EndedEarlyAt is not null)
                return "The session was ended early.";
            return null;
        }
    }

    public bool IsOver => EndReason is not null;

    /// <summary>True when the time limit has passed but the hand in progress may still be finished.</summary>
    public bool IsLastHand(DateTimeOffset now) => !IsOver && Deadline is { } d && now >= d;

    // ---- Recording hands ----

    /// <summary>Records a win and applies the ruleset's payments.</summary>
    public GameSession RecordWin(int winner, bool selfDrawn, int? discarder, int handValue,
        IEnumerable<string> patterns, DateTimeOffset now, WinDetails? details = null)
    {
        EnsureInProgress();
        if (selfDrawn && discarder is not null)
            throw new ArgumentException("A self-drawn win has no discarder.", nameof(discarder));
        if (!selfDrawn && discarder is null && Settings.PaymentDependsOnDiscarder)
            throw new ArgumentException("These rules need to know who discarded the winning tile.", nameof(discarder));

        var deltas = Settings.Payout(handValue, winner, selfDrawn ? null : discarder);
        return this with
        {
            Hands = Hands.Add(new WinRecord(winner, selfDrawn, discarder, handValue, [.. deltas], [.. patterns], now, details)),
        };
    }

    /// <summary>Records a hand that nobody won.</summary>
    public GameSession RecordDraw(DateTimeOffset now)
    {
        EnsureInProgress();
        return this with { Hands = Hands.Add(new DrawRecord(now)) };
    }

    /// <summary>Removes the most recent hand.</summary>
    /// <summary>Undoes the last hand; a session ended early is open again.</summary>
    public GameSession UndoLastHand() =>
        Hands.Count == 0 ? this with { EndedEarlyAt = null } : this with { Hands = Hands.RemoveAt(Hands.Count - 1), EndedEarlyAt = null };

    /// <summary>Turns the big-screen layout by a quarter per step (negative turns back).</summary>
    public GameSession TurnScreen(int steps) =>
        this with { ScreenTurn = ((ScreenTurn + steps) % PlayerCount + PlayerCount) % PlayerCount };

    /// <summary>Ends the session now, before the rules would. A session that is already over stays as it is.</summary>
    public GameSession EndNow(DateTimeOffset now) => IsOver ? this : this with { EndedEarlyAt = now };

    // ---- Penalties and corrections ----

    /// <summary>
    /// Applies a penalty or correction: points moved outside a hand, so the deal doesn't pass. Allowed after
    /// the session is over too, for a penalty found in its last hand.
    /// </summary>
    public GameSession ApplyAdjustment(int seat, AdjustmentPayment payment, int amount, int? to,
        AdjustmentReason reason, string? note, DateTimeOffset now) =>
        this with { Adjustments = Adjustments.Add(PointAdjustment.Create(seat, payment, amount, to, reason, note, Hands.Count, now, DealerSeat)) };

    /// <summary>Takes back an adjustment, by its place in <see cref="Adjustments"/>.</summary>
    public GameSession RemoveAdjustment(int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, Adjustments.Count);
        return this with { Adjustments = Adjustments.RemoveAt(index) };
    }

    // ---- Adjusting the length ----

    /// <summary>
    /// Changes how many rounds a round-limited session lasts, from <see cref="FewestRounds"/> up to
    /// <see cref="RoundLimit.MaxRounds"/>.
    /// </summary>
    public GameSession ChangeRounds(int rounds)
    {
        EnsureInProgress();
        if (Settings.Length is not RoundLimit) throw new InvalidOperationException("The session isn't limited by rounds.");
        ArgumentOutOfRangeException.ThrowIfLessThan(rounds, FewestRounds);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(rounds, RoundLimit.MaxRounds);
        return this with { Settings = Settings with { Length = new RoundLimit(rounds) } };
    }

    /// <summary>
    /// Sets when a timed session ends. The end can't be before <paramref name="now"/> (an end of now
    /// makes the hand in play the last one) or after <see cref="LatestDeadline"/>.
    /// </summary>
    public GameSession SetDeadline(DateTimeOffset deadline, DateTimeOffset now)
    {
        EnsureInProgress();
        if (Settings.Length is not TimeLimit) throw new InvalidOperationException("The session isn't limited by time.");
        if (deadline < now) throw new ArgumentOutOfRangeException(nameof(deadline), "The session can't end before now.");
        if (deadline > LatestDeadline)
            throw new ArgumentOutOfRangeException(nameof(deadline), $"A session can last at most {TimeLimit.MaxMinutes} minutes.");
        return this with { EndsAt = deadline };
    }

    private void EnsureInProgress()
    {
        if (IsOver) throw new InvalidOperationException("The session is over.");
    }
}
