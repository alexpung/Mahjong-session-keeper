using MahjongSessionKeeper.Domain.Rules;
using MahjongSessionKeeper.Domain.Rules.Japanese;
using MahjongSessionKeeper.Domain.Rules.Japanese.Scoring;
using MahjongSessionKeeper.Domain.Rules.ZungJung.Scoring;
using MahjongSessionKeeper.Domain.Sessions;
using MahjongSessionKeeper.Domain.Tiles;

namespace MahjongSessionKeeper.Domain.Tests;

/// <summary>Chips (shuugi): what earns them, who pays, and what they are worth at the end.</summary>
public class ChipTests
{
    private static readonly DateTimeOffset T0 = DateTimeOffset.UnixEpoch;
    private static readonly JapaneseSettings Rules = JapaneseSettings.For(RiichiPreset.Tenhou) with { Chips = ChipRules.Tenhou };

    private static GameSession Start(JapaneseSettings rules) =>
        GameSession.StartSeated(Guid.NewGuid(), rules, rules.ThreePlayers ? ["Ann", "Ben", "Cat"] : ["Ann", "Ben", "Cat", "Dan"], T0);

    private static GameSession Win(GameSession s, int winner, int? discarder, int chips, int han = 1, bool also = false, int yakuman = 0, PaoLiability? pao = null) =>
        s.RecordRiichiWin(winner, discarder, yakuman > 0 ? new(0, 0, yakuman) : new(han, 30), ["Riichi"], T0, sameDiscard: also, pao: pao, chips: chips);

    private static HandChips Count(JapaneseSettings rules, string tiles, string winning, bool selfDrawn = false, RiichiCall riichi = RiichiCall.Riichi,
        RiichiBonus bonuses = RiichiBonus.None, string ura = "", int red = 0, Meld? meld = null, int north = 0)
    {
        var hand = new RiichiHand(Tile.ParseMany(tiles), meld is null ? [] : [meld], Tile.Parse(winning), selfDrawn, Wind.South, Wind.East, riichi, bonuses,
            [Tile.Parse("9p")], ura == "" ? [] : Tile.ParseMany(ura), red, rules.ThreePlayers, north);
        return HandChips.Of(new(hand, RiichiScorer.Score(hand, rules)), rules);
    }

    [Fact]
    public void Ippatsu_each_ura_dora_and_each_red_five_earn_one()
    {
        // The ura indicator 7s points to 8s, of which the hand has three; the dora themselves earn nothing.
        var chips = Count(Rules, "234m555678p678s88s", "8s", bonuses: RiichiBonus.Ippatsu, ura: "7s", red: 2);
        Assert.Equal(new HandChips(1, 3, 2, 0), chips);
        Assert.Equal(6, chips.Total);
        Assert.Equal(0, Count(Rules with { Chips = null }, "234m555678p678s88s", "8s", bonuses: RiichiBonus.Ippatsu, ura: "7s", red: 2).Total);
    }

    [Fact]
    public void Red_fives_in_an_open_hand_count_only_where_agreed()
    {
        int Red(RedFiveChips rule, Meld? meld, string tiles) =>
            Count(Rules with { Chips = ChipRules.Tenhou with { RedFives = rule } }, tiles, "8s", riichi: RiichiCall.None, red: 1, meld: meld, selfDrawn: true).RedFives;
        var open = Meld.Pung(Tile.Parse("2p"));
        Assert.Equal((1, 0, 0), (Red(RedFiveChips.AnyHand, open, "234m567p67888s"), Red(RedFiveChips.ClosedHand, open, "234m567p67888s"), Red(RedFiveChips.None, open, "234m567p67888s")));
        Assert.Equal((1, 1, 0), (Red(RedFiveChips.AnyHand, null, "234m222567p67888s"), Red(RedFiveChips.ClosedHand, null, "234m222567p67888s"), Red(RedFiveChips.None, null, "234m222567p67888s")));
    }

    [Fact]
    public void Yakuman_chips_add_up_and_come_on_top_of_the_others()
    {
        // Suuankou by tsumo, with ippatsu and an ura dora triplet (the 1m indicator points to 2m).
        Assert.Equal(new HandChips(1, 3, 1, 5), Count(Rules, "222m444p555s666s88p", "6s", true, bonuses: RiichiBonus.Ippatsu, ura: "1m", red: 1));
        // Daisangen and tsuuiisou by ron: two yakuman.
        Assert.Equal(20, Count(Rules, "555666777z11122z", "1z", riichi: RiichiCall.None).Yakuman);
        Assert.Equal(10, Count(Rules with { StackYakuman = false }, "555666777z11122z", "1z", riichi: RiichiCall.None).Yakuman);
    }

    [Fact]
    public void Kazoe_yakuman_earns_yakuman_chips_only_where_agreed()
    {
        var kazoe = new RiichiValue(13, 30);
        Assert.Equal(0, ChipRules.Tenhou.ForYakuman(kazoe, false, Rules));
        var agreed = ChipRules.Tenhou with { Kazoe = true };
        Assert.Equal((10, 5), (agreed.ForYakuman(kazoe, false, Rules), agreed.ForYakuman(kazoe, true, Rules)));
        Assert.Equal(0, agreed.ForYakuman(kazoe, false, Rules with { KazoeYakuman = false }));
        Assert.Equal(0, agreed.ForYakuman(new(12, 30), false, Rules));
    }

    [Fact]
    public void An_ura_dora_on_the_norths_set_aside_counts()
    {
        var rules = JapaneseSettings.DefaultFor(RiichiTable.ThreeTsumoLoss) with { Chips = ChipRules.Tenhou };
        Assert.Equal(2, Count(rules, "234p567p234s67888s", "8s", ura: "3z", north: 2).Ura);
    }

    [Fact]
    public void The_discarder_pays_a_ron_and_everyone_a_tsumo_in_full()
    {
        var s = Win(Start(Rules), 1, 3, 3);
        Assert.Equal([0, 3, 0, -3], s.Chips.ToArray());
        s = Win(s, 1, null, 2);
        Assert.Equal([-2, 6, -2, -2], s.LastHandChips.ToArray());
        Assert.Equal([-2, 9, -2, -5], s.Chips.ToArray());
        // Points go as without chips, and taking the hand back takes its chips back.
        Assert.Equal(Win(Win(Start(Rules with { Chips = null }), 1, 3, 0), 1, null, 0).Scores.ToArray(), s.Scores.ToArray());
        Assert.Equal([0, 3, 0, -3], s.UndoLastHand().Chips.ToArray());

        var three = Win(Start(JapaneseSettings.DefaultFor(RiichiTable.ThreeTsumoLoss) with { Chips = ChipRules.Tenhou }), 0, null, 4);
        Assert.Equal([8, -4, -4], three.Chips.ToArray());
    }

    [Fact]
    public void Each_winner_of_a_double_ron_gets_their_own()
    {
        var s = Win(Win(Start(Rules), 1, 0, 2), 2, 0, 1, also: true);
        Assert.Equal([-3, 2, 1, 0], s.LastHandChips.ToArray());
        // They stay when a riichi put out late has the hand worked out again.
        var late = new WinDeclaration { Discarder = 0, Han = 1, Fu = 30, Riichi = true, Chips = 1 }.ApplyTo(Win(Start(Rules), 1, 0, 2), 2, 0, T0);
        Assert.Equal([-3, 2, 1, 0], late.LastHandChips.ToArray());
    }

    [Fact]
    public void Whoever_is_liable_pays_them_all()
    {
        Assert.Equal([15, -15, 0, 0], Win(Start(Rules), 0, null, 5, yakuman: 1, pao: new(1, 1)).Chips.ToArray());
        Assert.Equal([10, -10, 0, 0], Win(Start(Rules), 0, 2, 10, yakuman: 1, pao: new(1, 1)).Chips.ToArray());
        Assert.Equal([10, 0, -10, 0], Win(Start(Rules), 0, 2, 10, yakuman: 1, pao: new(2, 1)).Chips.ToArray());
    }

    [Fact]
    public void Going_below_zero_costs_the_agreed_chips_once()
    {
        var rules = Rules with { Chips = ChipRules.Tenhou with { Bust = 2 }, AllowNegativeScores = true };
        // Ann, the dealer, wins a yakuman (48,000) from Ben: below zero.
        var s = Win(Start(rules), 0, 1, 10, yakuman: 1);
        Assert.Equal([12, -12, 0, 0], s.Chips.ToArray());
        // Already below: only the win's own chips.
        Assert.Equal([1, -1, 0, 0], Win(s, 0, 1, 1).LastHandChips.ToArray());
        // A tsumo of 32,000 from each takes Cat and Dan below; Ben was there already.
        Assert.Equal([19, -5, -7, -7], Win(s, 0, null, 5, yakuman: 2).LastHandChips.ToArray());
    }

    [Fact]
    public void After_a_double_ron_the_first_in_turn_gets_the_bust_chips()
    {
        var rules = Rules with { Chips = ChipRules.Tenhou with { Bust = 3 }, AllowNegativeScores = true };
        // Dan deals in to Ben, then to Ann, who is first in turn after Dan. Only the two together take Dan below zero.
        var s = Win(Win(Start(rules), 1, 3, 0, han: 8), 0, 3, 0, han: 6, also: true);
        Assert.Equal([3, 0, 0, -3], s.LastHandChips.ToArray());
        Assert.Equal(s.LastHandChips.ToArray(), SessionSnapshot.FromJson(SessionSnapshot.From(s).ToJson()).ToSession().LastHandChips.ToArray());
        // A draw moves no chips.
        Assert.All(Start(rules).RecordRiichiDraw([true, false, false, false], false, T0).Chips, c => Assert.Equal(0, c));
    }

    [Fact]
    public void A_winner_taken_below_zero_pays_the_other_winner()
    {
        var rules = Rules with { Chips = ChipRules.Tenhou with { Bust = 5 }, AllowNegativeScores = true };
        // Ben wins two yakuman on Cat's discard, with Ann liable for them. Ann wins on it too, and is the first in turn.
        var s = Win(Win(Start(rules), 1, 2, 0, yakuman: 2, pao: new(0, 2)), 0, 2, 0, also: true);
        Assert.True(s.Scores[0] < 0 && s.Scores[2] < 0);
        // Cat pays the first in turn, Ann; Ann pays Ben, the other winner.
        Assert.Equal([0, 5, -5, 0], s.LastHandChips.ToArray());
    }

    [Fact]
    public void Points_corrected_before_a_hand_is_played_over_count_when_it_takes_someone_below_zero()
    {
        var rules = Rules with { Chips = ChipRules.Tenhou with { Bust = 5 }, AllowNegativeScores = true };
        var s = Win(Start(rules), 0, 1, 0).ApplyAdjustment(1, AdjustmentPayment.LosesPoints, 20000, null, AdjustmentReason.ScoreCorrection, null, T0).UndoLastHand();
        Assert.Equal(5000, s.Scores[1]);
        Assert.Equal([5, -5, 0, 0], Win(s, 0, 1, 0, han: 5).LastHandChips.ToArray());
    }

    [Fact]
    public void They_are_added_to_the_result_but_not_to_the_scores_or_the_places()
    {
        GameSession Played(int value) => Win(Start(Rules with { Chips = ChipRules.Tenhou with { Value = value } }), 1, 3, 3).EndNow(T0);
        var none = Played(0);
        var five = Played(5000);
        Assert.Equal(none.Scores.ToArray(), five.Scores.ToArray());
        Assert.Equal(none.Placings, five.Placings);
        Assert.Equal([0, 150, 0, -150], five.FinalPoints!.Value.Zip(none.FinalPoints!.Value, (a, b) => a - b).ToArray());
        Assert.Equal(0, five.FinalPoints!.Value.Sum());
        Assert.Equal(Win(Start(Rules with { Chips = null }), 1, 3, 0).EndNow(T0).FinalPoints!.Value.ToArray(), none.FinalPoints!.Value.ToArray());
    }

    [Fact]
    public void They_survive_saving_and_bad_ones_are_refused()
    {
        var rules = Rules with { Chips = new ChipRules(500, RedFiveChips.ClosedHand, 5, 3, true, 1) };
        var s = Win(Start(rules), 1, 3, 3);
        var snapshot = SessionSnapshot.FromJson(SessionSnapshot.From(s).ToJson());
        var back = snapshot.ToSession();
        Assert.Equal(rules.Chips, back.ChipRules);
        Assert.Equal(s.Chips.ToArray(), back.Chips.ToArray());

        Assert.Throws<FormatException>(() => (snapshot with { Hands = [snapshot.Hands[0] with { Chips = -1 }] }).ToSession());
        Assert.Throws<FormatException>(() => (snapshot with { Hands = [snapshot.Hands[0] with { Chips = ChipRules.MaxPerWin + 1 }] }).ToSession());
        Assert.Throws<FormatException>(() => (snapshot with { Settings = snapshot.Settings with { Chips = null } }).ToSession());
        foreach (var bad in new[] { ChipRules.Tenhou with { Value = -100 }, ChipRules.Tenhou with { Value = 150 }, ChipRules.Tenhou with { YakumanRon = 51 }, ChipRules.Tenhou with { Bust = 21 }, ChipRules.Tenhou with { RedFives = (RedFiveChips)9 } })
            Assert.Throws<FormatException>(() => (snapshot.Settings with { Chips = bad }).ToSettings());

        Assert.Throws<InvalidOperationException>(() => Win(Start(Rules with { Chips = null }), 1, 3, 1));
        Assert.Throws<ArgumentException>(() => Win(Start(Rules), 1, 3, -1));
        Assert.DoesNotContain("chips", SessionSnapshot.From(Win(Start(Rules with { Chips = null }), 1, 3, 0)).ToJson());
    }
}
