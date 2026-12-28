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
    /// <summary>"win" (on a discard), "selfdrawn", "riichi" (ron), "tsumo", "yakuman", "small" (a riichi win below mangan),
    /// "sanma" (three players), "chips" (a tsumo with ippatsu at a table with chips) or "honors" (a Zung Jung win worth 320) in a page's demo query asks for a sample.</summary>
    public static bool Asked(string? demo) => demo is "win" or "selfdrawn" or "riichi" or "tsumo" or "yakuman" or "small" or "honors" or "sanma" or "chips";

    /// <summary>The sample a demo query asks for.</summary>
    public static GameSession For(string? demo) => demo switch
    {
        "riichi" => Riichi(selfDrawn: false),
        "honors" => Honors(),
        "sanma" => Sanma(),
        "yakuman" => RiichiWith("19m19p19s12345677z", "7z"),
        "small" => RiichiWith("234m345p678s234s99p", "4s"),
        "tsumo" => Riichi(selfDrawn: true),
        "chips" => Riichi(selfDrawn: true, JapaneseSettings.Default with { Chips = ChipRules.Tenhou }),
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

    /// <summary>Ben wins on Cai's discard with all honors at a Zung Jung table: 320 points.</summary>
    private static GameSession Honors()
    {
        var t0 = DateTimeOffset.UtcNow;
        var settings = ZungJungSettings.Default;
        var session = GameSession.Start(settings, ["Ann", "Ben", "Cai", "Dee"], new Random(2), t0);
        var winner = session.Players.IndexOf("Ben");
        var hand = new WinningHand(Tile.ParseMany("11122255566z"), [Meld.Pung(Tile.Parse("7z"))], Tile.Parse("6z"), false, session.SeatWind(winner));
        var score = ZungJungScorer.Score(hand, settings);
        return session.RecordWin(winner, false, session.Players.IndexOf("Cai"), score.Value!.Value, score.Patterns.Select(p => p.Name), t0, WinDetails.From(hand, score));
    }

    /// <summary>
    /// A riichi table: after a draw with one riichi stick left on it, Ben declares riichi and wins on Cai's discard
    /// (or by tsumo) with pinfu, tanyao, a dora and an ura dora.
    /// </summary>
    public static GameSession Riichi(bool selfDrawn, JapaneseSettings? rules = null)
    {
        var t0 = DateTimeOffset.UtcNow;
        var settings = rules ?? JapaneseSettings.Default;
        var session = GameSession.Start(settings, ["Ann", "Ben", "Cai", "Dee"], new Random(2), t0);
        var ann = session.Players.IndexOf("Ann");
        session = session.ToggleRiichi(ann).RecordRiichiDraw([.. Enumerable.Range(0, session.PlayerCount).Select(s => s == ann)], false, t0);
        var winner = session.Players.IndexOf("Ben");
        int? discarder = selfDrawn ? null : session.Players.IndexOf("Cai");
        session = session.ToggleRiichi(winner);
        var hand = new RiichiHand(Tile.ParseMany("234m345p66p678s23s4s"), [], Tile.Parse("4s"), selfDrawn, session.SeatWind(winner),
            session.Position.RoundWind, RiichiCall.Riichi, settings.Chips is null ? RiichiBonus.None : RiichiBonus.Ippatsu, [Tile.Parse("5p")], [Tile.Parse("1m")], 1);
        var score = RiichiScorer.Score(hand, settings);
        return session.RecordRiichiWin(winner, discarder, score.Value, score.Names, t0, WinDetails.From(hand, score) with { RedFiveTiles = [Tile.Parse("5p")] },
            chips: HandChips.Of(new(hand, score), settings).Total);
    }

    /// <summary>Three players: Ben wins by tsumo with two Norths set aside.</summary>
    private static GameSession Sanma()
    {
        var t0 = DateTimeOffset.UtcNow;
        var settings = JapaneseSettings.DefaultFor(RiichiTable.ThreeTsumoLoss);
        var session = GameSession.Start(settings, ["Ann", "Ben", "Cai"], new Random(2), t0);
        var winner = session.Players.IndexOf("Ben");
        session = session.ToggleRiichi(winner);
        var hand = new RiichiHand(Tile.ParseMany("456p678p234s678s55p"), [], Tile.Parse("8s"), true, session.SeatWind(winner),
            session.Position.RoundWind, RiichiCall.Riichi, RiichiBonus.None, [Tile.Parse("1m")], [Tile.Parse("3s")], 1, ThreePlayers: true, NorthDora: 2);
        var score = RiichiScorer.Score(hand, settings);
        return session.RecordRiichiWin(winner, null, score.Value, score.Names, t0, WinDetails.From(hand, score) with { RedFiveTiles = [Tile.Parse("5p")] });
    }

    /// <summary>Ben's first win of a riichi game, on Cai's discard, with no dora: for the lettering of small hands and yakuman.</summary>
    private static GameSession RiichiWith(string tiles, string winningTile)
    {
        var t0 = DateTimeOffset.UtcNow;
        var settings = JapaneseSettings.Default;
        var session = GameSession.Start(settings, ["Ann", "Ben", "Cai", "Dee"], new Random(2), t0);
        var winner = session.Players.IndexOf("Ben");
        session = session.ToggleRiichi(winner);
        var hand = new RiichiHand(Tile.ParseMany(tiles), [], Tile.Parse(winningTile), false, session.SeatWind(winner),
            session.Position.RoundWind, RiichiCall.Riichi, RiichiBonus.None, [Tile.Parse("4z")], [Tile.Parse("4z")], 0);
        var score = RiichiScorer.Score(hand, settings);
        return session.RecordRiichiWin(winner, session.Players.IndexOf("Cai"), score.Value, score.Names, t0, WinDetails.From(hand, score));
    }
}
