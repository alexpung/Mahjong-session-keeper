using MahjongSessionKeeper.Domain.Rules;
using MahjongSessionKeeper.Domain.Sessions;

namespace MahjongSessionKeeper.App.Services;

/// <summary>Holds the session in progress for the lifetime of the page (not saved across reloads yet).</summary>
public sealed class SessionState(TimeProvider clock)
{
    public GameSession? Current { get; private set; }

    public GameSession Start(RulesetSettings settings)
    {
        Current = GameSession.Start(settings, clock.GetUtcNow());
        return Current;
    }

    public void End() => Current = null;
}
