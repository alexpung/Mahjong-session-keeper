using System.Collections.Immutable;
using MahjongSessionKeeper.Domain.Rules.Japanese;

namespace MahjongSessionKeeper.Domain.Sessions;

/// <summary>
/// Why the scorekeeper changed the points outside a hand. The listed cases are the usual penalties of
/// Japanese (riichi) club and tournament rules; the rest is free text.
/// </summary>
public enum AdjustmentReason
{
    /// <summary>Chombo: a wrong ron or tsumo call (not a win, furiten, or no yaku).</summary>
    FalseWin,

    /// <summary>Chombo: a riichi player found not ready (noten) at an exhaustive draw.</summary>
    NotenRiichi,

    /// <summary>Chombo: a kan after riichi that changes the wait or the hand's shape.</summary>
    IllegalKanAfterRiichi,

    /// <summary>Chombo: a hand or the wall knocked over or shown so the hand can't go on.</summary>
    BrokenWallOrHand,

    /// <summary>A pon, chi, kan or ron called by mistake and taken back.</summary>
    WrongCall,

    /// <summary>Slow play, bad manners or another conduct penalty.</summary>
    Conduct,

    /// <summary>A payment recorded wrongly, put right.</summary>
    ScoreCorrection,

    /// <summary>Anything else: the note says what.</summary>
    Other,
}

/// <summary>How a penalty or correction moves points.</summary>
public enum AdjustmentPayment
{
    /// <summary>The player pays the amount to each of the other three (chombo style).</summary>
    PaysEachPlayer,

    /// <summary>
    /// Riichi chombo: the player pays the amount to each other player and double to the dealer, or double
    /// to everyone when the player is the dealer (2,000 gives a mangan: 4,000/2,000/2,000, or 4,000 all).
    /// </summary>
    PaysEachDealerDouble,

    /// <summary>The player pays the amount to one other player.</summary>
    PaysOnePlayer,

    /// <summary>The player loses the amount; nobody receives it (tournament style).</summary>
    LosesPoints,

    /// <summary>The player is given the amount; nobody pays it.</summary>
    GainsPoints,

    /// <summary>
    /// A penalty kept apart from the table's scores: it comes off the player's result, after any uma, and their
    /// place stays (chombo at WRC and EMA tournaments).
    /// </summary>
    DeductAtEnd,

    /// <summary>
    /// Riichi: the player puts 1,000-point sticks on the table, with any riichi sticks there; the next winner takes
    /// them (the usual penalty for a small slip, such as a wrong pon or chi call taken back at once).
    /// </summary>
    IntoPool,
}

/// <summary>Someone who has left their seat for a replacement player.</summary>
/// <param name="Id">Their number in the tournament.</param>
public sealed record FormerPlayer(int Id, string Name)
{
    internal bool IsValid => !string.IsNullOrWhiteSpace(Name) && Name.Length <= GameSession.MaxNameLength;
}

/// <summary>Someone else took a seat during the game.</summary>
/// <param name="Hands">How many hands had been played: those are of the player who left.</param>
public sealed record SeatChange(int Seat, int Hands, FormerPlayer Leaving);

/// <summary>
/// Points moved outside a hand: a penalty or a correction. It doesn't count as a hand, so the deal
/// doesn't pass.
/// </summary>
/// <param name="Seat">The player the adjustment is about (the offender for a penalty).</param>
/// <param name="Note">The scorekeeper's explanation; required for <see cref="AdjustmentReason.Other"/>.</param>
/// <param name="Deltas">Point change for each seat.</param>
/// <param name="AfterHand">How many hands had been played when it was made, to list it in order.</param>
/// <param name="AtEnd">True for a penalty that comes off the result only, not the score at the table.</param>
/// <param name="ToPool">True when the points lie on the table as sticks, for the next winner.</param>
/// <param name="DeadHand">True for a judge's ruling that the hand being played is dead: no points move, but the player can't win it.</param>
/// <param name="Warning">True for a judge's warning: it costs nothing, and is kept on record.</param>
/// <param name="Former">Whom it was given to, once someone else sits in their seat; null for whoever sits there.</param>
public sealed record PointAdjustment(
    int Seat,
    AdjustmentReason Reason,
    string? Note,
    ImmutableArray<int> Deltas,
    int AfterHand,
    DateTimeOffset At,
    bool AtEnd = false,
    bool ToPool = false,
    FormerPlayer? Former = null,
    bool DeadHand = false,
    bool Warning = false)
{
    public const int MaxAmount = 1_000_000;
    public const int MaxNoteLength = 200;

    /// <summary>Builds an adjustment, checking the amount, the seats and the note.</summary>
    /// <param name="to">The receiving seat, for <see cref="AdjustmentPayment.PaysOnePlayer"/> only.</param>
    /// <param name="dealer">The dealer's seat, for <see cref="AdjustmentPayment.PaysEachDealerDouble"/>.</param>
    /// <param name="players">How many play at the table.</param>
    public static PointAdjustment Create(int seat, AdjustmentPayment payment, int amount, int? to,
        AdjustmentReason reason, string? note, int afterHand, DateTimeOffset at, int dealer = 0, int players = GameSession.MaxPlayers)
    {
        CheckSeat(seat, players, nameof(seat));
        ArgumentOutOfRangeException.ThrowIfLessThan(amount, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(amount, MaxAmount);
        if (!Enum.IsDefined(payment)) throw new ArgumentOutOfRangeException(nameof(payment));
        note = CheckNote(reason, note);

        var deltas = new int[players];
        switch (payment)
        {
            case AdjustmentPayment.PaysEachPlayer:
                for (var s = 0; s < deltas.Length; s++) deltas[s] = s == seat ? -amount * (players - 1) : amount;
                break;
            case AdjustmentPayment.PaysEachDealerDouble:
                CheckSeat(dealer, players, nameof(dealer));
                for (var s = 0; s < deltas.Length; s++)
                    if (s != seat) deltas[s] = seat == dealer || s == dealer ? 2 * amount : amount;
                deltas[seat] = -deltas.Sum();
                break;
            case AdjustmentPayment.PaysOnePlayer:
                if (to is not { } receiver || receiver == seat) throw new ArgumentException("Choose who receives the points.", nameof(to));
                CheckSeat(receiver, players, nameof(to));
                deltas[seat] = -amount;
                deltas[receiver] = amount;
                break;
            case AdjustmentPayment.LosesPoints:
                deltas[seat] = -amount;
                break;
            case AdjustmentPayment.GainsPoints:
                deltas[seat] = amount;
                break;
            case AdjustmentPayment.DeductAtEnd:
                deltas[seat] = -amount;
                break;
            case AdjustmentPayment.IntoPool:
                if (amount % JapaneseSettings.RiichiStick != 0) throw new ArgumentException("The sticks are 1,000 points each.", nameof(amount));
                deltas[seat] = -amount;
                break;
        }
        return new PointAdjustment(seat, reason, note, [.. deltas], afterHand, at, payment == AdjustmentPayment.DeductAtEnd,
            payment == AdjustmentPayment.IntoPool);
    }

    /// <summary>A ruling that a player's hand is dead: see <see cref="GameSession.RuleHandDead"/>.</summary>
    internal static PointAdjustment Dead(int seat, string? note, int afterHand, DateTimeOffset at, int players) =>
        WithoutPoints(seat, note, afterHand, at, players) with { DeadHand = true };

    /// <summary>A judge's warning, for a minor offence.</summary>
    internal static PointAdjustment Caution(int seat, string? note, int afterHand, DateTimeOffset at, int players) =>
        WithoutPoints(seat, note, afterHand, at, players) with { Warning = true };

    private static PointAdjustment WithoutPoints(int seat, string? note, int afterHand, DateTimeOffset at, int players)
    {
        CheckSeat(seat, players, nameof(seat));
        var reason = string.IsNullOrWhiteSpace(note) ? AdjustmentReason.Conduct : AdjustmentReason.Other;
        return new PointAdjustment(seat, reason, CheckNote(reason, note), [.. new int[players]], afterHand, at);
    }

    /// <summary>What a judge gave a player, not a correction of the score.</summary>
    public bool IsPenalty => AtEnd || ToPool || DeadHand || Warning;

    /// <summary>The sticks it put on the table.</summary>
    public int Sticks => ToPool ? -Deltas[Seat] / JapaneseSettings.RiichiStick : 0;

    /// <summary>The note trimmed (null when blank); throws when it is too long or missing for "Other".</summary>
    internal static string? CheckNote(AdjustmentReason reason, string? note)
    {
        if (!Enum.IsDefined(reason)) throw new ArgumentOutOfRangeException(nameof(reason));
        note = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        if (note?.Length > MaxNoteLength) throw new ArgumentException($"The explanation can be at most {MaxNoteLength} characters.", nameof(note));
        if (reason == AdjustmentReason.Other && note is null) throw new ArgumentException("Explain the adjustment.", nameof(note));
        return note;
    }

    private static void CheckSeat(int seat, int players, string name)
    {
        if (seat < 0 || seat >= players) throw new ArgumentOutOfRangeException(name);
    }
}
