using MahjongSessionKeeper.Domain.Sessions;
using Microsoft.JSInterop;

namespace MahjongSessionKeeper.App.Services;

public enum PointMode
{
    /// <summary>Everyone's points.</summary>
    Points,
    /// <summary>How far each player is behind the leader; the leader keeps their points.</summary>
    FromTop,
    /// <summary>How far each player is ahead of or behind this phone's player, who keeps their points.</summary>
    FromMe,
}

/// <summary>
/// How the scoreboards on this phone show the scores: as points, or as the gap to the leader or to the player
/// holding this phone. Kept in local storage, so the choice stays between visits.
/// </summary>
public sealed class PointView(IJSRuntime js)
{
    private const string StorageKey = "msk.pointView";

    private bool loaded;

    public PointMode Mode { get; private set; }

    public event Action? Changed;

    public async Task LoadAsync()
    {
        if (loaded) return;
        loaded = true;
        try
        {
            if (Enum.TryParse<PointMode>(await js.InvokeAsync<string?>("localStorage.getItem", StorageKey), out var mode))
            {
                Mode = mode;
                Changed?.Invoke();
            }
        }
        catch (JSException) { }
    }

    /// <summary>The mode actually shown: "from me" needs a seat of one's own.</summary>
    public PointMode ShownMode(int? me) => Mode == PointMode.FromMe && me is null ? PointMode.Points : Mode;

    /// <summary>Moves to the next mode (skipping "from me" without a seat).</summary>
    public async Task NextAsync(int? me)
    {
        var next = ShownMode(me) switch
        {
            PointMode.Points => PointMode.FromTop,
            PointMode.FromTop when me is not null => PointMode.FromMe,
            _ => PointMode.Points,
        };
        Mode = next;
        Changed?.Invoke();
        try
        {
            await js.InvokeVoidAsync("localStorage.setItem", StorageKey, next.ToString());
        }
        catch (JSException) { }
    }

    /// <summary>The seat whose points the others are measured against, or null when showing plain points.</summary>
    public int? Reference(GameSession s, int? me) => ShownMode(me) switch
    {
        PointMode.FromTop => s.Placings[0],
        PointMode.FromMe => me,
        _ => null,
    };

    /// <summary>The number shown for a seat: its points, or its gap to the reference seat.</summary>
    public string Text(GameSession s, int seat, int? me) =>
        Reference(s, me) is { } reference && reference != seat
            ? Gap(s.Scores[seat] - s.Scores[reference])
            : s.Scores[seat].ToString("N0");

    /// <summary>True when the seat shows a gap rather than points.</summary>
    public bool IsGap(GameSession s, int seat, int? me) => Reference(s, me) is { } reference && reference != seat;

    private static string Gap(int gap) => gap == 0 ? "±0" : Labels.Signed(gap);
}
