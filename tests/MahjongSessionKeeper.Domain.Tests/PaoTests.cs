using MahjongSessionKeeper.Domain.Rules;
using MahjongSessionKeeper.Domain.Rules.Japanese;
using MahjongSessionKeeper.Domain.Rules.Japanese.Scoring;
using MahjongSessionKeeper.Domain.Rules.ZungJung.Scoring;
using MahjongSessionKeeper.Domain.Sessions;
using MahjongSessionKeeper.Domain.Tiles;

namespace MahjongSessionKeeper.Domain.Tests;

/// <summary>Who feeds the last set of a yakuman is liable for it (pao).</summary>
public class PaoTests
{
    private static readonly DateTimeOffset T0 = DateTimeOffset.UnixEpoch;

    /// <summary>One honba, the dealer (seat 0) wins, and seat 1 is liable.</summary>
    private static GameSession Won(JapaneseSettings settings, int? discarder, int yakuman, int fed = 1, int pao = 1, int winner = 0) =>
        GameSession.StartSeated(Guid.NewGuid(), settings with { AbortiveDraws = true, AllowNegativeScores = true }, ["Ann", "Ben", "Cat", "Dan"], T0)
            .RecordRiichiDraw(new bool[4], abortive: true, T0)
            .RecordRiichiWin(winner, discarder, new RiichiValue(0, 0, yakuman), ["Daisangen"], T0, pao: new PaoLiability(pao, fed));

    /// <summary>The examples in the WRC rules, for a dealer's hand with one counter.</summary>
    [Theory]
    [InlineData(null, 1, new[] { 48300, -48300, 0, 0 })]
    [InlineData(2, 1, new[] { 48300, -24000, -24300, 0 })]
    [InlineData(null, 2, new[] { 96300, -64100, -16100, -16100 })]
    [InlineData(2, 2, new[] { 96300, -24000, -72300, 0 })]
    public void Wrc_examples(int? discarder, int yakuman, int[] expected) =>
        Assert.Equal(expected, Won(JapaneseSettings.For(RiichiPreset.Wrc), discarder, yakuman).LastHandDeltas.ToArray());

    [Theory]
    [InlineData(null, new[] { 96300, -96300, 0, 0 })]
    [InlineData(2, new[] { 96300, -48300, -48000, 0 })]
    public void In_Tenhou_the_whole_hand_and_the_honba(int? discarder, int[] expected) =>
        Assert.Equal(expected, Won(JapaneseSettings.For(RiichiPreset.Tenhou), discarder, 2).LastHandDeltas.ToArray());

    [Theory]
    [InlineData(RiichiPreset.MahjongSoul)]
    [InlineData(RiichiPreset.MLeague)]
    public void Elsewhere_the_fed_yakuman_and_the_honba(RiichiPreset preset)
    {
        var rules = JapaneseSettings.For(preset);
        Assert.Equal([96300, -64300, -16000, -16000], Won(rules, null, 2).LastHandDeltas.ToArray());
        Assert.Equal([96300, -24300, -72000, 0], Won(rules, 2, 2).LastHandDeltas.ToArray());
    }

    [Fact]
    public void A_non_dealers_tsumo()
    {
        var s = Won(JapaneseSettings.For(RiichiPreset.Ema), null, 1, winner: 2);
        Assert.Equal([0, -32300, 32300, 0], s.LastHandDeltas.ToArray());
        Assert.Equal(32000, ((WinRecord)s.Hands[^1]).HandValue);
    }

    [Fact]
    public void Who_deals_in_pays_it_all_as_usual()
    {
        var s = Won(JapaneseSettings.For(RiichiPreset.Tenhou), 1, 1);
        Assert.Equal([48300, -48300, 0, 0], s.LastHandDeltas.ToArray());
        Assert.Null(((WinRecord)s.Hands[^1]).Pao);
    }

    [Fact]
    public void It_is_refused_where_it_makes_no_sense()
    {
        var rules = JapaneseSettings.For(RiichiPreset.Tenhou);
        Assert.Throws<ArgumentException>(() => Won(rules, null, 1, pao: 0));
        Assert.Throws<ArgumentException>(() => Won(rules, null, 1, fed: 2));
        Assert.Throws<ArgumentException>(() => Won(rules, null, 0));
        Assert.Throws<InvalidOperationException>(() => Won(rules with { Pao = PaoRule.None }, null, 1));
    }

    [Fact]
    public void In_a_double_ron_the_liable_player_pays_that_winners_honba()
    {
        // Dan deals in to Ben, then also to Ann, who takes the honba as first in turn; Cat is liable for Ann's hand.
        var s = GameSession.StartSeated(Guid.NewGuid(), JapaneseSettings.For(RiichiPreset.MahjongSoul) with { AllowNegativeScores = true }, ["Ann", "Ben", "Cat", "Dan"], T0)
            .RecordRiichiDraw(new bool[4], abortive: true, T0)
            .RecordRiichiWin(1, 3, new RiichiValue(1, 30), ["Riichi"], T0)
            .RecordRiichiWin(0, 3, new RiichiValue(0, 0, 1), ["Daisangen"], T0, sameDiscard: true, pao: new(2, 1));
        Assert.Equal([48300, 1000, -24300, -25000], s.LastHandDeltas.ToArray());
        var back = SessionSnapshot.FromJson(SessionSnapshot.From(s).ToJson()).ToSession();
        Assert.Equal(s.Scores.ToArray(), back.Scores.ToArray());
        Assert.Equal(new PaoLiability(2, 1), ((WinRecord)back.Hands[^1]).Pao);
        Assert.Equal(25000 + 1300, s.UndoLastHand().Scores[1]);
    }

    [Fact]
    public void A_players_declaration_carries_it()
    {
        var s = GameSession.StartSeated(Guid.NewGuid(), JapaneseSettings.For(RiichiPreset.Tenhou), ["Ann", "Ben", "Cat", "Dan"], T0);
        var after = new WinDeclaration { SelfDrawn = true, Yakuman = 1, Pao = 2, PaoYakuman = 1 }.ApplyTo(s, 1, 0, T0);
        Assert.Equal([0, 32000, -32000, 0], after.LastHandDeltas.ToArray());
        Assert.Throws<FormatException>(() => new WinDeclaration { SelfDrawn = true, Yakuman = 1, Pao = 1 }.ApplyTo(s, 1, 0, T0));
    }

    [Fact]
    public void A_game_saved_before_these_rules_goes_on_without_them()
    {
        var saved = SettingsSnapshot.From(JapaneseSettings.For(RiichiPreset.Tenhou)) with { Pao = null, PaoFourKans = null, PaoPaysHonba = null, TripleRonDraw = null };
        var old = (JapaneseSettings)saved.ToSettings();
        Assert.Equal((PaoRule.None, false), (old.Pao, old.TripleRonDraw));
    }

    private static Meld Pon(string tile) => new(MeldKind.Pung, Tile.Parse(tile));
    private static Meld Kan(string tile, bool concealed = false) => new(MeldKind.Kong, Tile.Parse(tile), concealed);

    private static IReadOnlyList<PaoSet> Found(JapaneseSettings rules, params Meld[] melds) =>
        RiichiPao.Of(new RiichiHand([], melds, default!, false, Wind.East, Wind.East), rules);

    [Fact]
    public void It_is_asked_about_only_when_every_set_is_down_and_one_was_called()
    {
        var tenhou = JapaneseSettings.For(RiichiPreset.Tenhou);
        Assert.Equal([new PaoSet("Daisangen", 1)], Found(tenhou, Pon("5z"), Pon("6z"), Kan("7z", concealed: true)));
        Assert.Empty(Found(tenhou, Pon("5z"), Pon("6z")));
        Assert.Empty(Found(tenhou, Kan("5z", true), Kan("6z", true), Kan("7z", true)));
        Assert.Empty(Found(tenhou with { Pao = PaoRule.None }, Pon("5z"), Pon("6z"), Pon("7z")));
        Meld[] winds = [Pon("1z"), Pon("2z"), Pon("3z"), Pon("4z")];
        Assert.Equal([new PaoSet("Daisuushii", 1)], Found(tenhou, winds));
        Assert.Equal([new PaoSet("Daisuushii", 2)], Found(JapaneseSettings.For(RiichiPreset.MahjongSoul), winds));
        Meld[] kans = [Kan("1m"), Kan("2m"), Kan("3m"), Kan("4m", true)];
        Assert.Empty(Found(tenhou, kans));
        Assert.Equal([new PaoSet("Suukantsu", 1)], Found(JapaneseSettings.For(RiichiPreset.MLeague), kans));
    }
}
