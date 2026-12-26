using MahjongSessionKeeper.Domain.Rules;
using MahjongSessionKeeper.Domain.Rules.Japanese;
using MahjongSessionKeeper.Domain.Sessions;

namespace MahjongSessionKeeper.App.Services;

/// <summary>
/// Holds the session in progress for the lifetime of the page. When a score server is set up,
/// <see cref="SessionSync"/> saves it to the server after every change.
/// </summary>
public sealed class SessionState(TimeProvider clock)
{
    private GameSession? current;

    public GameSession? Current
    {
        get => current;
        private set
        {
            current = value;
            Changed?.Invoke();
        }
    }

    /// <summary>Raised after every change, including starting and ending a session.</summary>
    public event Action? Changed;

    public DateTimeOffset Now => clock.GetUtcNow();

    /// <summary>The time zone of this device, for times the scorekeeper types in.</summary>
    public TimeZoneInfo LocalTimeZone => clock.LocalTimeZone;

    /// <summary>Starts a session; players are seated at random.</summary>
    /// <param name="playersDeclare">Seated players may declare their own wins and tenpai from their phones.</param>
    public GameSession Start(RulesetSettings settings, IReadOnlyList<string> names, bool playersDeclare = false)
    {
        Current = GameSession.Start(settings, names, Random.Shared, Now).LetPlayersDeclare(playersDeclare);
        return Current;
    }

    public void RecordWin(int winner, bool selfDrawn, int? discarder, int handValue, IEnumerable<string> patterns,
        WinDetails? details = null) =>
        Current = Require().RecordWin(winner, selfDrawn, discarder, handValue, patterns, Now, details);

    public void RecordDraw() => Current = Require().RecordDraw(Now);

    /// <summary>Records a riichi win from its han and fu.</summary>
    public void RecordRiichiWin(int winner, int? discarder, RiichiValue value, IEnumerable<string> patterns, WinDetails? details = null,
        bool sameDiscard = false) =>
        Current = Require().RecordRiichiWin(winner, discarder, value, patterns, Now, details, sameDiscard);

    /// <summary>Records a riichi draw: who was ready, or an abortive draw.</summary>
    public void RecordNagashiWin(int seat) => Current = Require().RecordNagashiWin(seat, Now);

    public void RecordRiichiDraw(IReadOnlyList<bool> tenpai, bool abortive, IReadOnlyList<bool>? nagashi = null) =>
        Current = Require().RecordRiichiDraw(tenpai, abortive, Now, nagashi);

    /// <summary>A third player also won on the last discard, where that makes the hand an abortive draw.</summary>
    public void RecordTripleRonDraw() => Current = Require().RecordTripleRonDraw();

    /// <summary>Declares riichi for a seat in the hand being played, or takes it back.</summary>
    public void ToggleRiichi(int seat) => Current = Require().ToggleRiichi(seat);

    /// <summary>Calls a riichi draw, to ask who was ready, or takes that back.</summary>
    public void CallDraw(bool called) => Current = Require().CallDraw(called);

    /// <summary>Lets seated players declare their own wins and tenpai from their phones, or stops that.</summary>
    public void LetPlayersDeclare(bool allow) => Current = Require().LetPlayersDeclare(allow);

    /// <summary>Records a win a player declared from their own phone.</summary>
    public void RecordDeclaredWin(WinDeclaration win, int seat, int hand) => Current = win.ApplyTo(Require(), seat, hand, Now);

    public void UndoLastHand() => Current = Require().UndoLastHand();

    /// <summary>Turns the big-screen layout a quarter (negative: the other way).</summary>
    public void TurnScreen(int steps) => Current = Require().TurnScreen(steps);

    /// <summary>Changes how wins are announced on the big screen and the guests' phones.</summary>
    public void Announce(WinAnnouncement announcement) => Current = Require().Announce(announcement);

    /// <summary>Changes how many rounds the session lasts.</summary>
    public void ChangeRounds(int rounds) => Current = Require().ChangeRounds(rounds);

    /// <summary>Sets when the timed session ends.</summary>
    public void SetDeadline(DateTimeOffset deadline) => Current = Require().SetDeadline(deadline, Now);

    /// <summary>Applies a penalty or correction; see <see cref="GameSession.ApplyAdjustment"/>.</summary>
    public void ApplyAdjustment(int seat, AdjustmentPayment payment, int amount, int? to, AdjustmentReason reason, string? note) =>
        Current = Require().ApplyAdjustment(seat, payment, amount, to, reason, note, Now);

    /// <summary>Takes back a penalty or correction.</summary>
    public void RemoveAdjustment(int index) => Current = Require().RemoveAdjustment(index);

    /// <summary>Continues a session saved earlier.</summary>
    public void Resume(GameSession session) => Current = session;

    /// <summary>Ends the game in progress before the rules do; it stays the current game, shown as over.</summary>
    public void EndNow() => Current = Require().EndNow(Now);

    /// <summary>Puts the current game away (it stays saved).</summary>
    public void End() => Current = null;

    private GameSession Require() => Current ?? throw new InvalidOperationException("No session in progress.");
}
