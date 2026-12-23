using MahjongSessionKeeper.Domain.Rules.Japanese;
using MahjongSessionKeeper.Domain.Sessions;

namespace MahjongSessionKeeper.Domain.Tournaments;

/// <summary>When the big screen shows off the biggest hands.</summary>
public sealed record HandShowcase
{
    public const int Most = 5;

    /// <summary>Between rounds: the big hands of the round just finished.</summary>
    public bool DuringBreaks { get; init; } = true;

    /// <summary>While a round is played: its big hands so far, in turn with the tables.</summary>
    public bool DuringRounds { get; init; }

    /// <summary>How many of the tournament's biggest hands to show once it is over; 0 for none.</summary>
    public int AtEnd { get; init; } = 3;

    /// <summary>The big screen calls out the yaku and the limit of each hand (riichi). Off unless chosen: a hall is loud enough.</summary>
    public bool Voice { get; init; }
}

/// <summary>A winning hand worth showing, at one table.</summary>
/// <param name="Hand">Its place in the table's hands.</param>
/// <param name="Points">What the hand paid, without honba or sticks.</param>
/// <param name="Size">What it is ranked by: see <see cref="BigHands.Of"/>.</param>
/// <param name="Big">Big enough to show during the tournament.</param>
/// <param name="Former">The player who won it, when someone else has taken their seat since.</param>
public sealed record TableHand(int Hand, int Seat, int Points, int Size, bool Big, int? Former = null);

/// <summary>One of the biggest hands: everything there is to see of it is in the table's own record, under <see cref="Code"/>.</summary>
public sealed record BigHand(int Round, int Table, string Code, int Hand, int Player, int Points);

public static class BigHands
{
    /// <summary>Zung Jung hands worth showing during the tournament, in points.</summary>
    private const int BigZungJungHand = 80;

    /// <summary>Riichi hands worth showing during the tournament: haneman, in basic points.</summary>
    private const int BigRiichiHand = 3000;

    /// <summary>
    /// A table's biggest hands, largest first. Riichi hands rank by their limit and then by han, so that a dealer's
    /// haneman doesn't pass a baiman just because dealers are paid more; those from haneman up are big.
    /// </summary>
    public static IReadOnlyList<TableHand> Of(GameSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        var hands = new List<TableHand>();
        for (var i = 0; i < session.Hands.Count; i++)
        {
            if (session.Hands[i] is not WinRecord win) continue;
            var (size, big) = (win.HandValue, win.HandValue >= BigZungJungHand);
            if (session.Settings is JapaneseSettings rules)
            {
                var basic = win.HanFu is { } value ? RiichiPoints.BasePoints(value, rules) : win.HandValue / 4;
                size = basic * 100 + Math.Min(win.HanFu?.Han ?? 0, 99);
                big = basic >= BigRiichiHand;
            }
            hands.Add(new(i, win.Winner, win.HandValue, size, big, session.FormerAt(win.Winner, i)?.Id));
        }
        return [.. hands.OrderByDescending(h => h.Size).ThenByDescending(h => h.Points).Take(HandShowcase.Most)];
    }
}

public sealed partial record Tournament
{
    /// <summary>Changes what the big screen shows off, at any point.</summary>
    public Tournament ChangeShowcase(HandShowcase? showcase)
    {
        if (showcase is null) throw new InvalidOperationException("A tournament setting is out of range.");
        return this with { Rules = Checked(Rules with { Showcase = showcase }) };
    }

    /// <summary>The hands to show off now, biggest first, as the organizer chose; empty when none are due.</summary>
    /// <param name="live">The biggest hands so far at a table of the round being played, by its session.</param>
    public IReadOnlyList<BigHand> HandsToShow(Func<TournamentTable, IReadOnlyList<TableHand>> live)
    {
        ArgumentNullException.ThrowIfNull(live);
        var show = Rules.Showcase;
        if (IsOver) return Biggest(Rounds, t => t.Result?.BigHands ?? [], show.AtEnd);
        return Current switch
        {
            { State: RoundState.Finished } done when show.DuringBreaks => Biggest([done], t => [.. (t.Result?.BigHands ?? []).Where(h => h.Big)], HandShowcase.Most),
            { State: RoundState.Playing } playing when show.DuringRounds => Biggest([playing], t => [.. live(t).Where(h => h.Big)], HandShowcase.Most),
            _ => [],
        };
    }

    private static IReadOnlyList<BigHand> Biggest(IEnumerable<TournamentRound> rounds, Func<TournamentTable, IReadOnlyList<TableHand>> of, int count) =>
    [
        .. rounds.SelectMany(r => r.Tables.SelectMany(t => of(t).Select(h => (Hand: h, Shown: new BigHand(r.Number, t.Number, t.Code, h.Hand, h.Former ?? t.Seats[h.Seat], h.Points)))))
            .OrderByDescending(x => x.Hand.Size).ThenByDescending(x => x.Hand.Points).Take(count).Select(x => x.Shown),
    ];
}
