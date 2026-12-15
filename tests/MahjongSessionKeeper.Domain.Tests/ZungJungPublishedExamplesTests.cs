using MahjongSessionKeeper.Domain.Rules.ZungJung;
using MahjongSessionKeeper.Domain.Rules.ZungJung.Scoring;
using MahjongSessionKeeper.Domain.Sessions;
using MahjongSessionKeeper.Domain.Tiles;

namespace MahjongSessionKeeper.Domain.Tests;

/// <summary>
/// Scoring examples published for Zung Jung v3.3, turned into complete hands.
/// Sources:
///   [R]  https://www.zj-mahjong.info/zj33_rules_eng.html (official rules, v3.3)
///   [P]  https://www.zj-mahjong.info/zj33_patterns_eng.html (official pattern list, v3.3)
///   [F]  http://www.zj-mahjong.info/zj_freecount_eng.html (official "Freedom of Count", written for v3.0)
///   [H]  https://www.zungjungmahjong.com/how-to-play-zj/
///   [B]  https://www.zungjungmahjong.com/basic-rules-and-the-payoff-scheme/
///   [S]  https://www.zungjungmahjong.com/theres-strength-in-numbers/
///   [W]  https://www.zungjungmahjong.com/what-patterns-to-start-with/
/// Where a source shows only the tiles that make a pattern, the rest of the hand was filled in
/// with sets chosen to add nothing (or a stated, commented amount) to the total.
/// Honors: 1z–4z East South West North; 5z White, 6z Green, 7z Red.
/// </summary>
public class ZungJungPublishedExamplesTests
{
    private static readonly ZungJungSettings Settings = ZungJungSettings.Default;

    private static WinningHand Hand(string concealed, string winning, bool selfDrawn = false,
        Meld[]? melds = null, Wind seat = Wind.South) =>
        new(Tile.ParseMany(concealed), melds ?? [], Tile.Parse(winning), selfDrawn, seat);

    private static HandScore Score(WinningHand hand) => ZungJungScorer.Score(hand, Settings);

    private static Dictionary<string, int> Breakdown(HandScore s) =>
        s.Patterns.ToDictionary(p => p.Name, p => p.Value);

    private static Tile T(string s) => Tile.Parse(s);

    // ---- Totals stated in the sources ----

    [Fact]
    public void Small_three_dragons_scores_40_plus_10_plus_10_equals_60() // [P] 3.2.1, [H]
    {
        // White pung exposed, Red pung concealed, Green pair; other sets add nothing.
        var s = Score(Hand("777z66z678p", "8p", melds: [Meld.Pung(T("5z")), Meld.Chow(T("2m"))]));
        Assert.Equal(60, s.Value);
        Assert.Equal(new() { ["Value Honor"] = 20, ["Small Three Dragons"] = 40 }, Breakdown(s));
    }

    [Fact]
    public void Big_three_dragons_scores_130_plus_10_plus_10_plus_10_equals_160() // [P] 3.2.2, [H]
    {
        var s = Score(Hand("777z234m88p", "4m", melds: [Meld.Pung(T("5z")), Meld.Pung(T("6z"))]));
        Assert.Equal(160, s.Value);
        Assert.Equal(new() { ["Value Honor"] = 30, ["Big Three Dragons"] = 130 }, Breakdown(s));
    }

    [Fact]
    public void Four_concealed_triplets_scores_at_least_125_plus_5_plus_30_equals_160() // [R] additive rule
    {
        var s = Score(Hand("222m444p666s888m99s", "8m", selfDrawn: true));
        Assert.Equal(160, s.Value);
        Assert.Equal(new() { ["Four Concealed Triplets"] = 125, ["Concealed Hand"] = 5, ["All Triplets"] = 30 }, Breakdown(s));
    }

    [Fact]
    public void Two_identical_sequences_concealed_all_simples_is_20() // [B] rule 4 example
    {
        var s = Score(Hand("234m234m567p666s55p", "7p"));
        Assert.Equal(20, s.Value);
        Assert.Equal(new() { ["Two Identical Sequences"] = 10, ["Concealed Hand"] = 5, ["No Terminals"] = 5 }, Breakdown(s));
    }

    [Fact]
    public void Two_identical_sequences_and_a_value_honor_is_also_20() // [S]
    {
        var s = Score(Hand("345m345m678p99s", "8p", melds: [Meld.Pung(T("7z"))]));
        Assert.Equal(20, s.Value);
        Assert.Equal(new() { ["Two Identical Sequences"] = 10, ["Value Honor"] = 10 }, Breakdown(s));
    }

    [Fact]
    public void Two_concealed_triplets_with_a_dragon_triplet_is_another_20_point_hand() // [S] "5 + 10 + 5"
    {
        var s = Score(Hand("777z666p345s234m99m", "5s"));
        Assert.Equal(20, s.Value);
        Assert.Equal(new() { ["Concealed Hand"] = 5, ["Value Honor"] = 10, ["Two Concealed Triplets"] = 5 }, Breakdown(s));
    }

    [Fact]
    public void A_single_honor_kong_is_15() // [S] site admin's reply: 10 from 3.1 plus 5 from 4.3.1
    {
        var s = Score(Hand("123m456m789p11s", "1s", melds: [Meld.Kong(T("5z"))]));
        Assert.Equal(15, s.Value);
        Assert.Equal(new() { ["Value Honor"] = 10, ["One Kong"] = 5 }, Breakdown(s));
    }

    [Fact]
    public void All_sequences_alone_won_on_a_discard_earns_the_winner_15() // [W]
    {
        var s = Score(Hand("456p789s234s55z", "5z", melds: [Meld.Chow(T("1m"))]));
        Assert.Equal(5, s.Value);
        var deltas = ZungJungPayout.Calculate(Settings, s.Value!.Value, winner: 0, discarder: 1);
        Assert.Equal(15, deltas[0]);
        Assert.Equal([15, -5, -5, -5], deltas);
    }

    // ---- Payments stated in the sources ----

    [Fact]
    public void Seventy_point_discard_win_others_pay_25_discarder_pays_160() // [R] payoff scheme, [H]
    {
        Assert.Equal([210, -25, -160, -25], ZungJungPayout.Calculate(Settings, 70, winner: 0, discarder: 2));
    }

    [Fact]
    public void Pure_one_suit_dealt_in_others_pay_25_discarder_pays_190() // [B] payoff example
    {
        var s = Score(Hand("123m456m789m123m99m", "9m", melds: []));
        Assert.Contains(s.Patterns, p => p.Name == "Pure One-Suit" && p.Value == 80);

        var deltas = ZungJungPayout.Calculate(Settings, 80, winner: 3, discarder: 0);
        Assert.Equal([-190, -25, -25, 240], deltas);
    }

    // ---- Full example hands on the official pattern page [P], completed with a winning tile ----

    [Fact]
    public void Mixed_lesser_terminals_example() // 111s 123m 789p RRR 99m
    {
        var s = Score(Hand("111s123m789p777z99m", "9m"));
        Assert.Equal(new() { ["Concealed Hand"] = 5, ["Value Honor"] = 10, ["Two Concealed Triplets"] = 5, ["Mixed Lesser Terminals"] = 40 }, Breakdown(s));
        Assert.Equal(60, s.Value);
    }

    [Fact]
    public void Pure_lesser_terminals_example() // 123s 111m 789m 999p 11s
    {
        var s = Score(Hand("123s111m789m999p11s", "3s"));
        Assert.Equal(new() { ["Concealed Hand"] = 5, ["Two Concealed Triplets"] = 5, ["Pure Lesser Terminals"] = 50 }, Breakdown(s));
        Assert.Equal(60, s.Value);
    }

    [Fact]
    public void Mixed_greater_terminals_example() // 999s 111m WWW GGG 11p, self-drawn, seat South
    {
        var s = Score(Hand("999s111m333z666z11p", "1p", selfDrawn: true));
        Assert.Equal(new()
        {
            ["Concealed Hand"] = 5, ["Value Honor"] = 10, ["All Triplets"] = 30,
            ["Four Concealed Triplets"] = 125, ["Mixed Greater Terminals"] = 100,
        }, Breakdown(s));
        Assert.Equal(270, s.Value);
    }

    [Fact]
    public void Pure_greater_terminals_example_is_a_limit_hand() // 111s 999m 111p 999p 99s
    {
        var s = Score(Hand("111s999m111p999p99s", "9s", selfDrawn: true));
        Assert.Equal(400, s.Value);
        Assert.Equal(["Pure Greater Terminals"], s.Patterns.Select(p => p.Name));
    }

    [Fact]
    public void Seven_pairs_example_scores_30_without_concealed_hand() // 22s 66m 11p 77p WhWh WW NN
    {
        // [P]/[H]: irregular hands don't count Concealed Hand. (One wiki table says they imply it;
        // the official pattern page and zungjungmahjong.com both say they don't.)
        var s = Score(Hand("22s66m11p77p55z33z44z", "4z", selfDrawn: true));
        Assert.Equal(30, s.Value);
        Assert.Equal(["Seven Pairs"], s.Patterns.Select(p => p.Name));
    }

    // ---- Partial pattern examples on [P]/[H], completed into hands ----

    [Fact]
    public void Small_three_winds_example() // WWW NNN EE + 234p 678p, seat South
    {
        var s = Score(Hand("333z444z11z234p678p", "8p"));
        Assert.Equal(new() { ["Concealed Hand"] = 5, ["Small Three Winds"] = 30, ["Two Concealed Triplets"] = 5, ["Mixed One-Suit"] = 40 }, Breakdown(s));
        Assert.Equal(80, s.Value);
    }

    [Fact]
    public void Big_three_winds_example() // EEE SSS NNN + 234p 55p, seat West (no seat-wind pung)
    {
        var s = Score(Hand("111z222z444z234p55p", "4p", seat: Wind.West));
        Assert.Equal(new() { ["Concealed Hand"] = 5, ["Big Three Winds"] = 120, ["Three Concealed Triplets"] = 30, ["Mixed One-Suit"] = 40 }, Breakdown(s));
        Assert.Equal(195, s.Value);
    }

    [Fact]
    public void Small_four_winds_example_is_a_limit_hand() // EEE WWW NNN SS + 234m
    {
        var s = Score(Hand("111z333z444z22z234m", "4m"));
        Assert.Equal(320, s.Value);
        Assert.Equal(["Small Four Winds"], s.Patterns.Select(p => p.Name));
    }

    [Fact]
    public void Three_similar_triplets_example() // 444p 444m 444s + 567p 88m
    {
        var s = Score(Hand("444p444m444s567p88m", "7p"));
        Assert.Equal(new() { ["Concealed Hand"] = 5, ["No Terminals"] = 5, ["Three Concealed Triplets"] = 30, ["Three Similar Triplets"] = 120 }, Breakdown(s));
        Assert.Equal(160, s.Value);
    }

    [Fact]
    public void Small_three_similar_triplets_example() // 444p 444m 44s + 123m 789s
    {
        var s = Score(Hand("444p444m44s123m789s", "3m"));
        Assert.Equal(new() { ["Concealed Hand"] = 5, ["Two Concealed Triplets"] = 5, ["Small Three Similar Triplets"] = 30 }, Breakdown(s));
        Assert.Equal(40, s.Value);
    }

    [Fact]
    public void Three_similar_sequences_example() // 345p 345s 345m + exposed 999m pung, pair 88p
    {
        var s = Score(Hand("345p345s345m88p", "8p", melds: [Meld.Pung(T("9m"))]));
        Assert.Equal(new() { ["Three Similar Sequences"] = 35 }, Breakdown(s));
        Assert.Equal(35, s.Value);
    }

    [Fact]
    public void Nine_tile_straight_example() // 123m 456m 789m + exposed 555p, pair 22s
    {
        var s = Score(Hand("123456789m22s", "2s", melds: [Meld.Pung(T("5p"))]));
        Assert.Equal(new() { ["Nine-Tile Straight"] = 40 }, Breakdown(s));
    }

    [Fact]
    public void Identical_sequence_examples() // 345p ×2, ×2 twice with 789m, ×3, ×4
    {
        Assert.Equal(10, Breakdown(Score(Hand("345p345p789s11z", "1z", melds: [Meld.Chow(T("2m"))])))["Two Identical Sequences"]);
        Assert.Equal(60, Breakdown(Score(Hand("345p345p789m789m55s", "5s")))["Two Identical Sequences Twice"]);
        // One 345p chow exposed so the tiles can't also be read as 333p 444p 555p triplets
        // (that reading would win under freedom of count; see the next test).
        var three = Score(Hand("345p345p55s", "5s", melds: [Meld.Chow(T("3p")), Meld.Chow(T("2m"))]));
        Assert.Equal(new() { ["Three Identical Sequences"] = 120, ["All Sequences"] = 5, ["No Terminals"] = 5 }, Breakdown(three));
        var four = Score(Hand("345p345p345p345p55s", "5s"));
        Assert.Equal(480, four.Value);
        Assert.Equal(["Four Identical Sequences"], four.Patterns.Select(p => p.Name));
    }

    [Fact]
    public void Consecutive_triplet_examples() // 444m 555m 666m (+777m)
    {
        // Exposed pungs keep the sequence reading out, so only the triplet patterns apply.
        var three = Score(Hand("666m22s", "2s", melds: [Meld.Pung(T("4m")), Meld.Pung(T("5m")), Meld.Chow(T("7p"))]));
        Assert.Contains(three.Patterns, p => p is { Name: "Three Consecutive Triplets", Value: 100 });

        var four = Score(Hand("22s", "2s", melds: [Meld.Pung(T("4m")), Meld.Pung(T("5m")), Meld.Pung(T("6m")), Meld.Pung(T("7m"))]));
        Assert.Contains(four.Patterns, p => p is { Name: "Four Consecutive Triplets", Value: 200 });
    }

    // ---- Freedom of Count example [F] ----

    // Hand: exposed Red pung, then 77p 7p 888p 99p + 1s 1s, winning on 9p.
    // [F] reads it either as three 789p sequences (Three Identical Sequences 120 + Mixed Lesser
    // Terminals 40 + Red 10 = 170) or as 777p 888p 999p triplets (Three Consecutive Triplets 100 +
    // All Triplets + Red 10 + concealed triplets). [F] was written for v3.0, where All Triplets was 40
    // and Three Concealed Triplets 25; with v3.3's 30 and 30 the triplet reading is 145 on a discard
    // (page: 155) and 170 on a self-draw (page: 175).
    private static WinningHand FreedomOfCount(bool selfDrawn) =>
        Hand("777888999p11s", "9p", selfDrawn, melds: [Meld.Pung(T("7z"))]);

    [Fact]
    public void Freedom_of_count_discard_win_takes_the_sequence_reading_for_170()
    {
        var s = Score(FreedomOfCount(selfDrawn: false));
        Assert.Equal(170, s.Value); // same as [F]
        Assert.Equal(new() { ["Three Identical Sequences"] = 120, ["Mixed Lesser Terminals"] = 40, ["Value Honor"] = 10 }, Breakdown(s));
    }

    [Fact]
    public void Freedom_of_count_self_draw_triplet_reading_with_v33_values()
    {
        var s = Score(FreedomOfCount(selfDrawn: true));
        // Both readings are 170 under v3.3 (page's 175 used v3.0's 40 + 25).
        Assert.Equal(170, s.Value);
    }

    [Fact]
    public void Freedom_of_count_triplet_reading_breakdown_with_v33_values()
    {
        // Force the triplet reading by making 777p exposed, so 789p sequences are impossible.
        // 888p has no terminal, so Mixed Lesser Terminals no longer applies.
        var s = Score(Hand("888999p11s", "9p", selfDrawn: true, melds: [Meld.Pung(T("7z")), Meld.Pung(T("7p"))]));
        Assert.Equal(new()
        {
            ["Three Consecutive Triplets"] = 100, ["All Triplets"] = 30, ["Value Honor"] = 10, ["Two Concealed Triplets"] = 5,
        }, Breakdown(s));
    }

    [Fact]
    public void Three_identical_runs_that_also_read_as_triplets_take_the_better_reading()
    {
        // 345p ×3 is also 333p 444p 555p. Triplets: Three Consecutive Triplets 100 + Three Concealed
        // Triplets 30 + No Terminals 5 = 135, beating sequences: Three Identical Sequences 120 +
        // All Sequences 5 + No Terminals 5 = 130 (freedom of count, [F]).
        var s = Score(Hand("345p345p345p55s", "5s", melds: [Meld.Chow(T("2m"))]));
        Assert.Equal(135, s.Value);
        Assert.Contains("Three Consecutive Triplets", Breakdown(s).Keys);
    }
}
