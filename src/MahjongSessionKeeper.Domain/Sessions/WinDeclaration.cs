using System.Text.Json.Serialization;
using MahjongSessionKeeper.Domain.Rules.Japanese;

namespace MahjongSessionKeeper.Domain.Sessions;

/// <summary>
/// A win a seated player declares from their own phone, as plain data: how they won and what the hand scored.
/// The winner is the seat the phone holds, so it isn't in here. <see cref="ApplyTo"/> records it, and is how
/// the server checks one before passing it on to the scorekeeper's phone.
/// </summary>
public sealed record WinDeclaration
{
    public bool SelfDrawn { get; init; }
    public int? Discarder { get; init; }

    /// <summary>The hand's points, for rules without han and fu.</summary>
    public int HandValue { get; init; }
    public IReadOnlyList<string>? Patterns { get; init; }

    /// <summary>The tiles, unless only the patterns or the han and fu were entered.</summary>
    public WinDetailsSnapshot? Hand { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? Han { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? Fu { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? Yakuman { get; init; }

    /// <summary>The player liable for a yakuman in the hand (pao), and for how many of its yakuman.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? Pao { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? PaoYakuman { get; init; }

    /// <summary>Riichi with chips: how many each player who pays gives the winner; left out when none.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int Chips { get; init; }

    /// <summary>
    /// The third win on the last hand's discard, under rules where that makes the hand an abortive draw
    /// (<see cref="GameSession.ThirdRonWinner"/>): what the hand scored doesn't matter then.
    /// </summary>
    public static WinDeclaration ThirdRon(GameSession session) => new() { Discarder = session.LastRonWinners[0].Discarder };

    /// <summary>Whether the winner had declared riichi, so their stick is paid to match; null leaves it as it is on the table.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? Riichi { get; init; }

    /// <summary>
    /// Whether the win could still be recorded once this session is saved: its hand is being played, or was won on
    /// the same discard and another player may win on it.
    /// </summary>
    public bool CanStillCount(GameSession session, int seat, int hand) =>
        hand == session.Hands.Count ||
        (session.IsLastRonHand(hand) && !SelfDrawn && Discarder == session.LastRonWinners[0].Discarder && session.LastRonWinners.All(w => w.Winner != seat));

    /// <summary>
    /// Records the win for <paramref name="seat"/>. It counts for the hand it was declared in: the one being
    /// played, or the last one when that was won on the same discard and the rules allow another winner.
    /// </summary>
    /// <param name="hand">The number of hands recorded before the hand that was won.</param>
    /// <exception cref="FormatException">The declaration doesn't make sense.</exception>
    /// <exception cref="InvalidOperationException">The hand can't be won (any more).</exception>
    public GameSession ApplyTo(GameSession session, int seat, int hand, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (hand != session.Hands.Count && hand == session.LastHandStart && session.LastRonWinners.Count > 0) session.EnsureNotCorrected();
        var also = session.IsLastRonHand(hand);
        if (hand != session.Hands.Count && !also) throw new InvalidOperationException("That hand is already over.");
        if (also && (SelfDrawn || Discarder != session.LastRonWinners[0].Discarder))
            throw new InvalidOperationException("That hand is already over.");
        if (also && session.LastRonWinners.Any(w => w.Winner == seat))
            throw new InvalidOperationException("That player has already won this hand.");

        if (also && session.ThirdRonWinner == seat) return SessionSnapshot.From(session.RecordTripleRonDraw()).ToSession();
        if (also && !session.CanAddRonWinner) throw new InvalidOperationException("No other player can win on that discard.");

        try
        {
            var details = Hand?.ToDetails("The winning hand");
            GameSession after;
            if (session.Settings is JapaneseSettings)
            {
                if (SelfDrawn == Discarder is not null) throw new FormatException("Say who discarded the winning tile, or that it was self-drawn.");
                if (Riichi is { } riichi)
                {
                    if (also) session = session.WithLastRonRiichi(seat, riichi);
                    else if (riichi != session.PendingRiichi[seat]) session = session.ToggleRiichi(seat);
                }
                after = session.RecordRiichiWin(seat, Discarder, new RiichiValue(Han ?? 0, Fu ?? 0, Yakuman ?? 0), Patterns ?? [], now, details, also,
                    Pao is { } liable ? new PaoLiability(liable, PaoYakuman ?? 1) : null, Chips);
            }
            else
            {
                after = session.RecordWin(seat, SelfDrawn, Discarder, HandValue, Patterns ?? [], now, details);
            }
            // What can't be saved can't be recorded either: a bad declaration mustn't spoil the scorekeeper's game.
            return SessionSnapshot.From(after).ToSession();
        }
        catch (ArgumentException e)
        {
            // The exception's own message ends with the parameter's name, which means nothing to a player.
            var note = e.Message.IndexOf(" (Parameter '", StringComparison.Ordinal);
            throw new FormatException(note < 0 ? e.Message : e.Message[..note], e);
        }
    }
}
