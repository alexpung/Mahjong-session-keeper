using MahjongSessionKeeper.Domain.Rules;
using MahjongSessionKeeper.Domain.Sessions;

namespace MahjongSessionKeeper.App.Services;

/// <summary>
/// Holds the session in progress for the lifetime of the page.
/// Not saved across reloads yet.
/// </summary>
public sealed class SessionState(TimeProvider clock)
{
    public GameSession? Current { get; private set; }

    public DateTimeOffset Now => clock.GetUtcNow();

    /// <summary>Starts a session; players are seated at random.</summary>
    public GameSession Start(RulesetSettings settings, IReadOnlyList<string> names)
    {
        Current = GameSession.Start(settings, names, Random.Shared, Now);
        return Current;
    }

    public void RecordWin(int winner, bool selfDrawn, int? discarder, int handValue, IEnumerable<string> patterns) =>
        Current = Require().RecordWin(winner, selfDrawn, discarder, handValue, patterns, Now);

    public void RecordDraw() => Current = Require().RecordDraw(Now);

    public void UndoLastHand() => Current = Require().UndoLastHand();

    public void End() => Current = null;

    private GameSession Require() => Current ?? throw new InvalidOperationException("No session in progress.");
}
