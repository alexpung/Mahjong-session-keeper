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

    public static TheoryData<string, Func<SessionSnapshot, SessionSnapshot>> BadSnapshots => new()
    {
        { "version", s => s with { Version = 99 } },
        { "no id", s => s with { Id = Guid.Empty } },
        { "three players", s => s with { Players = ["A", "B", "C"] } },
        { "same names", s => s with { Players = ["A", "a", "C", "D"] } },
        { "no length", s => s with { Settings = s.Settings with { Rounds = null, TimeLimitMinutes = null } } },
        { "both lengths", s => s with { Settings = s.Settings with { Rounds = 2, TimeLimitMinutes = 60 } } },
        { "rounds out of range", s => s with { Settings = s.Settings with { Rounds = 9 } } },
        { "cap out of range", s => s with { Settings = s.Settings with { DiscardCap = 0 } } },
        { "unknown ruleset", s => s with { Settings = s.Settings with { Ruleset = RulesetKind.Japanese } } },
        { "winner not a seat", s => s with { Hands = [s.Hands[0] with { Winner = 4 }] } },
        { "discarder is winner", s => s with { Hands = [s.Hands[0] with { Discarder = 1 }] } },
        { "payments don't balance", s => s with { Hands = [s.Hands[0] with { Deltas = [10, 10, 10, 10] }] } },
        { "three payments", s => s with { Hands = [s.Hands[0] with { Deltas = [10, -5, -5] }] } },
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
}
