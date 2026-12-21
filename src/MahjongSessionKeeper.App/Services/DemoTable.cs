using MahjongSessionKeeper.Domain.Rules.Japanese;
using MahjongSessionKeeper.Domain.Rules.Japanese.Scoring;
using MahjongSessionKeeper.Domain.Rules.ZungJung;
using MahjongSessionKeeper.Domain.Rules.ZungJung.Scoring;
using MahjongSessionKeeper.Domain.Sessions;
using MahjongSessionKeeper.Domain.Tiles;

namespace MahjongSessionKeeper.App.Services;

/// <summary>A sample table for previewing the win screen and the guest's win alert without a real table.</summary>
public static class DemoTable
{
    /// <summary>"win" (on a discard), "selfdrawn", "riichi" (ron) or "tsumo" in a page's demo query asks for a sample.</summary>
    public static bool Asked(string? demo) => demo is "win" or "selfdrawn" or "riichi" or "tsumo";

    /// <summary>The sample a demo query asks for.</summary>
    public static GameSession For(string? demo) => demo switch
    {
        "riichi" => Riichi(selfDrawn: false),
        "tsumo" => Riichi(selfDrawn: true),
        _ => Win(selfDrawn: demo == "selfdrawn"),
    };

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

    /// <summary>
    /// A riichi table: after a draw with one riichi stick left on it, Ben declares riichi and wins on Cai's discard
    /// (or by tsumo) with pinfu, tanyao, a dora and an ura dora.
    /// </summary>
    public static GameSession Riichi(bool selfDrawn)
    {
        var t0 = DateTimeOffset.UtcNow;
        var settings = JapaneseSettings.Default;
        var session = GameSession.Start(settings, ["Ann", "Ben", "Cai", "Dee"], new Random(2), t0);
        var ann = session.Players.IndexOf("Ann");
        session = session.ToggleRiichi(ann).RecordRiichiDraw([.. Enumerable.Range(0, GameSession.PlayerCount).Select(s => s == ann)], false, t0);
        var winner = session.Players.IndexOf("Ben");
        int? discarder = selfDrawn ? null : session.Players.IndexOf("Cai");
        session = session.ToggleRiichi(winner);
        var hand = new RiichiHand(Tile.ParseMany("234m345p66p678s23s4s"), [], Tile.Parse("4s"), selfDrawn, session.SeatWind(winner),
            session.Position.RoundWind, RiichiCall.Riichi, RiichiBonus.None, [Tile.Parse("5p")], [Tile.Parse("1m")], 1);
        var score = RiichiScorer.Score(hand, settings);
        return session.RecordRiichiWin(winner, discarder, score.Value, score.Names, t0, WinDetails.From(hand, score) with { RedFiveTiles = [Tile.Parse("5p")] });
    }
}
