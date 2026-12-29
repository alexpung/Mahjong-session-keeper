using System.Collections.Immutable;
using MahjongSessionKeeper.Domain.Rules;
using MahjongSessionKeeper.Domain.Rules.Custom;
using MahjongSessionKeeper.Domain.Rules.Japanese;

namespace MahjongSessionKeeper.Domain.Sessions;

/// <summary>Where a hand sits in the game.</summary>
/// <param name="Round">Zero-based round: 0 East, 1 South, 2 West, 3 North, then East again.</param>
/// <param name="Dealer">The dealer's seat; it is also the hand's number in the round (East 1 is seat 0 dealing).</param>
/// <param name="Honba">Riichi: the honba (repeat) counter.</param>
/// <param name="Pot">Riichi: riichi sticks left on the table from earlier hands.</param>
/// <param name="Players">How many play. With three there is no North round.</param>
public readonly record struct HandPosition(int Round, int Dealer, int Honba = 0, int Pot = 0, int Players = GameSession.MaxPlayers)
{
    public Wind RoundWind => (Wind)(Round % Players);
}

/// <summary>
/// A session: its settings, the players by seat, and every hand played so far.
/// Immutable: recording a hand returns a new session. Scores and the dealer are worked out
/// from the hand history, so undo is just dropping the last hand.
/// </summary>
public sealed record GameSession
{
    /// <summary>The most who play at a table; riichi can be played by three.</summary>
    public const int MaxPlayers = 4;
    public const int MaxNameLength = 30;

    private GameSession(Guid id, RulesetSettings settings, DateTimeOffset startedAt, ImmutableArray<string> players)
    {
        Id = id;
        Settings = settings;
        StartedAt = startedAt;
        Players = players;
        PendingRiichi = NoSeats;
    }

    public Guid Id { get; }
    /// <summary>The rules. The scorekeeper may change the number of rounds while the session runs.</summary>
    public RulesetSettings Settings { get; private init; }
    public DateTimeOffset StartedAt { get; }

    /// <summary>Player names by seat. Seat 0 deals the first hand (East); turn order is seat 0, 1, 2, 3.</summary>
    public ImmutableArray<string> Players { get; }

    public int PlayerCount => Players.Length;

    private ImmutableArray<bool> NoSeats => HandRecords.None(PlayerCount);

    public ImmutableList<HandRecord> Hands { get; private init; } = [];

    /// <summary>Penalties and corrections the scorekeeper applied outside the hands, oldest first.</summary>
    public ImmutableList<PointAdjustment> Adjustments { get; private init; } = [];

    /// <summary>The seats someone else took during the game, in order: at a tournament, for a replacement player.</summary>
    public ImmutableList<SeatChange> SeatChanges { get; private init; } = [];

    /// <summary>
    /// When the scorekeeper moved the end of a timed session: the new end. Null keeps the end set by the
    /// time limit, counted from the start.
    /// </summary>
    public DateTimeOffset? EndsAt { get; private init; }

    /// <summary>When the scorekeeper ended the session before the rules did, or null.</summary>
    public DateTimeOffset? EndedEarlyAt { get; private init; }

    /// <summary>
    /// How the big-screen display is turned, 0–3: the seat at the bottom of the screen (3 is nobody's with three players), so each name
    /// faces its player. Set from the scorekeeper's phone; it doesn't affect play.
    /// </summary>
    public int ScreenTurn { get; private init; }

    /// <summary>How wins are announced on the big screen and the guests' phones; set from the scorekeeper's phone.</summary>
    public WinAnnouncement Announcement { get; private init; } = WinAnnouncement.Default;

    /// <summary>
    /// True: players who claimed their seat from the guest page may declare their own win, and whether they were
    /// ready after a draw, from their phone. Chosen with the rules; the scorekeeper may change it during play.
    /// </summary>
    public bool PlayersDeclare { get; private init; }

    /// <summary>Riichi: the scorekeeper called an exhaustive draw and is asking who was ready; over once the draw is recorded.</summary>
    public bool DrawCalled { get; private init; }

    /// <summary>
    /// When the time runs out at a table of a tournament round, whatever the game's own length: the round's clock,
    /// shared by all its tables. Null while there is none, or while it is stopped.
    /// </summary>
    public DateTimeOffset? RoundEndsAt { get; private init; }

    /// <summary>How many more hands are played after the one in progress when the round's clock runs out.</summary>
    public int ExtraHands { get; private init; }

    public const int MaxExtraHands = 2;

    public RulesetKind Ruleset => Settings.Kind;

    /// <summary>Riichi: the seats that have declared riichi in the hand being played (their sticks are on the table).</summary>
    public ImmutableArray<bool> PendingRiichi { get; private init; }

    /// <summary>
    /// Starts a session, seating the players in random order.
    /// </summary>
    /// <param name="names">The player names (<see cref="RulesetSettings.Players"/> of them), in the order entered.</param>
    public static GameSession Start(RulesetSettings settings, IReadOnlyList<string> names, Random random, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(random);
        var errors = ValidateNames(names, settings.Players);
        if (errors.Count > 0) throw new ArgumentException(string.Join(" ", errors), nameof(names));

        var seats = names.Select(n => n.Trim()).ToArray();
        random.Shuffle(seats);
        return new GameSession(Guid.NewGuid(), settings, now, [.. seats]);
    }

    /// <summary>Starts a session with the players in the seats given (a tournament's pairing), first to deal first.</summary>
    public static GameSession StartSeated(Guid id, RulesetSettings settings, IReadOnlyList<string> seats, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var errors = ValidateNames(seats, settings.Players);
        if (errors.Count > 0) throw new ArgumentException(string.Join(" ", errors), nameof(seats));
        return new GameSession(id, settings, now, [.. seats.Select(n => n.Trim())]);
    }

    /// <summary>Rebuilds a saved session exactly as it was; see <see cref="SessionSnapshot"/>.</summary>
    internal static GameSession Restore(Guid id, RulesetSettings settings, DateTimeOffset startedAt,
        IEnumerable<string> players, IEnumerable<HandRecord> hands, DateTimeOffset? endedEarlyAt = null, int screenTurn = 0,
        DateTimeOffset? endsAt = null, IEnumerable<PointAdjustment>? adjustments = null, IEnumerable<bool>? pendingRiichi = null,
        WinAnnouncement? announcement = null, bool playersDeclare = false, bool drawCalled = false,
        DateTimeOffset? roundEndsAt = null, int extraHands = 0, IEnumerable<SeatChange>? seatChanges = null) =>
        new(id, settings, startedAt, [.. players])
        {
            Hands = [.. hands], EndedEarlyAt = endedEarlyAt, ScreenTurn = screenTurn, EndsAt = endsAt,
            Adjustments = [.. adjustments ?? []],
            SeatChanges = [.. seatChanges ?? []],
            PendingRiichi = pendingRiichi is null ? HandRecords.None(settings.Players) : [.. pendingRiichi],
            Announcement = announcement ?? WinAnnouncement.Default,
            PlayersDeclare = playersDeclare,
            DrawCalled = drawCalled,
            RoundEndsAt = roundEndsAt,
            ExtraHands = extraHands,
        };

    /// <summary>Problems with a set of player names; empty when they are fine.</summary>
    public static IReadOnlyList<string> ValidateNames(IReadOnlyList<string?>? names, int players = MaxPlayers)
    {
        var errors = new List<string>();
        if (names is null || names.Count != players)
        {
            errors.Add($"Enter exactly {players} players.");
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
    /// Current score of each seat at the table. <see cref="Penalties"/> stay out of it: they come off the result.
    /// </summary>
    public ImmutableArray<int> Scores
    {
        get
        {
            var scores = PlayScores.ToArray();
            if (IsOver && Settings is JapaneseSettings { LeftoverSticksToFirst: true } j && Pot > 0)
            {
                var play = PlayScores;
                var first = j.SplitTies
                    ? Enumerable.Range(0, PlayerCount).Where(seat => play[seat] == play.Max()).ToList()
                    : [FinalOrder(play)[0]];
                // Shared sticks are split, rounded down to 100.
                foreach (var seat in first) scores[seat] += Pot * JapaneseSettings.RiichiStick / first.Count / 100 * 100;
            }
            return [.. scores];
        }
    }

    /// <summary>
    /// The penalties of the players at each seat (zero or negative): <see cref="PointAdjustment.AtEnd"/>. They are kept
    /// apart from the table's scores, so that they change nobody's place, and come off the result. Those of players who
    /// have left their seat aren't among them: see <see cref="FormerPenalties"/>.
    /// </summary>
    public ImmutableArray<int> Penalties
    {
        get
        {
            var total = new int[PlayerCount];
            foreach (var a in Adjustments.Where(a => a is { AtEnd: true, Former: null }))
                for (var seat = 0; seat < PlayerCount; seat++)
                    total[seat] += a.Deltas[seat];
            return [.. total];
        }
    }

    /// <summary>The penalties (above zero) of players who were replaced here, by their number in the tournament.</summary>
    public IReadOnlyDictionary<int, int> FormerPenalties =>
        Adjustments.Where(a => a is { AtEnd: true, Former: not null }).GroupBy(a => a.Former!.Id).ToDictionary(g => g.Key, g => -g.Sum(a => a.Deltas[a.Seat]));

    /// <summary>
    /// Someone else takes a seat, with the score as it is. A penalty belongs to a player, not to a seat: those of the
    /// player who leaves go with them, and those the newcomer was given here before are theirs again. So do the hands
    /// played until now: see <see cref="FormerAt"/>.
    /// </summary>
    /// <param name="newcomer">The newcomer's number in the tournament.</param>
    public GameSession ChangeSeat(int seat, FormerPlayer leaving, int newcomer) => this with
    {
        Adjustments = [.. Adjustments.Select(a => a.Seat != seat ? a : a.Former is null ? a with { Former = leaving } : a.Former.Id == newcomer ? a with { Former = null } : a)],
        SeatChanges = Left(seat, leaving),
    };

    private ImmutableList<SeatChange> Left(int seat, FormerPlayer leaving)
    {
        // Hands taken back since an earlier change are played over by those who came after it.
        ImmutableList<SeatChange> changes = [.. SeatChanges.Select(c => c.Seat == seat && c.Hands > Hands.Count ? c with { Hands = Hands.Count } : c)];
        // Whoever leaves without a hand played there has none to keep.
        var since = changes.Where(c => c.Seat == seat).Select(c => c.Hands).DefaultIfEmpty(0).Max();
        return Hands.Count > since ? changes.Add(new(seat, Hands.Count, leaving)) : changes;
    }

    /// <summary>Who had a seat at a hand, when they have left it since; null when whoever sits there now did.</summary>
    /// <param name="hand">The hand's place in <see cref="Hands"/>.</param>
    public FormerPlayer? FormerAt(int seat, int hand) => SeatChanges.FirstOrDefault(c => c.Seat == seat && hand < c.Hands)?.Leaving;

    /// <summary>The names of those who played a hand, by seat.</summary>
    public ImmutableArray<string> PlayersAt(int hand) => SeatChanges.IsEmpty ? Players : [.. Players.Select((name, seat) => FormerAt(seat, hand)?.Name ?? name)];

    /// <summary>The scores of play: hands and adjustments, without the penalties or the sticks left over.</summary>
    private ImmutableArray<int> PlayScores => Sum(Adjustments.Where(a => !a.AtEnd));

    private ImmutableArray<int> Sum(IEnumerable<PointAdjustment> adjustments)
    {
        var scores = Enumerable.Repeat(Settings.StartingScore, PlayerCount).ToArray();
        foreach (var deltas in Hands.Select(h => h.Deltas).Concat(adjustments.Select(a => a.Deltas)))
            for (var seat = 0; seat < PlayerCount; seat++)
                scores[seat] += deltas[seat];
        // Riichi sticks put out in the hand being played.
        for (var seat = 0; seat < PlayerCount; seat++)
            if (PendingRiichi[seat]) scores[seat] -= JapaneseSettings.RiichiStick;
        return [.. scores];
    }

    /// <summary>Seats from first place to last; a tie goes to the seat that dealt first (seat order).</summary>
    private int[] FinalOrder(ImmutableArray<int> scores) =>
        [.. Enumerable.Range(0, PlayerCount).OrderByDescending(seat => scores[seat]).ThenBy(seat => seat)];

    /// <summary>Seats from first place to last, as the final result counts them (ties in seat order).</summary>
    public IReadOnlyList<int> Placings => FinalOrder(Scores);

    /// <summary>Zero-based number of the hand being played now: how many hands have been played.</summary>
    public int HandNumber => Hands.Count;

    /// <summary>Where the hand being played sits: round, dealer, honba and riichi sticks.</summary>
    public HandPosition Position => PositionOf(Hands.Count);

    /// <summary>
    /// Where hand <paramref name="index"/> was (or is) played. Zung Jung passes the deal after every hand. In
    /// riichi the dealer keeps the deal after winning, or after being ready at an exhaustive draw, and after an
    /// abortive draw; the honba counter rises after a dealer win or any draw and resets after a non-dealer win.
    /// </summary>
    public HandPosition PositionOf(int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(index, Hands.Count);
        var position = new HandPosition(0, 0, Pot: PenaltySticks(-1, 0), Players: PlayerCount);
        var i = 0;
        while (i < index)
        {
            // A double or triple ron is one hand: its records move the game on together.
            var last = GroupEnd(i);
            if (last >= index) return position with { Pot = 0 }; // a later winner of the same discard
            position = Next(position, Hands.Skip(i).Take(last - i + 1).ToList());
            position = position with { Pot = position.Pot + PenaltySticks(i, last + 1) };
            i = last + 1;
        }
        return position;
    }

    /// <summary>Sticks put on the table as penalties once hand <paramref name="over"/> was over, up to while hand <paramref name="playing"/> was played.</summary>
    private int PenaltySticks(int over, int playing) =>
        Adjustments.Where(a => a.ToPool && a.AfterHand > over && a.AfterHand <= playing).Sum(a => a.Sticks);

    /// <summary>The last record of the hand that record <paramref name="first"/> starts (more than one with a double ron).</summary>
    private int GroupEnd(int first)
    {
        var last = first;
        while (last + 1 < Hands.Count && Hands[last + 1] is WinRecord { SameDiscard: true }) last++;
        return last;
    }

    /// <summary>
    /// A judge has ruled the seat's hand dead for the hand being played: it can't win or declare riichi, and counts as
    /// not ready at a draw. Whoever takes the seat over plays on with the same hand.
    /// </summary>
    public bool HasDeadHand(int seat) => HasDeadHand(seat, Hands.Count);

    /// <param name="start">The first record of the hand meant, or <see cref="HandNumber"/> for the one being played.</param>
    public bool HasDeadHand(int seat, int start)
    {
        // Another winner on the discard before may have been recorded after the ruling: it still belongs to this hand.
        var before = start == 0 ? -1 : GroupStart(start - 1);
        return Adjustments.Any(a => a.DeadHand && a.Seat == seat && a.AfterHand > before && a.AfterHand <= start);
    }

    /// <summary>The first record of the hand that record <paramref name="index"/> belongs to.</summary>
    private int GroupStart(int index)
    {
        while (index > 0 && Hands[index] is WinRecord { SameDiscard: true }) index--;
        return index;
    }

    private HandPosition Next(HandPosition p, IReadOnlyList<HandRecord> hand)
    {
        if (Settings is not JapaneseSettings) return Pass(p, 0, 0);
        switch (hand[0])
        {
            case WinRecord when hand.OfType<WinRecord>().Any(w => w.Winner == p.Dealer):
                return p with { Honba = p.Honba + 1, Pot = 0 };
            case WinRecord:
                return Pass(p, 0, 0);
            case DrawRecord d:
                var pot = p.Pot + d.Riichi.Count(r => r);
                return d.Abortive || d.Tenpai[p.Dealer]
                    ? p with { Honba = p.Honba + 1, Pot = pot }
                    : Pass(p, p.Honba + 1, pot);
            default:
                return Pass(p, 0, 0);
        }
    }

    private static HandPosition Pass(HandPosition p, int honba, int pot) =>
        p with { Round = p.Dealer == p.Players - 1 ? p.Round + 1 : p.Round, Dealer = (p.Dealer + 1) % p.Players, Honba = honba, Pot = pot };

    /// <summary>Zero-based round; every player deals at least once per round.</summary>
    public int RoundNumber => Position.Round;

    public int DealerSeat => Position.Dealer;

    /// <summary>Sticks on the table: those left from earlier hands or put there as penalties, and the riichi declared this hand.</summary>
    public int Pot => Position.Pot + PendingRiichi.Count(r => r);

    /// <summary>
    /// Final result points for riichi, in tenths (523 is +52.3): (score − return score) / 1,000, plus the uma for
    /// the player's place, plus the oka for first, less any <see cref="Penalties"/>, plus what the <see cref="Chips"/> are
    /// worth. Null for other rules.
    /// </summary>
    public ImmutableArray<int>? FinalPoints
    {
        get
        {
            if (Settings is not JapaneseSettings j) return null;
            var scores = Scores;
            var order = FinalOrder(scores);
            var points = new int[PlayerCount];
            int Bonus(int place) => j.Uma[place] * 10 + (place == 0 ? j.Oka / 100 : 0);
            for (var place = 0; place < PlayerCount; place++)
            {
                var seat = order[place];
                // Tied players share the uma (and oka) of the places they cover, when the rules say so.
                var tied = j.SplitTies ? Enumerable.Range(0, PlayerCount).Where(p => scores[order[p]] == scores[seat]).ToList() : [place];
                points[seat] = (scores[seat] - j.ReturnScore) / 100 + tied.Sum(Bonus) / tied.Count;
            }
            // First place takes up what rounding to hundreds leaves over. Points that went to nobody (a penalty, riichi
            // sticks left on the table) stay out: they are no gain for first place.
            points[order[0]] += (scores.Sum() - j.StartingScore * PlayerCount) / 100 - points.Sum();
            var penalties = Penalties;
            for (var seat = 0; seat < PlayerCount; seat++) points[seat] += penalties[seat] / 100;
            if (j.Chips is { Value: > 0 } rules)
            {
                var chips = Chips;
                for (var seat = 0; seat < PlayerCount; seat++) points[seat] += chips[seat] * rules.Value / 100;
            }
            return [.. points];
        }
    }

    /// <summary>Seat wind of a seat in the current hand (the dealer is East).</summary>
    public Wind SeatWind(int seat) => (Wind)((seat - DealerSeat + PlayerCount) % PlayerCount);

    /// <summary>
    /// When a timed session ends: the time limit after the start, or the end the scorekeeper set. At a tournament
    /// table, when the round's clock runs out.
    /// </summary>
    public DateTimeOffset? Deadline => RoundEndsAt ?? OwnDeadline;

    private DateTimeOffset? OwnDeadline => Settings.Length is TimeLimit t ? EndsAt ?? StartedAt + t.Duration : null;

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
            // A riichi stick doesn't end the hand it was put out in: only once the hand is over does it count here.
            var scores = (this with { PendingRiichi = NoSeats }).PlayScores;
            if (!Settings.AllowNegativeScores && scores.Any(s => s < 0))
                return "A player's score went below zero.";
            if (Settings.Length is RoundLimit r && RoundsOver(r, scores) is { } roundsReason)
                return roundsReason;
            if (LateHands > ExtraHands)
                return "The time limit has passed.";
            // Another winner on the same discard may be recorded later: the hand was over with the first.
            if (OwnDeadline is { } deadline && Hands.Count > 0 && Hands[LastHandStart].FinishedAt >= deadline)
                return "The time limit has passed.";
            if (EndedEarlyAt is not null)
                return Settings is CustomSettings ? "The final scores are in." : "The session was ended early.";
            return null;
        }
    }

    public bool IsOver => EndReason is not null;

    private string? RoundsOver(RoundLimit r, ImmutableArray<int> scores)
    {
        var position = Position;
        if (Settings is not JapaneseSettings j)
            return position.Round >= r.Rounds ? $"All {r.Rounds} round{(r.Rounds == 1 ? "" : "s")} have been played." : null;

        var reached = scores.Any(s => s >= j.TargetScore);
        // The dealer kept the deal: the last hand was theirs too.
        var repeat = Hands.Count > 0 && PositionOf(Hands.Count - 1) is var before && before.Dealer == position.Dealer && before.Round == position.Round;
        var extra = position.Round >= r.Rounds && j.PlayOnUntilReturnScore;
        if (position.Round >= r.Rounds && (!extra || (reached && !repeat)))
            return ((Wind)((position.Round - 1) % PlayerCount)) switch
            {
                Wind.East => "The East round is over.",
                Wind.South => "The South round is over.",
                Wind.West => "The West round is over.",
                _ => "The North round is over.",
            };
        if (position.Round >= r.Rounds + 1)
            return "The extra round has been played.";

        // Agari-yame: the dealer of the last hand kept the deal while in first place. Any hand of the extra round may be the last.
        var lastHand = extra || (position.Dealer == PlayerCount - 1 && position.Round == r.Rounds - 1);
        if (j.DealerMayEndInLead && lastHand && repeat && Hands[^1] is not DrawRecord { Abortive: true } &&
            FinalOrder(scores)[0] == position.Dealer && (!j.SplitTies || scores.Count(s => s == scores[position.Dealer]) == 1) &&
            (!j.PlayOnUntilReturnScore || scores[position.Dealer] >= j.TargetScore))
            return "The dealer finished the last hand in first place.";
        return null;
    }

    /// <summary>True when the time limit has passed but the hand in progress may still be finished.</summary>
    public bool IsLastHand(DateTimeOffset now) => !IsOver && Deadline is { } d && now >= d && (RoundEndsAt is null || LateHands >= ExtraHands);

    /// <summary>Hands finished after the round's clock ran out (a double ron is one hand).</summary>
    private int LateHands => RoundEndsAt is { } end
        ? Hands.Count(h => h.FinishedAt >= end && h is not WinRecord { SameDiscard: true })
        : 0;

    /// <summary>Sets when the round's clock runs out for this table (null: it is stopped) and the hands played after that.</summary>
    public GameSession WithRoundClock(DateTimeOffset? endsAt, int extraHands)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(extraHands);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(extraHands, MaxExtraHands);
        return this with { RoundEndsAt = endsAt, ExtraHands = extraHands };
    }

    /// <summary>Goes on with a session that was ended before the rules did.</summary>
    public GameSession Reopen() => this with { EndedEarlyAt = null };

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

        if (Settings is JapaneseSettings) throw new InvalidOperationException("Record a riichi win with its han and fu.");
        EnsureLiveHand(winner, Hands.Count);

        var deltas = Settings.Payout(handValue, winner, selfDrawn ? null : discarder);
        return this with
        {
            Hands = Hands.Add(new WinRecord(winner, selfDrawn, discarder, handValue, [.. deltas], [.. patterns], now, details)),
        };
    }

    /// <summary>
    /// Records a riichi win: the hand's payments for its han and fu, the honba, the riichi sticks declared this
    /// hand and those left on the table, which all go to the winner.
    /// </summary>
    /// <param name="discarder">The seat that dealt in, or null for tsumo.</param>
    /// <param name="pao">Who fed the last set of a yakuman and is liable for it, if anyone.</param>
    /// <param name="chips">Under <see cref="ChipRules"/>: the chips each player who pays gives the winner.</param>
    public GameSession RecordRiichiWin(int winner, int? discarder, RiichiValue value, IEnumerable<string> patterns,
        DateTimeOffset now, WinDetails? details = null, bool sameDiscard = false, PaoLiability? pao = null, int chips = 0)
    {
        if (Settings is not JapaneseSettings j) throw new InvalidOperationException("Han and fu are for riichi rules.");
        ArgumentNullException.ThrowIfNull(value);
        CheckSeat(winner, nameof(winner));
        if (discarder is { } d)
        {
            CheckSeat(d, nameof(discarder));
            if (d == winner) throw new ArgumentException("The winner cannot also be the discarder.", nameof(discarder));
        }
        var errors = value.Validate();
        if (errors.Count > 0) throw new ArgumentException(string.Join(" ", errors), nameof(value));
        if (chips != 0 && j.Chips is null) throw new InvalidOperationException("These rules have no chips.");
        if (chips is < 0 or > ChipRules.MaxPerWin) throw new ArgumentException($"A win earns at most {ChipRules.MaxPerWin} chips from a player.", nameof(chips));
        pao = CheckedPao(j, winner, discarder, value, pao);
        if (sameDiscard) return AlsoWon(j, winner, discarder, value, patterns, now, details, pao, chips);
        EnsureInProgress();
        EnsureLiveHand(winner, Hands.Count);

        var position = Position;
        var basePoints = RiichiPoints.BasePoints(value, j);
        var handValue = RiichiPoints.HandPayments(basePoints, winner, discarder, position.Dealer, j, pao)[winner];
        var deltas = RiichiPoints.WinDeltas(basePoints, winner, discarder, position.Dealer, position.Honba, PendingRiichi, position.Pot, j, pao);
        return this with
        {
            Hands = Hands.Add(new WinRecord(winner, discarder is null, discarder, handValue, [.. deltas], [.. patterns], now, details,
                value, PendingRiichi.Any(r => r) ? PendingRiichi : default) { Pao = pao, Chips = chips }),
            PendingRiichi = NoSeats,
            DrawCalled = false,
        };
    }

    /// <summary>The liability as it counts under the rules; null when it changes nothing: they dealt in themselves.</summary>
    private PaoLiability? CheckedPao(JapaneseSettings j, int winner, int? discarder, RiichiValue value, PaoLiability? pao)
    {
        if (pao is null) return null;
        if (j.Pao == PaoRule.None) throw new InvalidOperationException("These rules have no pao.");
        CheckSeat(pao.Seat, nameof(pao));
        if (pao.Seat == winner) throw new ArgumentException("The winner cannot be liable for their own hand.", nameof(pao));
        if (pao.Yakuman < 1 || pao.Yakuman > value.Yakuman) throw new ArgumentException("Pao is only for a yakuman in the hand.", nameof(pao));
        if (pao.Seat == discarder) return null;
        return j.Pao == PaoRule.WholeHand ? pao with { Yakuman = value.Yakuman } : pao;
    }

    /// <summary>
    /// Nagashi mangan under rules that count it as a win: a mangan tsumo for that player, with the honba and the
    /// riichi sticks, and the deal moving on as after any win.
    /// </summary>
    public GameSession RecordNagashiWin(int seat, DateTimeOffset now)
    {
        if (Settings is not JapaneseSettings { NagashiMangan: true, NagashiAsWin: true })
            throw new InvalidOperationException("These rules count nagashi mangan as a draw.");
        return RecordRiichiWin(seat, null, new RiichiValue(5, 30), [Rules.Japanese.Scoring.RiichiYaku.NagashiMangan.Name], now);
    }

    /// <summary>What the last hand changed for each seat: all its winners together after a double or triple ron.</summary>
    public ImmutableArray<int> LastHandDeltas
    {
        get
        {
            if (Hands.Count == 0) return [.. new int[PlayerCount]];
            var totals = new int[PlayerCount];
            foreach (var hand in Hands.Skip(GroupStart(Hands.Count - 1)))
                for (var seat = 0; seat < PlayerCount; seat++) totals[seat] += hand.Deltas[seat];
            return [.. totals];
        }
    }

    /// <summary>What <see cref="LastHandDeltas"/> are made of.</summary>
    public DeltaParts LastHandParts =>
        Hands.Count == 0
            ? DeltaParts.Only([.. new int[PlayerCount]])
            : Enumerable.Range(LastHandStart, Hands.Count - LastHandStart).Select(PartsOf).Aggregate((a, b) => a.Plus(b));

    /// <summary>
    /// What the point changes of record <paramref name="index"/> are made of. Worked out from the record, so it is
    /// there for games recorded before too.
    /// </summary>
    public DeltaParts PartsOf(int index)
    {
        var record = Hands[index];
        if (Settings is not JapaneseSettings j) return DeltaParts.Only(record.Deltas);
        var honba = new int[PlayerCount];
        var sticks = new int[PlayerCount];
        if (record is DrawRecord draw)
        {
            for (var seat = 0; seat < PlayerCount; seat++)
                if (draw.Riichi[seat]) sticks[seat] = -JapaneseSettings.RiichiStick;
        }
        else if (record is WinRecord { HanFu: { } value } win)
        {
            var start = GroupStart(index);
            var position = PositionOf(start);
            var group = Hands.Skip(start).Take(index - start + 1).Cast<WinRecord>().ToList();
            var riichi = group[0].RiichiSeats;
            var pot = position.Pot + riichi.Count(r => r);
            if (win.Discarder is { } discarder)
            {
                // A later winner on the same discard may take over the honba and the sticks: the record holds what it changed.
                List<int> all = [.. group.Select(w => w.Winner)];
                AddRon(all, 1);
                if (all.Count > 1) AddRon(all[..^1], -1);

                void AddRon(List<int> winners, int sign)
                {
                    foreach (var seat in HonbaWinners(j, winners, discarder))
                    {
                        var payer = RiichiPoints.HonbaPayer(0, discarder, group.Single(w => w.Winner == seat).Pao, j.PaoPaysHonba)!.Value;
                        honba[seat] += sign * j.HonbaRon * position.Honba;
                        honba[payer] -= sign * j.HonbaRon * position.Honba;
                    }
                    var held = Sticks(j, winners, discarder, riichi, pot);
                    for (var seat = 0; seat < PlayerCount; seat++) sticks[seat] += sign * held[seat] * JapaneseSettings.RiichiStick;
                }
            }
            else
            {
                honba = RiichiPoints.HonbaPayments(RiichiPoints.BasePoints(value, j), win.Winner, null, position.Honba, j, win.Pao);
                sticks[win.Winner] += pot * JapaneseSettings.RiichiStick;
            }
            if (index == start)
                for (var seat = 0; seat < PlayerCount; seat++)
                    if (riichi[seat]) sticks[seat] -= JapaneseSettings.RiichiStick;
        }
        return new DeltaParts([.. record.Deltas.Select((d, seat) => d - honba[seat] - sticks[seat])], [.. honba], [.. sticks]);
    }

    /// <summary>Riichi: the rules for chips, when the table plays with them.</summary>
    public ChipRules? ChipRules => (Settings as JapaneseSettings)?.Chips;

    /// <summary>The chips each seat has won or lost so far; they always add up to zero.</summary>
    public ImmutableArray<int> Chips => SumChips(0);

    /// <summary>The chips the last hand moved: all its winners together after a double or triple ron.</summary>
    public ImmutableArray<int> LastHandChips => SumChips(LastHandStart);

    private ImmutableArray<int> SumChips(int from)
    {
        var total = new int[PlayerCount];
        if (ChipRules is null) return [.. total];
        for (var i = from; i < Hands.Count; i++)
        {
            var moved = ChipsOf(i);
            for (var seat = 0; seat < PlayerCount; seat++) total[seat] += moved[seat];
        }
        return [.. total];
    }

    /// <summary>
    /// The chips record <paramref name="index"/> moved, for each seat. The discarder pays them, or each of the others on a
    /// tsumo; whoever is liable for the hand (pao) pays for everyone, as on Tenhou. Players the hand took below zero pay the
    /// winner, the first in turn (other than themselves) after a double ron, the <see cref="ChipRules.Bust"/> chips as well.
    /// </summary>
    public ImmutableArray<int> ChipsOf(int index)
    {
        var moved = new int[PlayerCount];
        if (ChipRules is not { } rules || Hands[index] is not WinRecord win) return [.. moved];
        void Pay(int seat, int count) => (moved[seat], moved[win.Winner]) = (moved[seat] - count, moved[win.Winner] + count);

        if (win.Pao is { } pao) Pay(pao.Seat, win.Discarder is null ? win.Chips * (PlayerCount - 1) : win.Chips);
        else if (win.Discarder is { } discarder) Pay(discarder, win.Chips);
        else
            for (var seat = 0; seat < PlayerCount; seat++)
                if (seat != win.Winner) Pay(seat, win.Chips);

        if (rules.Bust > 0)
        {
            var start = GroupStart(index);
            var group = Hands.Skip(start).Take(GroupEnd(start) - start + 1).Cast<WinRecord>().ToList();
            for (var seat = 0; seat < PlayerCount; seat++)
            {
                // One of two winners may go below zero too, liable for the other's yakuman: they can't pay themselves.
                List<int> others = [.. group.Select(w => w.Winner).Where(w => w != seat)];
                if (others.Count == 0 || (win.Discarder is { } from ? FirstInTurn(others, from) : win.Winner) != win.Winner) continue;
                var before = Settings.StartingScore + Hands.Take(start).Sum(h => h.Deltas[seat])
                    + Adjustments.Where(a => !a.AtEnd && a.AfterHand <= start).Sum(a => a.Deltas[seat]);
                if (before >= 0 && before + group.Sum(w => w.Deltas[seat]) < 0) Pay(seat, rules.Bust);
            }
        }
        return [.. moved];
    }

    /// <summary>The winners of the last hand, when it was won on a discard: one, or more after a double ron.</summary>
    public IReadOnlyList<WinRecord> LastRonWinners =>
        Hands.Count == 0 || Hands[^1] is not WinRecord { Discarder: not null }
            ? []
            : [.. Hands.Skip(GroupStart(Hands.Count - 1)).Cast<WinRecord>()];

    /// <summary>
    /// The session as it stood when the last hand began, before its ron winners were recorded: the seat winds,
    /// honba and riichi declarations another winner on the same discard is scored with.
    /// </summary>
    public GameSession BeforeLastRon()
    {
        if (LastRonWinners.Count == 0) throw new InvalidOperationException("No other player can win on that discard.");
        var start = GroupStart(Hands.Count - 1);
        return this with { Hands = Hands.RemoveRange(start, Hands.Count - start), PendingRiichi = ((WinRecord)Hands[start]).RiichiSeats };
    }

    /// <summary>
    /// True when points were corrected after the last hand. The correction stands on that hand as it was recorded: it has to be
    /// taken back before the hand is undone or another winner is added to it.
    /// </summary>
    public bool CorrectedSinceLastHand => Hands.Count > 0 && Adjustments.Any(a => !a.IsPenalty && a.AfterHand > LastHandStart);

    internal void EnsureNotCorrected()
    {
        if (CorrectedSinceLastHand) throw new InvalidOperationException("Points have been corrected since that hand. Take the correction back first.");
    }

    /// <summary>True when another player can still be added as a winner on the last hand's discard.</summary>
    public bool CanAddRonWinner =>
        Settings is JapaneseSettings { MultipleRon: not MultipleRon.HeadBump } && EndedEarlyAt is null && !CorrectedSinceLastHand &&
        LastRonWinners.Count > 0 && LastRonWinners.Count < (Settings is JapaneseSettings { ThreeRonsAbort: true } ? PlayerCount - 2 : PlayerCount - 1);

    /// <summary>
    /// Under rules where three wins on one discard are an abortive draw: the player who would be the third to win on the
    /// last hand's discard, or null.
    /// </summary>
    public int? ThirdRonWinner
    {
        get
        {
            if (Settings is not JapaneseSettings { ThreeRonsAbort: true } || EndedEarlyAt is not null || CorrectedSinceLastHand || LastRonWinners is not { Count: MaxPlayers - 2 } won) return null;
            var third = Enumerable.Range(0, PlayerCount).Single(seat => seat != won[0].Discarder && won.All(w => w.Winner != seat));
            return HasDeadHand(third, LastHandStart) ? null : third;
        }
    }

    /// <summary>A third player won on the last hand's discard too: the two wins are taken back and the hand is an abortive draw.</summary>
    public GameSession RecordTripleRonDraw()
    {
        EnsureNotCorrected();
        if (ThirdRonWinner is null) throw new InvalidOperationException("No other player can win on that discard.");
        var (start, at) = (LastHandStart, Hands[LastHandStart].FinishedAt);
        var session = this;
        while (session.Hands.Count > start) session = session.UndoLastHand();
        // As it stood then: penalty sticks put down since mustn't have ended the game before the hand.
        var adjustments = session.Adjustments;
        session = (session with { Adjustments = [.. Adjustments.Where(a => a.AfterHand <= start)] })
            .RecordRiichiDraw(new bool[PlayerCount], abortive: true, at) with { Adjustments = adjustments };
        // The wins were records of their own and the draw is one: whoever took a seat since plays from the next hand.
        return session with { SeatChanges = [.. session.SeatChanges.Select(c => c.Hands > session.Hands.Count ? c with { Hands = session.Hands.Count } : c)] };
    }

    /// <summary>
    /// True when <paramref name="hand"/> (the number of hands recorded before it) is the last hand, won on a
    /// discard that another player can still win on too.
    /// </summary>
    public bool IsLastRonHand(int hand) => (CanAddRonWinner || ThirdRonWinner is not null) && hand == GroupStart(Hands.Count - 1);

    /// <summary>Whether <paramref name="seat"/> has a win recorded for the hand with this number, alone or with others on the same discard.</summary>
    public bool HasWon(int seat, int hand) =>
        Hands.Skip(hand).TakeWhile((h, i) => i == 0 || h is WinRecord { SameDiscard: true }).OfType<WinRecord>().Any(w => w.Winner == seat);

    /// <summary>The number the hand just played had while it was being played: see <see cref="IsLastRonHand"/>.</summary>
    public int LastHandStart => Hands.Count == 0 ? 0 : GroupStart(Hands.Count - 1);

    /// <summary>
    /// Another player won on the same discard as the last hand (double or triple ron). The discarder pays them
    /// their hand too. The honba and the riichi sticks go to the winner first in turn order after the discarder,
    /// whoever was recorded first, unless the rules pay every winner the honba; under EMA rules each winner in
    /// riichi also takes their own stick back.
    /// </summary>
    private GameSession AlsoWon(JapaneseSettings j, int winner, int? discarder, RiichiValue value, IEnumerable<string> patterns,
        DateTimeOffset now, WinDetails? details, PaoLiability? pao, int chips)
    {
        var group = LastRonWinners;
        EnsureNotCorrected();
        if (!CanAddRonWinner) throw new InvalidOperationException("No other player can win on that discard.");
        if (discarder != group[0].Discarder) throw new ArgumentException("The discard was someone else's.", nameof(discarder));
        if (group.Any(w => w.Winner == winner)) throw new ArgumentException("That player has already won this hand.", nameof(winner));

        var start = GroupStart(Hands.Count - 1);
        EnsureLiveHand(winner, start);
        var position = PositionOf(start);
        var riichi = group[0].RiichiSeats;
        var basePoints = RiichiPoints.BasePoints(value, j);
        var deltas = RiichiPoints.HandPayments(basePoints, winner, discarder, position.Dealer, j, pao);
        List<int> earlier = [.. group.Select(w => w.Winner)];
        List<int> all = [.. earlier, winner];

        // Who gets the honba and the sticks depends on all the winners: move what this one changes.
        var honba = j.HonbaRon * position.Honba;
        var honbaBefore = HonbaWinners(j, earlier, discarder!.Value);
        var honbaAfter = HonbaWinners(j, all, discarder.Value);
        int Payer(int seat) => RiichiPoints.HonbaPayer(0, discarder, seat == winner ? pao : group.Single(w => w.Winner == seat).Pao, j.PaoPaysHonba)!.Value;
        foreach (var seat in honbaBefore) (deltas[seat], deltas[Payer(seat)]) = (deltas[seat] - honba, deltas[Payer(seat)] + honba);
        foreach (var seat in honbaAfter) (deltas[seat], deltas[Payer(seat)]) = (deltas[seat] + honba, deltas[Payer(seat)] - honba);

        var sticks = position.Pot + riichi.Count(r => r);
        var before = Sticks(j, earlier, discarder.Value, riichi, sticks);
        var after = Sticks(j, all, discarder.Value, riichi, sticks);
        for (var seat = 0; seat < PlayerCount; seat++) deltas[seat] += (after[seat] - before[seat]) * JapaneseSettings.RiichiStick;

        var handValue = RiichiPoints.HandPayments(basePoints, winner, discarder, position.Dealer, j, pao)[winner];
        return this with
        {
            Hands = Hands.Add(new WinRecord(winner, false, discarder, handValue, [.. deltas], [.. patterns], now, details, value,
                default, SameDiscard: true) { Pao = pao, Chips = chips }),
            // Rulings in a hand that was taken back since wait for it to be played over: it now starts a record later.
            Adjustments = [.. Adjustments.Select(a => a.AfterHand > Hands.Count ? a with { AfterHand = a.AfterHand + 1 } : a)],
        };
    }

    /// <summary>The winners who are paid the honba: the first in turn after the discarder, or all of them, as the rules say.</summary>
    private IReadOnlyList<int> HonbaWinners(JapaneseSettings j, IReadOnlyList<int> winners, int discarder) =>
        j.MultipleRon is MultipleRon.AllWinOwnSticksBack or MultipleRon.AllWinHonbaEach ? winners : [FirstInTurn(winners, discarder)];

    private int FirstInTurn(IReadOnlyList<int> winners, int discarder) =>
        winners.MinBy(w => (w - discarder + PlayerCount) % PlayerCount);

    /// <summary>
    /// Puts out (or takes back) a seat's riichi in the last hand, won on a discard, and works its payments out
    /// again: for a second winner whose riichi wasn't on the table when the first was recorded.
    /// </summary>
    internal GameSession WithLastRonRiichi(int seat, bool declared)
    {
        var group = LastRonWinners;
        if (group[0].RiichiSeats[seat] == declared) return this;
        // As it stood then: penalty sticks put down since mustn't have ended the game before the hand.
        var before = BeforeLastRon();
        var again = (before with { Adjustments = [.. Adjustments.Where(a => a.AfterHand <= before.Hands.Count)] }).ToggleRiichi(seat);
        for (var i = 0; i < group.Count; i++)
        {
            var w = group[i];
            again = again.RecordRiichiWin(w.Winner, w.Discarder, w.HanFu!, w.Patterns, w.FinishedAt, w.Details, sameDiscard: i > 0, w.Pao, w.Chips);
        }
        // What has already happened in the hand after it stays.
        return again with { PendingRiichi = PendingRiichi, DrawCalled = DrawCalled, Adjustments = Adjustments };
    }

    /// <summary>Who holds the riichi sticks of a hand won by these players on a discard.</summary>
    private int[] Sticks(JapaneseSettings j, IReadOnlyList<int> winners, int discarder, ImmutableArray<bool> riichi, int sticks)
    {
        var held = new int[PlayerCount];
        var first = FirstInTurn(winners, discarder);
        foreach (var w in winners)
        {
            if (w == first || j.MultipleRon != MultipleRon.AllWinOwnSticksBack || !riichi[w]) continue;
            held[w]++;
            sticks--;
        }
        held[first] += sticks;
        return held;
    }

    /// <summary>Records a hand that nobody won. In riichi this is an exhaustive draw with nobody ready.</summary>
    public GameSession RecordDraw(DateTimeOffset now) =>
        Settings is JapaneseSettings ? RecordRiichiDraw(PendingRiichi, abortive: false, now) : RecordDrawRecord(new DrawRecord(now));

    /// <summary>
    /// Records a riichi draw. At an exhaustive draw the players not ready pay <see cref="JapaneseSettings.NotenPayment"/> between them to those ready
    /// (players who declared riichi count as ready, those whose hand is dead don't); at an abortive draw nobody pays. The riichi sticks stay on
    /// the table for the next win.
    /// </summary>
    /// <param name="tenpai">The seats that were ready, at an exhaustive draw.</param>
    /// <param name="nagashi">
    /// Seats paid a nagashi mangan (a mangan as if by tsumo); then nobody pays for being not ready. The hand
    /// still counts as a draw: the dealer keeps the deal only when ready, and the riichi sticks stay.
    /// </param>
    public GameSession RecordRiichiDraw(IReadOnlyList<bool> tenpai, bool abortive, DateTimeOffset now, IReadOnlyList<bool>? nagashi = null)
    {
        if (Settings is not JapaneseSettings jp) throw new InvalidOperationException("Tenpai is for riichi rules.");
        if (abortive && !jp.AbortiveDraws) throw new InvalidOperationException("These rules have no abortive draws.");
        ArgumentNullException.ThrowIfNull(tenpai);
        if (tenpai.Count != PlayerCount) throw new ArgumentException($"Give {PlayerCount} seats.", nameof(tenpai));
        ImmutableArray<bool> paid = nagashi is null ? NoSeats : [.. nagashi];
        if (paid.Length != PlayerCount) throw new ArgumentException($"Give {PlayerCount} seats.", nameof(nagashi));
        if (paid.Any(n => n) && (abortive || !jp.NagashiMangan || jp.NagashiAsWin))
            throw new InvalidOperationException("Nagashi mangan needs an exhaustive draw, under rules that have it.");
        for (var seat = 0; seat < PlayerCount; seat++)
            if (paid[seat]) EnsureLiveHand(seat, Hands.Count);
        ImmutableArray<bool> ready = abortive ? NoSeats : [.. tenpai.Select((t, seat) => (t || PendingRiichi[seat]) && !HasDeadHand(seat))];
        return RecordDrawRecord(new DrawRecord(now)
        {
            Tenpai = ready,
            Riichi = PendingRiichi,
            Abortive = abortive,
            Nagashi = paid,
            DrawDeltas = [.. RiichiPoints.DrawDeltas(ready, PendingRiichi, !abortive, jp, paid, DealerSeat)],
        });
    }

    private GameSession RecordDrawRecord(DrawRecord draw)
    {
        EnsureInProgress();
        return this with { Hands = Hands.Add(draw), PendingRiichi = NoSeats, DrawCalled = false };
    }

    /// <summary>Riichi: declares riichi for a seat in the hand being played (its 1,000 stick goes on the table), or takes it back.</summary>
    public GameSession ToggleRiichi(int seat)
    {
        EnsureInProgress();
        if (Settings is not JapaneseSettings) throw new InvalidOperationException("Riichi is for riichi rules.");
        CheckSeat(seat, nameof(seat));
        if (!PendingRiichi[seat]) EnsureLiveHand(seat, Hands.Count);
        return this with { PendingRiichi = PendingRiichi.SetItem(seat, !PendingRiichi[seat]) };
    }

    /// <summary>
    /// Riichi: true when a seat has the points for a riichi stick. Where the game ends below zero, a player needs
    /// 1,000 points to declare (Tenhou, Mahjong Soul); where scores may go negative they may always (WRC, EMA).
    /// </summary>
    public bool CanAffordRiichi(int seat) => Settings.AllowNegativeScores || PendingRiichi[seat] || PlayScores[seat] >= JapaneseSettings.RiichiStick;

    /// <summary>Riichi: calls an exhaustive draw, to ask who was ready before recording it, or takes that back.</summary>
    public GameSession CallDraw(bool called)
    {
        if (called) EnsureInProgress();
        if (called && Settings is not JapaneseSettings) throw new InvalidOperationException("Tenpai is for riichi rules.");
        return this with { DrawCalled = called };
    }

    /// <summary>Lets seated players declare their own wins and tenpai from their phones, or stops that.</summary>
    public GameSession LetPlayersDeclare(bool allow) => this with { PlayersDeclare = allow };

    private void CheckSeat(int seat, string name)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(seat, name);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(seat, PlayerCount, name);
    }

    /// <summary>
    /// Undoes the last hand; a session ended early is open again. In riichi, the riichi declared in the undone
    /// hand are declared again, as the hand is played over.
    /// </summary>
    /// <exception cref="InvalidOperationException">Points were corrected since: see <see cref="CorrectedSinceLastHand"/>.</exception>
    public GameSession UndoLastHand()
    {
        if (Hands.Count == 0) return this with { EndedEarlyAt = null };
        EnsureNotCorrected();
        var riichi = Hands[^1] switch
        {
            WinRecord { SameDiscard: true } => PendingRiichi,
            WinRecord w => w.RiichiSeats,
            DrawRecord d => d.Riichi,
            _ => NoSeats,
        };
        var hands = Hands.RemoveAt(Hands.Count - 1);
        // Only one of several winners goes: the hand being played stays the same, and so do the rulings in it.
        var sameHand = Hands[^1] is WinRecord { SameDiscard: true };
        return this with
        {
            Hands = hands, EndedEarlyAt = null, PendingRiichi = riichi,
            // Penalty sticks put down since are still on the table, for the hand that is played over. A dead hand moves with
            // the record it follows; one in a hand taken back earlier stays with that hand.
            Adjustments = [.. Adjustments.Select(a => a.AfterHand <= hands.Count ? a
                : a.ToPool ? a with { AfterHand = hands.Count }
                : a.DeadHand && sameHand ? a with { AfterHand = a.AfterHand - 1 }
                : a)],
        };
    }

    /// <summary>Turns the big-screen layout by a quarter per step (negative turns back).</summary>
    public GameSession TurnScreen(int steps) =>
        this with { ScreenTurn = ((ScreenTurn + steps) % MaxPlayers + MaxPlayers) % MaxPlayers };

    /// <summary>Changes how wins are announced at the table.</summary>
    /// <exception cref="ArgumentException">The time is outside 5–120 seconds.</exception>
    public GameSession Announce(WinAnnouncement announcement)
    {
        ArgumentNullException.ThrowIfNull(announcement);
        if (!announcement.IsValid)
            throw new ArgumentException($"The win screen shows for {WinAnnouncement.MinSeconds} to {WinAnnouncement.MaxSeconds} seconds.", nameof(announcement));
        return this with { Announcement = announcement };
    }

    /// <summary>Ends the session now, before the rules would. A session that is already over stays as it is.</summary>
    public GameSession EndNow(DateTimeOffset now) => IsOver ? this : this with { EndedEarlyAt = now, DrawCalled = false };

    // ---- Penalties and corrections ----

    /// <summary>
    /// Applies a penalty or correction: points moved outside a hand, so the deal doesn't pass. Allowed after
    /// the session is over too, for a penalty found in its last hand.
    /// </summary>
    public GameSession ApplyAdjustment(int seat, AdjustmentPayment payment, int amount, int? to,
        AdjustmentReason reason, string? note, DateTimeOffset now)
    {
        if (payment == AdjustmentPayment.IntoPool && Settings is not JapaneseSettings) throw new InvalidOperationException("Sticks are for riichi rules.");
        return this with { Adjustments = Adjustments.Add(PointAdjustment.Create(seat, payment, amount, to, reason, note, Hands.Count, now, DealerSeat, PlayerCount)) };
    }

    /// <summary>
    /// A judge rules a player's hand dead for the hand being played (in Japanese, agari hōki): see <see cref="HasDeadHand(int)"/>.
    /// A riichi stick already put out stays on the table.
    /// </summary>
    public GameSession RuleHandDead(int seat, string? note, DateTimeOffset now)
    {
        EnsureInProgress();
        if (Settings is CustomSettings) throw new InvalidOperationException("Hands aren't recorded under these rules.");
        var ruling = PointAdjustment.Dead(seat, note, Hands.Count, now, PlayerCount);
        if (HasDeadHand(seat)) throw new InvalidOperationException("That player's hand is already dead.");
        return this with { Adjustments = Adjustments.Add(ruling) };
    }

    /// <summary>A judge warns a player: no points move and the game goes on. Also once it is over, and as often as needed.</summary>
    public GameSession Warn(int seat, string? note, DateTimeOffset now) =>
        this with { Adjustments = Adjustments.Add(PointAdjustment.Caution(seat, note, Hands.Count, now, PlayerCount)) };

    /// <summary>
    /// False for penalty sticks that a winner has already taken, and for a dead hand once that hand is over: the hand has
    /// to be undone first.
    /// </summary>
    public bool CanRemoveAdjustment(int index) => Adjustments[index] switch
    {
        { ToPool: true } a => !Hands.Skip(a.AfterHand).Any(h => h is WinRecord { SameDiscard: false }),
        { DeadHand: true } a => Hands.Count == 0 || a.AfterHand > LastHandStart,
        _ => true,
    };

    /// <summary>Takes back an adjustment, by its place in <see cref="Adjustments"/>.</summary>
    public GameSession RemoveAdjustment(int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, Adjustments.Count);
        if (!CanRemoveAdjustment(index) && Adjustments[index].DeadHand) throw new InvalidOperationException("That hand is over. Undo it first.");
        if (!CanRemoveAdjustment(index)) throw new InvalidOperationException("A winner has already taken that stick. Undo the hand first.");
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

    private void EnsureLiveHand(int seat, int start)
    {
        if (HasDeadHand(seat, start)) throw new InvalidOperationException("A judge has ruled that player's hand dead: it can't win or declare riichi.");
    }

    private void EnsureInProgress()
    {
        if (IsOver) throw new InvalidOperationException("The session is over.");
    }
}
