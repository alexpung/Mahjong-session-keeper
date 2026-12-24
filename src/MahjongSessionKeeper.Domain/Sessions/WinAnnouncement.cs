using System.Text.Json.Serialization;

namespace MahjongSessionKeeper.Domain.Sessions;

/// <summary>
/// How a win is announced at the table, set from the scorekeeper's phone: whether the big screen and the
/// guests' phones show it, for how long, and whether the calls are spoken (riichi, the yaku and the limit, or the Zung Jung patterns).
/// It doesn't affect play.
/// </summary>
public sealed record WinAnnouncement(bool Show = true, int Seconds = WinAnnouncement.DefaultSeconds, bool Voice = true)
{
    public const int DefaultSeconds = 20;
    public const int MinSeconds = 5;
    public const int MaxSeconds = 120;

    public static WinAnnouncement Default { get; } = new();

    [JsonIgnore]
    public bool IsValid => Seconds is >= MinSeconds and <= MaxSeconds;
}
