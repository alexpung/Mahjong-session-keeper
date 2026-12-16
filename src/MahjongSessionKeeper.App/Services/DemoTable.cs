using MahjongSessionKeeper.Domain.Rules.ZungJung;
using MahjongSessionKeeper.Domain.Rules.ZungJung.Scoring;
using MahjongSessionKeeper.Domain.Sessions;
using MahjongSessionKeeper.Domain.Tiles;

namespace MahjongSessionKeeper.App.Services;

/// <summary>A sample table for previewing the win screen and the guest's win alert without a real table.</summary>
public static class DemoTable
{
    /// <summary>"win" (on a discard) or "selfdrawn" in a page's demo query asks for the sample.</summary>
    public static bool Asked(string? demo) => demo is "win" or "selfdrawn";

    /// <summary>Ben wins on Cai's discard (or draws it himself) with a 1–9 Dots straight and a Red Dragon pung.</summary>
    public static GameSession Win(bool selfDrawn)
    {
        var t0 = DateTimeOffset.UtcNow;
        var settings = ZungJungSettings.Default;
        var session = GameSession.Start(settings, ["Ann", "Ben", "Cai", "Dee"], new Random(2), t0).RecordDraw(t0);
        var winner = session.Players.IndexOf("Ben");
        int? discarder = selfDrawn ? null : session.Players.IndexOf("Cai");
        var hand = new WinningHand(Tile.ParseMany("123p456p55p"), [Meld.Pung(Tile.Parse("7z")), Meld.Chow(Tile.Parse("7p"))],
            Tile.Parse("5p"), selfDrawn, session.SeatWind(winner));
        var score = ZungJungScorer.Score(hand, settings);
        return session.RecordWin(winner, selfDrawn, discarder, score.Value!.Value, score.Patterns.Select(p => p.Name), t0, WinDetails.From(hand, score));
    }
}
