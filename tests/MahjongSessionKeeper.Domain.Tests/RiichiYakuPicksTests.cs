using MahjongSessionKeeper.Domain.Rules.Japanese;
using MahjongSessionKeeper.Domain.Rules.Japanese.Scoring;
using MahjongSessionKeeper.Domain.Rules.ZungJung.Scoring;
using MahjongSessionKeeper.Domain.Sessions;
using MahjongSessionKeeper.Domain.Tiles;

namespace MahjongSessionKeeper.Domain.Tests;

public class RiichiYakuPicksTests
{
    private static readonly JapaneseSettings Rules = JapaneseSettings.Default;

    [Theory]
    // The usual table: 3 han 40 fu, a mangan, a yakuman.
    [InlineData(3, 40, 0, false, false, 5200, null, null)]
    [InlineData(3, 40, 0, true, false, 7700, null, null)]
    [InlineData(3, 40, 0, false, true, 5200, 2600, 1300)]
    [InlineData(3, 40, 0, true, true, 7800, null, 2600)]
    [InlineData(5, 30, 0, false, true, 8000, 4000, 2000)]
    [InlineData(5, 30, 0, true, true, 12000, null, 4000)]
    [InlineData(0, 0, 1, true, false, 48000, null, null)]
    public void A_hand_is_worth_what_the_table_says(int han, int fu, int yakuman, bool dealer, bool selfDrawn, int points, int? fromDealer, int? fromEach) =>
        Assert.Equal(new HandWorth(points, fromDealer, fromEach),
            HandWorth.Of(RiichiPoints.BasePoints(new RiichiValue(han, fu, yakuman), Rules), dealer, selfDrawn, Rules));

    [Fact]
    public void Three_players_with_tsumo_loss_get_less_on_a_tsumo()
    {
        var three = JapaneseSettings.DefaultFor(RiichiTable.ThreeTsumoLoss);
        Assert.Equal(new HandWorth(6000, 4000, 2000), HandWorth.Of(2000, dealer: false, selfDrawn: true, three));
        Assert.Equal(new HandWorth(8000, null, 4000), HandWorth.Of(2000, dealer: true, selfDrawn: true, three));
        Assert.Equal(new HandWorth(8000, null, null), HandWorth.Of(2000, dealer: false, selfDrawn: false, three));
    }

    [Fact]
    public void Picks_score_like_the_hand()
    {
        var picks = RiichiYakuPicks.Toggle([], RiichiYaku.Pinfu, Rules);
        picks = RiichiYakuPicks.Toggle(picks, RiichiYaku.Ippatsu, Rules);
        Assert.Contains(RiichiYaku.Riichi, picks);
        var score = RiichiYakuPicks.Score(picks, selfDrawn: true, open: false, dora: 1, fu: 40, Rules);
        Assert.Equal(["Riichi", "Ippatsu", "Menzen Tsumo", "Pinfu", "Dora"], score.Yaku.Select(y => y.Name));
        Assert.Equal(new RiichiValue(5, 20), score.Value);
        // Riichi gone, so is ippatsu.
        Assert.Equal([RiichiYaku.Pinfu], RiichiYakuPicks.Toggle(picks, RiichiYaku.Riichi, Rules));
    }

    [Fact]
    public void Dora_alone_are_no_win() =>
        Assert.False(RiichiYakuPicks.Score([], selfDrawn: false, open: true, dora: 3, fu: 30, Rules).IsValid);

    [Fact]
    public void A_pick_takes_the_place_of_what_it_cannot_go_with()
    {
        Assert.Equal([RiichiYaku.Chinitsu], RiichiYakuPicks.Toggle([RiichiYaku.Honitsu], RiichiYaku.Chinitsu, Rules));
        Assert.Equal([RiichiYaku.Daisangen], RiichiYakuPicks.Toggle([RiichiYaku.Toitoi, RiichiYaku.RedDragon], RiichiYaku.Daisangen, Rules));
    }

    [Fact]
    public void Tenhou_is_the_dealers_and_chiihou_the_others()
    {
        var dealers = RiichiYakuPicks.Choices(selfDrawn: true, open: false, dealer: true, Rules);
        var others = RiichiYakuPicks.Choices(selfDrawn: true, open: false, dealer: false, Rules);
        Assert.Equal([RiichiYaku.Tenhou], dealers.Except(others));
        Assert.Equal([RiichiYaku.Chiihou], others.Except(dealers));
    }

    /// <summary>
    /// Random winning hands, scored from their tiles: every pair of yaku the scorer finds together must be allowed
    /// together here, and picking them with the hand's fu must give the same value.
    /// </summary>
    [Fact]
    public void Yaku_found_together_in_real_hands_can_be_picked_together()
    {
        var random = new Random(20261231);
        var rules = Rules with { StackYakuman = true };
        var together = new HashSet<(string, string)>();
        for (var n = 0; n < 60_000; n++)
        {
            if (RandomHand(random) is not { } hand) continue;
            var score = RiichiScorer.Score(hand, rules);
            if (!score.IsValid) continue;
            var found = score.Yaku.Where(y => y.Number != RiichiScore.DoraKind).Select(y => RiichiYaku.All.First(i => i.Name == y.Name)).ToList();
            foreach (var a in found)
                foreach (var b in found)
                {
                    together.Add((a.Name, b.Name));
                    Assert.True(RiichiYakuPicks.Compatible(a, b), $"{a.Name} + {b.Name}: {string.Join(" ", hand.AllTiles)}");
                }

            var choices = RiichiYakuPicks.Choices(hand.SelfDrawn, !hand.IsClosed, hand.IsDealer, rules);
            IReadOnlyList<YakuInfo> picks = [];
            foreach (var y in found.Where(y => y != RiichiYaku.MenzenTsumo))
            {
                Assert.Contains(y, choices);
                if (!picks.Contains(y)) picks = RiichiYakuPicks.Toggle(picks, y, rules);
            }
            var picked = RiichiYakuPicks.Score(picks, hand.SelfDrawn, !hand.IsClosed, 0, score.Value.Fu, rules);
            Assert.Equal(score.Value, picked.Value);
            Assert.Equal(score.BasePoints, picked.BasePoints);
        }
        // The hands were varied enough to say something.
        Assert.True(together.Count > 250, $"{together.Count} pairs seen");
    }

    /// <summary>A complete hand leaning towards few kinds of tiles, so that the rarer yaku turn up.</summary>
    private static RiichiHand? RandomHand(Random random)
    {
        var pool = random.Next(5) switch
        {
            0 => Tile.All.Where(t => t.IsTerminalOrHonor || t.Rank is 2 or 3 or 7 or 8).ToList(),
            1 => Tile.All.Where(t => t.IsHonor || t.Suit == Suit.Dots).ToList(),
            2 => Tile.All.Where(t => t.Suit == Suit.Bamboo).ToList(),
            3 => Tile.All.Where(t => t.IsTerminalOrHonor).ToList(),
            _ => Tile.All.ToList(),
        };
        Tile Pick() => pool[random.Next(pool.Count)];
        var riichi = random.Next(3) == 0;
        var selfDrawn = random.Next(2) == 0;
        var concealed = new List<Tile>();
        var melds = new List<Meld>();
        if (random.Next(12) == 0)
        {
            var pairs = pool.OrderBy(_ => random.Next()).Take(7).ToList();
            concealed = [.. pairs, .. pairs];
        }
        else
        {
            var tripletsOnly = random.Next(4) == 0;
            var starts = new List<Tile>();
            for (var i = 0; i < 4; i++)
            {
                var t = starts.Count > 0 && random.Next(3) == 0 ? starts[random.Next(starts.Count)] : Pick();
                // The same number in another suit, for the three-colour yaku.
                if (t.IsNumber && pool.Count == Tile.KindCount && random.Next(3) == 0) t = Tile.Number((Suit)((int)Suit.Characters + random.Next(3)), t.Rank);
                starts.Add(t);
                var run = !tripletsOnly && t.IsNumber && t.Rank <= 7 && random.Next(4) != 0;
                var declared = !riichi && random.Next(4) == 0;
                if (run && declared) melds.Add(Meld.Chow(t));
                else if (run) concealed.AddRange([t, new Tile(t.Index + 1), new Tile(t.Index + 2)]);
                else if (random.Next(6) == 0) melds.Add(Meld.Kong(t) with { Concealed = !declared });
                else if (declared) melds.Add(Meld.Pung(t));
                else concealed.AddRange([t, t, t]);
            }
            var pair = Pick();
            concealed.AddRange([pair, pair]);
        }
        var hand = new RiichiHand(concealed, melds, concealed[random.Next(concealed.Count)], selfDrawn, (Wind)random.Next(4), (Wind)random.Next(2),
            riichi ? RiichiCall.Riichi : RiichiCall.None, riichi && random.Next(3) == 0 && melds.Count == 0 ? RiichiBonus.Ippatsu : random.Next(6) == 0 ? RiichiBonus.LastTile : RiichiBonus.None);
        return RiichiScorer.IsComplete(hand) ? hand : null;
    }
}
