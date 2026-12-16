using MahjongSessionKeeper.Domain.Rules.ZungJung;
using MahjongSessionKeeper.Domain.Rules.ZungJung.Scoring;
using MahjongSessionKeeper.Domain.Sessions;
using MahjongSessionKeeper.Domain.Tiles;

namespace MahjongSessionKeeper.Domain.Tests;

public class ZungJungScorerTests
{
    private static readonly ZungJungSettings Settings = ZungJungSettings.Default;

    private static WinningHand Hand(string concealed, string winning, bool selfDrawn = false,
        Meld[]? melds = null, Wind seat = Wind.South, WinBonus bonuses = WinBonus.None) =>
        new(Tile.ParseMany(concealed), melds ?? [], Tile.Parse(winning), selfDrawn, seat, bonuses);

    private static HandScore Score(WinningHand hand, ZungJungSettings? settings = null) =>
        ZungJungScorer.Score(hand, settings ?? Settings);

    private static string[] Names(HandScore s) => s.Patterns.Select(p => p.Name).Order().ToArray();

    [Fact]
    public void Tile_notation_round_trips()
    {
        foreach (var t in Tile.All) Assert.Equal(t, Tile.Parse(t.ToString()));
        Assert.Equal(Tile.Parse("5m"), Tile.Parse("0m"));
        Assert.Equal("Red Dragon", Tile.Parse("7z").Name);
        Assert.Equal(14, Tile.ParseMany("123m456p789s11222z").Count);
    }

    [Fact]
    public void Hand_with_no_patterns_is_a_chicken_hand()
    {
        var hand = Hand("123p456s678s22z", "8s", melds: [Meld.Pung(Tile.Parse("9m"))]);
        Assert.Equal(1, Score(hand).Value);
        Assert.Equal(["Chicken Hand"], Names(Score(hand)));
        Assert.Equal(0, Score(hand, Settings with { ChickenHand = ChickenHandRule.ZeroPoints }).Value);

        var notAllowed = Score(hand, Settings with { ChickenHand = ChickenHandRule.NotAllowed });
        Assert.Null(notAllowed.Value);
        Assert.False(notAllowed.IsAllowed);
    }

    [Fact]
    public void All_sequences_concealed_no_terminals()
    {
        var s = Score(Hand("234m345p567s678s55p", "5p"));
        Assert.Equal(15, s.Value);
        Assert.Equal(["All Sequences", "Concealed Hand", "No Terminals"], Names(s));
    }

    [Fact]
    public void Pure_one_suit_nine_tile_straight_and_identical_sequences_add_up()
    {
        // 123 456 789 123 99 in characters: 5 + 5 + 80 + 10 + 40 = 140.
        var s = Score(Hand("123456789123m99m", "9m", selfDrawn: true));
        Assert.Equal(140, s.Value);
        Assert.Equal(["All Sequences", "Concealed Hand", "Nine-Tile Straight", "Pure One-Suit", "Two Identical Sequences"], Names(s));
    }

    [Fact]
    public void Big_three_dragons_counts_value_honor_per_set()
    {
        // Concealed 5, Value Honor ×3 30, Big Three Dragons 130, Three Concealed Triplets 30,
        // Mixed One-Suit 40, Mixed Lesser Terminals 40 = 275.
        var s = Score(Hand("555666777z123m99m", "3m"));
        Assert.Equal(275, s.Value);
        Assert.Contains(s.Patterns, p => p is { Name: "Value Honor", Count: 3, Value: 30 });
    }

    [Fact]
    public void Four_concealed_triplets_self_drawn_scores_160_as_in_the_rules()
    {
        var s = Score(Hand("111m222p333s444m55z", "4m", selfDrawn: true));
        Assert.Equal(160, s.Value);
        Assert.Equal(["All Triplets", "Concealed Hand", "Four Concealed Triplets"], Names(s));
    }

    [Fact]
    public void Triplet_completed_by_a_discard_is_not_concealed()
    {
        var s = Score(Hand("111m222p333s444m55z", "4m"));
        Assert.Equal(65, s.Value); // Concealed 5 + All Triplets 30 + Three Concealed Triplets 30
    }

    [Fact]
    public void Winning_discard_can_go_to_the_pair_to_keep_triplets_concealed()
    {
        var s = Score(Hand("111m222p333s444m55z", "5z"));
        Assert.Equal(160, s.Value);
    }

    [Theory]
    [InlineData("4p", true, 135)]  // read as triplets: 100 + 30 + 5
    [InlineData("4p", false, 135)] // discard into the 456p chow keeps all triplets concealed
    [InlineData("3m", false, 130)] // triplet reading loses a concealed triplet (110), so sequences win: 120 + 5 + 5
    public void Freedom_of_count_picks_the_best_reading(string winning, bool selfDrawn, int expected)
    {
        Assert.Equal(expected, Score(Hand("111222333m456p99s", winning, selfDrawn)).Value);
    }

    [Fact]
    public void Seven_pairs_scores_30_plus_compatible_patterns()
    {
        Assert.Equal(30, Score(Hand("112233m4455p6677s", "7s")).Value);
        var honors = Score(Hand("11223344556677z", "7z", selfDrawn: true));
        Assert.Equal(320, honors.Value); // All Honors is a limit pattern
    }

    [Fact]
    public void Two_identical_sequences_twice_beats_seven_pairs()
    {
        // 123 123 456 456 77: All Sequences 5 + Concealed 5 + Pure One-Suit 80 + Twice 60 = 150.
        var s = Score(Hand("11223344556677m", "7m", selfDrawn: true));
        Assert.Equal(150, s.Value);
        Assert.Contains("Two Identical Sequences Twice", Names(s));
    }

    [Fact]
    public void Thirteen_terminals()
    {
        var s = Score(Hand("19m19p19s1234567z1m", "1m"));
        Assert.Equal(160, s.Value);
        Assert.Equal(["Thirteen Terminals"], Names(s));
    }

    [Fact]
    public void Listed_limit_pattern_scores_alone()
    {
        var s = Score(Hand("111222333444z55m", "5m", selfDrawn: true));
        Assert.Equal(400, s.Value);
        Assert.Equal(["Big Four Winds"], Names(s));
        Assert.NotNull(s.Note);
    }

    [Fact]
    public void Total_over_320_is_capped()
    {
        // Triplet reading: All Triplets 30 + Four Concealed 125 + Concealed 5 + Pure One-Suit 80 + Four Consecutive 200.
        var s = Score(Hand("111222333444m55m", "5m", selfDrawn: true));
        Assert.Equal(320, s.Value);
        Assert.Contains("capped", s.Note);
    }

    [Fact]
    public void Declared_kong_and_seat_wind()
    {
        var kong = Hand("123m456m789p11s", "1s", melds: [Meld.Kong(Tile.Parse("5z"))]);
        Assert.Equal(15, Score(kong).Value); // Value Honor 10 + One Kong 5

        var seatWind = Hand("222z123m456p789s11p", "1p", seat: Wind.South, melds: []);
        Assert.Contains(Score(seatWind).Patterns, p => p.Name == "Value Honor");
        var otherSeat = seatWind with { SeatWind = Wind.West };
        Assert.DoesNotContain(Score(otherSeat).Patterns, p => p.Name == "Value Honor");
    }

    [Fact]
    public void Concealed_kong_keeps_the_hand_concealed()
    {
        var s = Score(Hand("234m345p567s55p", "5p", melds: [Meld.Kong(Tile.Parse("8s"), concealed: true)]));
        Assert.Contains("Concealed Hand", Names(s));
        Assert.Contains("One Kong", Names(s));
    }

    [Fact]
    public void Three_similar_sequences_with_lesser_terminals()
    {
        // Concealed 5 + All Sequences 5 + Three Similar 35 + Mixed Lesser Terminals 40 = 85.
        var s = Score(Hand("123m123p123s789m55z", "9m"));
        Assert.Equal(85, s.Value);
    }

    [Fact]
    public void Nine_gates()
    {
        var s = Score(Hand("11123455678999p", "5p", selfDrawn: true));
        Assert.Equal(480, s.Value);
        Assert.Equal(["Nine Gates"], Names(s));
    }

    [Fact]
    public void Incidental_bonuses_add()
    {
        var s = Score(Hand("234m345p567s678s55p", "5p", selfDrawn: true, bonuses: WinBonus.FinalDraw | WinBonus.WinOnKong));
        Assert.Equal(35, s.Value);
    }

    [Fact]
    public void Invalid_hands_are_rejected()
    {
        Assert.Throws<ArgumentException>(() => Score(Hand("234m345p567s678s5p", "5p")));        // 13 tiles
        Assert.Throws<ArgumentException>(() => Score(Hand("234m345p567s678s55p", "9m")));       // winning tile not in hand
        Assert.Throws<ArgumentException>(() => Score(Hand("1357m2468p1357s77z", "1m")));        // not a winning shape
        Assert.Throws<ArgumentException>(() => Score(Hand("234m345p567s678s55p", "5p", selfDrawn: false, bonuses: WinBonus.FinalDraw)));
        Assert.Throws<ArgumentException>(() => Score(Hand("234m345p567s678s55p", "5p", selfDrawn: true, seat: Wind.South, bonuses: WinBonus.BlessingOfHeaven)));
        Assert.False(ZungJungScorer.IsComplete(Hand("1357m2468p1357s77z", "1m")));
        Assert.True(ZungJungScorer.IsComplete(Hand("234m345p567s678s55p", "5p")));
    }

    [Theory]
    [InlineData("123m456p789s1122z", "1z 2z")]          // two pairs: either makes a pung
    [InlineData("1112345678999m", "1m 2m 3m 4m 5m 6m 7m 8m 9m")] // Nine Gates waits on every tile of the suit
    [InlineData("123m456p789s111z5z", "5z")]           // a single wait
    [InlineData("123m456p789s1z3z5z7z", "")]           // not one tile from a win
    public void The_tiles_a_hand_one_short_waits_on(string concealed, string waits)
    {
        var found = ZungJungScorer.WinningTiles(Tile.ParseMany(concealed), [], selfDrawn: false, Wind.East);

        Assert.Equal(waits, string.Join(' ', found));
    }

    [Fact]
    public void A_tile_held_four_times_is_not_waited_on()
    {
        // 1111m 23m + three sets: the 1m-4m wait is down to 4m, all four 1m being in the hand.
        var found = ZungJungScorer.WinningTiles(Tile.ParseMany("123m"), [Meld.Kong(Tile.Parse("1m")) with { Concealed = true }, Meld.Pung(Tile.Parse("5z")), Meld.Pung(Tile.Parse("6z")), Meld.Pung(Tile.Parse("7z"))], selfDrawn: true, Wind.East);

        Assert.DoesNotContain(Tile.Parse("1m"), found);
    }
}
