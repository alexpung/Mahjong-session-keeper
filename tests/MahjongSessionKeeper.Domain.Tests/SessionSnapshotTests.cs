using MahjongSessionKeeper.Domain.Rules;
using MahjongSessionKeeper.Domain.Rules.ZungJung;
using MahjongSessionKeeper.Domain.Sessions;

namespace MahjongSessionKeeper.Domain.Tests;

public class SessionSnapshotTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 15, 19, 0, 0, TimeSpan.Zero);

    private static GameSession Played(RulesetSettings settings)
    {
        var s = GameSession.Start(settings, ["Ann", "Ben", "Cai", "Dee"], new Random(7), T0);
        s = s.RecordWin(1, selfDrawn: false, discarder: 2, 40, ["All Pungs"], T0.AddMinutes(10));
        s = s.RecordDraw(T0.AddMinutes(20));
        s = s.RecordWin(3, selfDrawn: true, discarder: null, 15, [], T0.AddMinutes(30));
        return s;
    }

    [Fact]
    public void Round_trip_through_json_keeps_everything()
    {
        var settings = ZungJungSettings.Default with
        {
            Length = new TimeLimit(75),
            StartingScore = 500,
            AllowNegativeScores = false,
            DiscardCap = 30,
            ChickenHand = ChickenHandRule.NotAllowed,
        };
        var session = Played(settings);

        var json = SessionSnapshot.From(session).ToJson();
        var restored = SessionSnapshot.FromJson(json).ToSession();

        Assert.Equal(session.Id, restored.Id);
        Assert.Equal(session.StartedAt, restored.StartedAt);
        Assert.Equal(session.Players.ToArray(), restored.Players.ToArray());
        Assert.Equal(session.Settings, restored.Settings);
        Assert.Equal(session.Scores.ToArray(), restored.Scores.ToArray());
        Assert.Equal(session.DealerSeat, restored.DealerSeat);
        Assert.Equal(session.Hands.Count, restored.Hands.Count);
        var win = Assert.IsType<WinRecord>(restored.Hands[0]);
        Assert.Equal(["All Pungs"], win.Patterns.ToArray());
        Assert.Equal(2, win.Discarder);
        Assert.IsType<DrawRecord>(restored.Hands[1]);
        Assert.Contains("\"chickenHand\":\"NotAllowed\"", json);
    }

    [Fact]
    public void Restored_session_can_carry_on()
    {
        var restored = SessionSnapshot.FromJson(SessionSnapshot.From(Played(ZungJungSettings.Default)).ToJson()).ToSession();
        var next = restored.RecordDraw(T0.AddMinutes(40));
        Assert.Equal(4, next.HandNumber);
        Assert.Equal(1, next.RoundNumber);
    }

    private static GameSession WithHand()
    {
        var hand = new MahjongSessionKeeper.Domain.Rules.ZungJung.Scoring.WinningHand(
            MahjongSessionKeeper.Domain.Tiles.Tile.ParseMany("234m345p66s777z"),
            [MahjongSessionKeeper.Domain.Rules.ZungJung.Scoring.Meld.Pung(MahjongSessionKeeper.Domain.Tiles.Tile.Parse("5s"))],
            MahjongSessionKeeper.Domain.Tiles.Tile.Parse("7z"), SelfDrawn: false, Wind.South);
        var score = MahjongSessionKeeper.Domain.Rules.ZungJung.Scoring.ZungJungScorer.Score(hand, ZungJungSettings.Default);
        var s = GameSession.Start(ZungJungSettings.Default, ["Ann", "Ben", "Cai", "Dee"], new Random(3), T0);
        return s.RecordWin(1, false, 2, score.Value!.Value, score.Patterns.Select(p => p.Name), T0, WinDetails.From(hand, score));
    }

    [Fact]
    public void Winning_hand_round_trips()
    {
        var session = WithHand();
        var restored = SessionSnapshot.FromJson(SessionSnapshot.From(session).ToJson()).ToSession();
        var before = ((WinRecord)session.Hands[0]).Details!;
        var after = ((WinRecord)restored.Hands[0]).Details!;
        Assert.Equal(before.ConcealedTiles.ToArray(), after.ConcealedTiles.ToArray());
        Assert.Equal(before.Melds.ToArray(), after.Melds.ToArray());
        Assert.Equal(before.WinningTile, after.WinningTile);
        Assert.Equal(before.Patterns.ToArray(), after.Patterns.ToArray());
        Assert.Equal(before.Note, after.Note);
        Assert.Equal(10, after.RestOfHand.Count());
    }

    [Fact]
    public void Red_fives_round_trip()
    {
        var session = WithHand();
        var win = (WinRecord)session.Hands[0];
        var five = MahjongSessionKeeper.Domain.Tiles.Tile.Parse("5s");
        var red = GameSession.Start(ZungJungSettings.Default, ["Ann", "Ben", "Cai", "Dee"], new Random(3), T0)
            .RecordWin(1, false, 2, win.HandValue, win.Patterns, T0, win.Details! with { RedFiveTiles = [five] });
        var json = SessionSnapshot.From(red).ToJson();
        Assert.Contains("\"red\"", json);
        var after = ((WinRecord)SessionSnapshot.FromJson(json).ToSession().Hands[0]).Details!;
        Assert.Equal([five], after.RedFives.ToArray());
        Assert.False(after.RedWinningTile);
        Assert.DoesNotContain("\"red\"", SessionSnapshot.From(session).ToJson());
    }

    [Fact]
    public void Win_without_a_hand_still_loads() =>
        Assert.Null(((WinRecord)SessionSnapshot.From(Played(ZungJungSettings.Default)).ToSession().Hands[0]).Details);

    public static TheoryData<string, Func<WinDetailsSnapshot, WinDetailsSnapshot>> BadHands => new()
    {
        { "not a tile", h => h with { WinningTile = "9z" } },
        { "winning tile missing", h => h with { WinningTile = "1m" } },
        { "too few tiles", h => h with { Concealed = h.Concealed.Skip(1).ToList() } },
        { "chow from 8", h => h with { Melds = [new MeldSnapshot(MahjongSessionKeeper.Domain.Rules.ZungJung.Scoring.MeldKind.Chow, "8m", false)] } },
        { "concealed pung", h => h with { Melds = [new MeldSnapshot(MahjongSessionKeeper.Domain.Rules.ZungJung.Scoring.MeldKind.Pung, "5s", true)] } },
        { "red six", h => h with { Red = ["6m"] } },
        { "more red fives than fives", h => h with { Red = ["5s", "5s", "5s", "5s"] } },
        { "red five not held", h => h with { Red = ["5m"] } },
        { "red winning tile not red", h => h with { Red = ["5s"], RedWinning = true } },
        { "huge pattern name", h => h with { Patterns = [new PatternSnapshot("1", new string('x', 500), 5, 1)] } },
    };

    [Theory]
    [MemberData(nameof(BadHands))]
    public void Invalid_winning_hands_are_rejected(string _, Func<WinDetailsSnapshot, WinDetailsSnapshot> spoil)
    {
        var good = SessionSnapshot.From(WithHand());
        var bad = good with { Hands = [good.Hands[0] with { Hand = spoil(good.Hands[0].Hand!) }] };
        Assert.Throws<FormatException>(() => bad.ToSession());
    }

    public static TheoryData<string, Func<SessionSnapshot, SessionSnapshot>> BadSnapshots => new()
    {
        { "version", s => s with { Version = 99 } },
        { "no id", s => s with { Id = Guid.Empty } },
        { "three players", s => s with { Players = ["A", "B", "C"] } },
        { "same names", s => s with { Players = ["A", "a", "C", "D"] } },
        { "no length", s => s with { Settings = s.Settings with { Rounds = null, TimeLimitMinutes = null } } },
        { "both lengths", s => s with { Settings = s.Settings with { Rounds = 2, TimeLimitMinutes = 60 } } },
        { "rounds out of range", s => s with { Settings = s.Settings with { Rounds = 17 } } },
        { "cap out of range", s => s with { Settings = s.Settings with { DiscardCap = 0 } } },
        { "unknown ruleset", s => s with { Settings = s.Settings with { Ruleset = (RulesetKind)99 } } },
        { "winner not a seat", s => s with { Hands = [s.Hands[0] with { Winner = 4 }] } },
        { "discarder is winner", s => s with { Hands = [s.Hands[0] with { Discarder = 1 }] } },
        { "payments don't balance", s => s with { Hands = [s.Hands[0] with { Deltas = [10, 10, 10, 10] }] } },
        { "three payments", s => s with { Hands = [s.Hands[0] with { Deltas = [10, -5, -5] }] } },
        { "hand value too large", s => s with { Hands = [s.Hands[0] with { HandValue = HandSnapshot.MaxHandValue + 1 }] } },
        { "payments too large", s => s with { Hands = [s.Hands[0] with { Deltas = [int.MaxValue, int.MaxValue, 2, 0] }] } },
    };

    [Theory]
    [MemberData(nameof(BadSnapshots))]
    public void Invalid_snapshots_are_rejected(string _, Func<SessionSnapshot, SessionSnapshot> spoil)
    {
        var good = SessionSnapshot.From(Played(ZungJungSettings.Default));
        Assert.Throws<FormatException>(() => spoil(good).ToSession());
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("null")]
    [InlineData("{\"settings\":{\"chickenHand\":\"Sometimes\"}}")]
    public void Bad_json_is_a_format_error(string json) =>
        Assert.Throws<FormatException>(() => SessionSnapshot.FromJson(json));

    [Fact]
    public void Ending_early_round_trips()
    {
        var s = GameSession.Start(ZungJungSettings.Default, ["Ann", "Ben", "Cai", "Dee"], new Random(3), T0).RecordDraw(T0).EndNow(T0.AddHours(1));
        var json = SessionSnapshot.From(s).ToJson();
        Assert.Contains("\"endedEarlyAt\"", json);
        var restored = SessionSnapshot.FromJson(json).ToSession();
        Assert.Equal(s.EndedEarlyAt, restored.EndedEarlyAt);
        Assert.True(restored.IsOver);
        Assert.DoesNotContain("endedEarlyAt", SessionSnapshot.From(s.UndoLastHand()).ToJson());
    }

    [Fact]
    public void Screen_turn_round_trips_and_is_checked()
    {
        var s = GameSession.Start(ZungJungSettings.Default, ["Ann", "Ben", "Cai", "Dee"], new Random(3), T0);
        Assert.DoesNotContain("screenTurn", SessionSnapshot.From(s).ToJson());
        Assert.Equal(3, s.TurnScreen(-1).ScreenTurn);
        Assert.Equal(1, s.TurnScreen(5).ScreenTurn);
        var turned = s.TurnScreen(2);
        Assert.Equal(2, SessionSnapshot.FromJson(SessionSnapshot.From(turned).ToJson()).ToSession().ScreenTurn);
        Assert.Throws<FormatException>(() => (SessionSnapshot.From(s) with { ScreenTurn = 4 }).ToSession());
    }

    [Fact]
    public void Win_announcement_round_trips_and_is_checked()
    {
        var s = GameSession.Start(ZungJungSettings.Default, ["Ann", "Ben", "Cai", "Dee"], new Random(3), T0);
        Assert.Equal(WinAnnouncement.Default, s.Announcement);
        Assert.DoesNotContain("announcement", SessionSnapshot.From(s).ToJson());
        var quiet = s.Announce(new WinAnnouncement(Show: true, Seconds: 30, Voice: false));
        var json = SessionSnapshot.From(quiet).ToJson();
        Assert.Contains("\"announcement\"", json);
        Assert.Equal(new WinAnnouncement(true, 30, false), SessionSnapshot.FromJson(json).ToSession().Announcement);
        Assert.Throws<ArgumentException>(() => s.Announce(new WinAnnouncement(Seconds: 2)));
        Assert.Throws<FormatException>(() => (SessionSnapshot.From(s) with { Announcement = new WinAnnouncement(Seconds: 500) }).ToSession());
    }

    [Fact]
    public void A_new_end_time_round_trips_and_is_checked()
    {
        var s = GameSession.Start(ZungJungSettings.Default with { Length = new TimeLimit(60) }, ["Ann", "Ben", "Cai", "Dee"], new Random(3), T0);
        Assert.DoesNotContain("endsAt", SessionSnapshot.From(s).ToJson());

        var moved = s.SetDeadline(T0.AddMinutes(95), T0.AddMinutes(10));
        var restored = SessionSnapshot.FromJson(SessionSnapshot.From(moved).ToJson()).ToSession();
        Assert.Equal(T0.AddMinutes(95), restored.Deadline);

        Assert.Throws<FormatException>(() => (SessionSnapshot.From(s) with { EndsAt = T0.AddMinutes(-1) }).ToSession());
        Assert.Throws<FormatException>(() => (SessionSnapshot.From(s) with { EndsAt = s.LatestDeadline.AddMinutes(1) }).ToSession());
        var rounds = GameSession.Start(ZungJungSettings.Default, ["Ann", "Ben", "Cai", "Dee"], new Random(3), T0);
        Assert.Throws<FormatException>(() => (SessionSnapshot.From(rounds) with { EndsAt = T0.AddMinutes(30) }).ToSession());
    }

    [Fact]
    public void Changed_rounds_round_trip()
    {
        var s = GameSession.Start(ZungJungSettings.Default, ["Ann", "Ben", "Cai", "Dee"], new Random(3), T0).ChangeRounds(2);
        Assert.Equal(new RoundLimit(2), SessionSnapshot.FromJson(SessionSnapshot.From(s).ToJson()).ToSession().Settings.Length);
    }
}
