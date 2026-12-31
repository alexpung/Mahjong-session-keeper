using MahjongSessionKeeper.Domain.Rules.Japanese;
using MahjongSessionKeeper.Domain.Rules.Japanese.Scoring;
using MahjongSessionKeeper.Domain.Rules.ZungJung;
using MahjongSessionKeeper.Domain.Rules.ZungJung.Scoring;
using MahjongSessionKeeper.Domain.Sessions;
using MahjongSessionKeeper.Domain.Tiles;

namespace MahjongSessionKeeper.App.Services;

/// <summary>One line of a score: a pattern or yaku and what it is worth ("40", "2 han").</summary>
public sealed record OutcomeLine(string Name, int Count, string En, string Zh, string Ja);

/// <summary>How a hand scored, ready to show, with the ruleset's own result to record.</summary>
/// <param name="Allowed">False when the hand can't be declared (a Chicken Hand not allowed, no yaku).</param>
/// <param name="Rank">Orders readings: the highest is the one counted.</param>
/// <param name="Short">The value in a few characters, for the list of waits ("40 pt", "7,700").</param>
/// <param name="Deltas">What each seat pays or gets, when allowed.</param>
/// <param name="Result">A <see cref="ScoredHand"/> or a <see cref="ScoredRiichiHand"/>.</param>
/// <param name="Subtitle">Riichi: the han and fu, or the limit.</param>
public sealed record HandOutcome(bool Allowed, long Rank, (string En, string Zh, string Ja) Title, IReadOnlyList<OutcomeLine> Lines,
    string? Note, int[]? Deltas, (string En, string Zh, string Ja) Short, object Result)
{
    public Func<Lang, string>? Subtitle { get; init; }

    /// <summary>Riichi: what <see cref="Deltas"/> are made of.</summary>
    public DeltaParts? Parts { get; init; }

    /// <summary>Riichi with chips: what the hand earns, as counted from its tiles.</summary>
    public HandChips? Chips { get; init; }
}

/// <summary>The ruleset's side of the hand editor: what makes a hand complete and what it scores.</summary>
public abstract class HandScoring
{
    /// <summary>Problems with the hand's shape, other than the winning tile; empty when it can be scored.</summary>
    public abstract IReadOnlyList<string> Problems(IReadOnlyList<Tile> concealed, IReadOnlyList<Meld> melds);

    /// <summary>The tiles that complete a hand one tile short.</summary>
    public abstract IReadOnlyList<Tile> WinningTiles(IReadOnlyList<Tile> concealed, IReadOnlyList<Meld> melds);

    /// <summary>The score with this winning tile, or null when the tiles don't make a winning hand.</summary>
    public abstract HandOutcome? Score(IReadOnlyList<Tile> concealed, IReadOnlyList<Meld> melds, Tile winning);

    /// <summary>Shown when the tiles don't form a winning hand.</summary>
    public abstract string NotAWin { get; }

    protected static IReadOnlyList<string> WithoutWinningTile(IReadOnlyList<string> errors) =>
        [.. errors.Where(e => !e.Contains("winning tile"))];
}

/// <summary>Zung Jung: patterns and points.</summary>
public sealed class ZungJungHandScoring(GameSession session, ZungJungSettings settings, int winner, bool selfDrawn, int? discarder,
    Func<WinBonus> bonuses) : HandScoring
{
    private Wind Seat => session.SeatWind(winner);

    private WinningHand Hand(IReadOnlyList<Tile> concealed, IReadOnlyList<Meld> melds, Tile winning) =>
        new(concealed, melds, winning, selfDrawn, Seat, bonuses());

    public override IReadOnlyList<string> Problems(IReadOnlyList<Tile> concealed, IReadOnlyList<Meld> melds) =>
        WithoutWinningTile(Hand(concealed, melds, concealed.FirstOrDefault()).Validate());

    public override IReadOnlyList<Tile> WinningTiles(IReadOnlyList<Tile> concealed, IReadOnlyList<Meld> melds) =>
        ZungJungScorer.WinningTiles(concealed, melds, selfDrawn, Seat);

    public override HandOutcome? Score(IReadOnlyList<Tile> concealed, IReadOnlyList<Meld> melds, Tile winning)
    {
        var hand = Hand(concealed, melds, winning);
        if (!ZungJungScorer.IsComplete(hand)) return null;
        var score = ZungJungScorer.Score(hand, settings);
        var v = score.Value;
        return new HandOutcome(
            v is not null, v ?? -1,
            v is { } p ? ($"{p} point{(p == 1 ? "" : "s")}", $"{p} 分", $"{p}点") : ("Not a valid win", "不是有效的食糊", "和了として認められません"),
            [.. score.Patterns.Select(x => new OutcomeLine(x.Name, x.Count, $"{x.Value}", $"{x.Value}", $"{x.Value}"))],
            score.Note,
            v is { } value ? settings.Payout(value, winner, selfDrawn ? null : discarder) : null,
            v is { } s ? ($"{s} pt", $"{s} 分", $"{s}点") : ("–", "–", "–"),
            new ScoredHand(hand, score));
    }

    public override string NotAWin =>
        "These tiles don't form a winning hand (4 sets and a pair, Seven Pairs or Thirteen Terminals). Check for missing or wrong tiles, and mark declared melds.";
}

/// <summary>What the scorekeeper tells the riichi scorer besides the tiles.</summary>
public sealed class RiichiContext
{
    public RiichiCall Riichi { get; set; }
    public RiichiBonus Bonuses { get; set; }
    public List<Tile> Dora { get; } = [];
    public List<Tile> Ura { get; } = [];

    /// <summary>
    /// Two indicators the photo shows side by side: after riichi the left is the dora and the right the ura-dora;
    /// without riichi no ura-dora is turned over, so both are dora.
    /// </summary>
    private (Tile Left, Tile Right)? pair;

    /// <summary>Takes the indicators read from a photo in place of any entered before.</summary>
    /// <param name="sideBySide">One dora and one ura-dora, laid side by side: what they are depends on riichi.</param>
    public void SetFromPhoto(IReadOnlyList<Tile> dora, IReadOnlyList<Tile> ura, bool sideBySide)
    {
        Dora.Clear();
        Dora.AddRange(dora);
        Ura.Clear();
        Ura.AddRange(ura);
        pair = sideBySide && dora.Count == 1 && ura.Count == 1 ? (dora[0], ura[0]) : null;
        ArrangePair();
    }

    /// <summary>Puts the photo's pair where riichi, or none, says it belongs, unless the indicators were changed by hand.</summary>
    public void ArrangePair()
    {
        if (pair is not var (left, right)) return;
        if (Riichi == RiichiCall.None && Dora.SequenceEqual([left]) && Ura.SequenceEqual([right]))
        {
            Dora.Add(right);
            Ura.Clear();
        }
        else if (Riichi != RiichiCall.None && Dora.SequenceEqual([left, right]) && Ura.Count == 0)
        {
            Dora.RemoveAt(1);
            Ura.Add(right);
        }
    }
    public int RedFives { get; set; }
    /// <summary>Chips added by hand to those the app counts, or taken off when below zero.</summary>
    public int ExtraChips { get; set; }
    /// <summary>Three players: the Norths set aside.</summary>
    public int NorthDora { get; set; }
    /// <summary>The red fives marked in the hand editor, one per red tile, and whether the winning tile is one.</summary>
    public List<Tile> RedTiles { get; } = [];
    public bool RedWinning { get; set; }

    /// <summary>
    /// The hand to score. Left out of what was entered: renhou where it can't apply (it is offered only when it can, but
    /// melds come later), what is only for a discard on a self-draw, and red fives beyond the fives held.
    /// </summary>
    public RiichiHand Hand(IReadOnlyList<Tile> concealed, IReadOnlyList<Meld> melds, Tile winning, bool selfDrawn, Wind seat, Wind round, JapaneseSettings settings)
    {
        var bonuses = Bonuses;
        if (!settings.Renhou || selfDrawn || melds.Count > 0 || seat == Wind.East) bonuses &= ~RiichiBonus.Renhou;
        if (selfDrawn) bonuses &= ~(RiichiBonus.RiichiDiscard | RiichiBonus.KongDiscard);
        var fives = concealed.Concat(melds.SelectMany(m => m.Tiles)).Count(t => t.IsNumber && t.Rank == 5);
        return new(concealed, melds, winning, selfDrawn, seat, round, Riichi, bonuses,
            [.. Dora], Riichi == RiichiCall.None ? [] : [.. Ura], Math.Min(RedFives, fives),
            settings.ThreePlayers, settings.ThreePlayers ? NorthDora : 0);
    }
}

/// <summary>Riichi: yaku, han and fu, and the payments with honba and riichi sticks.</summary>
/// <param name="payments">What each seat pays or gets for a value and riichi, when the hand isn't the only win on its discard.</param>
public sealed class RiichiHandScoring(GameSession session, JapaneseSettings settings, int winner, int? discarder, RiichiContext context,
    Func<RiichiValue, bool?, DeltaParts>? payments = null) : HandScoring
{
    private bool SelfDrawn => discarder is null;

    public RiichiHand Hand(IReadOnlyList<Tile> concealed, IReadOnlyList<Meld> melds, Tile winning) =>
        context.Hand(concealed, melds, winning, SelfDrawn, session.SeatWind(winner), session.Position.RoundWind, settings);

    public override IReadOnlyList<string> Problems(IReadOnlyList<Tile> concealed, IReadOnlyList<Meld> melds) =>
        WithoutWinningTile(Hand(concealed, melds, concealed.FirstOrDefault()).Validate());

    public override IReadOnlyList<Tile> WinningTiles(IReadOnlyList<Tile> concealed, IReadOnlyList<Meld> melds) =>
        RiichiScorer.WinningTiles(concealed, melds, settings.ThreePlayers);

    public override HandOutcome? Score(IReadOnlyList<Tile> concealed, IReadOnlyList<Meld> melds, Tile winning)
    {
        var hand = Hand(concealed, melds, winning);
        if (hand.Validate().Count > 0 || !RiichiScorer.IsComplete(hand)) return null;
        var score = RiichiScorer.Score(hand, settings);
        var position = session.Position;
        var riichi = session.PendingRiichi.ToArray();
        riichi[winner] = context.Riichi != RiichiCall.None;
        var parts = score.IsValid
            ? payments?.Invoke(score.Value, riichi[winner]) ?? DeltaParts.OfWin(score.BasePoints, winner, discarder, position, riichi, settings)
            : null;
        var points = score.IsValid ? RiichiPoints.HandPayments(score.BasePoints, winner, discarder, position.Dealer, settings)[winner] : 0;
        return new HandOutcome(
            score.IsValid, score.IsValid ? score.BasePoints * 100L + score.Value.Han : -1,
            score.IsValid ? ($"{points:N0} points", $"{points:N0} 點", $"{points:N0}点") : ("No yaku", "無役", "役なし"),
            Lines(score), score.Note, parts?.Total,
            score.IsValid ? ($"{points:N0}", $"{points:N0}", $"{points:N0}") : ("–", "–", "–"),
            new ScoredRiichiHand(hand, score))
        {
            Parts = parts,
            Chips = settings.Chips is null || !score.IsValid ? null : HandChips.Of(new(hand, score), settings),
            Subtitle = score.IsValid ? L => RiichiText.HanFu(L, score.Value, settings) : null,
        };
    }

    /// <summary>The yaku and dora of a score, each with its worth.</summary>
    public static IReadOnlyList<OutcomeLine> Lines(RiichiScore score) =>
    [
        .. score.Yaku.Select(y => y.Number switch
        {
            RiichiScore.YakumanKind => new OutcomeLine(y.Name, 1, y.Value == 1 ? "Yakuman" : "Double yakuman", y.Value == 1 ? "役滿" : "雙倍役滿", y.Value == 1 ? "役満" : "ダブル役満"),
            _ => new OutcomeLine(y.Name, y.Number == RiichiScore.DoraKind ? y.Count : 1, $"{y.Value} han", $"{y.Value}番", $"{y.Value}翻"),
        }),
    ];

    public const string NotAWinText =
        "These tiles don't form a winning hand (4 sets and a pair, Seven Pairs or Thirteen Orphans). Check for missing or wrong tiles, and mark declared melds.";

    public override string NotAWin => NotAWinText;
}

/// <summary>A riichi hand on its own, scored both for a non-dealer and for the dealer, whose seat wind is East.</summary>
/// <param name="NonDealer">Null when it has no yaku in that seat.</param>
/// <param name="Dealer">Null when it has no yaku in that seat.</param>
public sealed record BothSeats(RiichiScore? NonDealer, RiichiScore? Dealer);

/// <summary>Riichi without a session: one hand, for the single hand page.</summary>
/// <param name="seatWind">The winner's wind when they aren't the dealer.</param>
public sealed class SingleHandScoring(JapaneseSettings settings, bool selfDrawn, Wind roundWind, Wind seatWind, RiichiContext context) : HandScoring
{
    public override IReadOnlyList<string> Problems(IReadOnlyList<Tile> concealed, IReadOnlyList<Meld> melds) =>
        WithoutWinningTile(Hand(concealed, melds, concealed.FirstOrDefault(), seatWind).Validate());

    private RiichiHand Hand(IReadOnlyList<Tile> concealed, IReadOnlyList<Meld> melds, Tile winning, Wind seat) =>
        context.Hand(concealed, melds, winning, selfDrawn, seat, roundWind, settings);

    public override IReadOnlyList<Tile> WinningTiles(IReadOnlyList<Tile> concealed, IReadOnlyList<Meld> melds) =>
        RiichiScorer.WinningTiles(concealed, melds, settings.ThreePlayers);

    public override HandOutcome? Score(IReadOnlyList<Tile> concealed, IReadOnlyList<Meld> melds, Tile winning)
    {
        var hand = Hand(concealed, melds, winning, seatWind);
        if (hand.Validate().Count > 0 || !RiichiScorer.IsComplete(hand)) return null;
        var others = RiichiScorer.Score(hand, settings);
        var dealers = RiichiScorer.Score(Hand(concealed, melds, winning, Wind.East), settings);
        var both = new BothSeats(others.IsValid ? others : null, dealers.IsValid ? dealers : null);
        var worth = $"{Points(both.NonDealer, false)} / {Points(both.Dealer, true)}";
        return new HandOutcome(others.IsValid || dealers.IsValid, Rank(both.NonDealer) + Rank(both.Dealer), ("", "", ""), [], others.Note, null,
            (worth, worth, worth), both);
    }

    private string Points(RiichiScore? score, bool dealer) =>
        score is null ? "–" : HandWorth.Of(score.BasePoints, dealer, selfDrawn, settings).Points.ToString("N0");

    private static long Rank(RiichiScore? score) => score is null ? -1 : score.BasePoints * 100L + score.Value.Han;

    public override string NotAWin => RiichiHandScoring.NotAWinText;
}
