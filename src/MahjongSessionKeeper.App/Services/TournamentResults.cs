using System.Globalization;
using MahjongSessionKeeper.Domain.Rules;
using MahjongSessionKeeper.Domain.Sessions;
using MahjongSessionKeeper.Domain.Tournaments;

namespace MahjongSessionKeeper.App.Services;

/// <summary>A tournament's results as a spreadsheet, for the organizer to keep or send round: the ranking, every table of every round, and the penalties.</summary>
public static class TournamentResults
{
    /// <summary>"Winter Open - results.xlsx", without what file names can't hold.</summary>
    public static string FileName(Lang L, Tournament t)
    {
        var name = string.Concat(t.Name.Select(c => char.IsControl(c) || "\\/:*?\"<>|".Contains(c) ? ' ' : c)).Trim(' ', '.');
        return $"{(name.Length > 0 ? name + " - " : "")}{L.T("results", "賽果", "結果")}.xlsx";
    }

    public static byte[] File(Lang L, Tournament t) => Spreadsheet.Write(Sheets(L, t));

    public static IReadOnlyList<Sheet> Sheets(Lang L, Tournament t) => [Ranking(L, t), Tables(L, t), Penalties(L, t)];

    private static Sheet Ranking(Lang L, Tournament t)
    {
        var finished = Finished(t).ToList();
        var carried = t.CarriedOver;
        var placePoints = t.Rules.PlacePoints is not null;

        List<Cell> heads = [Cell.NumberHeading("#"), Cell.Heading(L.T("Player", "玩家", "プレイヤー"))];
        foreach (var r in finished)
        {
            heads.Add(Cell.NumberHeading(Round(L, r)));
            if (carried.FirstOrDefault(c => c.AfterRound == r.Number) is { AfterRound: > 0 } carry)
                heads.Add(Cell.NumberHeading(L.T($"Carried over ({carry.Percent}%)", $"保留分數（{carry.Percent}%）", $"持ち越し（{carry.Percent}%）")));
        }
        if (placePoints) heads.Add(Cell.NumberHeading(L.T("Score", "得分", "得点")));
        heads.Add(Cell.NumberHeading(placePoints ? L.T("Points", "名次分", "順位点") : L.T("Total", "總分", "合計")));
        heads.Add(Cell.NumberHeading(L.T("First places", "第一名次數", "1位の回数")));
        heads.Add(Cell.Heading(L.T("Note", "備註", "備考")));

        List<IReadOnlyList<Cell>> rows = [.. Title(t), heads];
        foreach (var row in t.Standings())
        {
            List<Cell> cells = [row.Disqualified ? "–" : row.Rank, t.NameOf(row.Player)];
            var kept = 0;
            foreach (var (r, points) in finished.Zip(row.Points))
            {
                cells.Add(Points(t, points));
                if (carried.Any(c => c.AfterRound == r.Number)) cells.Add(Points(t, row.Carried![kept++]));
            }
            if (placePoints) cells.Add(Score(t, row.Score));
            cells.Add(Points(t, row.Total));
            cells.Add(row.Firsts);
            cells.Add(row.Disqualified ? L.T("Disqualified", "已取消資格", "失格")
                : row.Withdrawn ? L.T("left", "已退出", "棄権")
                : row.OutAfter is { } round ? L.T($"out after round {round}", $"第 {round} 輪出局", $"{round}回戦で敗退") : null);
            rows.Add(cells);
        }
        return new(L.T("Standings", "排名", "順位表"), rows, 3);
    }

    /// <summary>A row for each player at each table, and for those who sat out or were replaced.</summary>
    private static Sheet Tables(Lang L, Tournament t)
    {
        var placePoints = t.Rules.PlacePoints is not null;
        List<Cell> heads =
        [
            Cell.Heading(L.T("Round", "輪次", "回戦")), Cell.NumberHeading(L.T("Table", "牌桌", "卓")), Cell.Heading(L.T("Seat", "座位", "席")), Cell.Heading(L.T("Player", "玩家", "プレイヤー")),
            Cell.NumberHeading(L.T("Table score", "牌桌分數", "卓の得点")), Cell.NumberHeading(L.T("Place", "名次", "着順")),
        ];
        if (placePoints) heads.Add(Cell.NumberHeading(L.T("Score", "得分", "得点")));
        heads.Add(Cell.NumberHeading(placePoints ? L.T("Points", "名次分", "順位点") : L.T("Result", "成績", "成績")));
        heads.Add(Cell.Heading(L.T("Note", "備註", "備考")));

        List<IReadOnlyList<Cell>> rows = [.. Title(t), heads];
        foreach (var r in Finished(t))
        {
            foreach (var table in r.Tables)
            {
                if (table.Result is not { } result) continue;
                for (var seat = 0; seat < table.Seats.Count; seat++)
                {
                    var player = table.Seats[seat];
                    var replaced = r.Absences.FirstOrDefault(a => a.Substitute == player);
                    Add(r, table.Number, L.WindName((Wind)seat), player, Cell.Of(result.Scores[seat], CellStyle.Whole),
                        result.Played ? t.PlaceOf(result, seat) : (string?)null, result.Points[seat], t.PointsOf(result, seat),
                        replaced is not null ? L.T($"replaced {t.NameOf(replaced.Player)}", $"替補 {t.NameOf(replaced.Player)}", $"{t.NameOf(replaced.Player)}の代打ち")
                            : t.Player(player) is { Substitute: true } ? L.T("replacement player", "替補玩家", "代打ち")
                            : result.Played ? null : L.T("not played", "未進行", "対局なし"));
                }
                // Those replaced keep only their penalties.
                foreach (var a in r.Absences.Where(a => a.Substitute is { } s && table.Seats.Contains(s)))
                {
                    var penalty = t.PenaltyOf(r, a);
                    Add(r, table.Number, null, a.Player, default, default, penalty, placePoints ? 0 : penalty, L.T("was replaced", "由替補代打", "代打ちと交代"));
                }
            }
            foreach (var player in r.Byes) Add(r, null, null, player, default, default, null, null, L.T("sat out", "輪空", "お休み"));
        }
        return new(L.T("Tables", "牌桌", "卓"), rows, 3);

        void Add(TournamentRound r, int? table, string? seat, int player, Cell scored, Cell place, int? score, int? points, string? note)
        {
            List<Cell> cells = [Round(L, r), table is { } number ? number : default(Cell), seat, t.NameOf(player), scored, place];
            if (placePoints) cells.Add(Score(t, score));
            cells.Add(Points(t, points));
            cells.Add(note);
            rows.Add(cells);
        }
    }

    /// <summary>The organizer's penalty record. A sheet of its own, last, so that it is easy to take out before the file is sent round.</summary>
    private static Sheet Penalties(Lang L, Tournament t)
    {
        List<Cell> heads =
        [
            Cell.Heading(L.T("Round", "輪次", "回戦")), Cell.NumberHeading(L.T("Table", "牌桌", "卓")), Cell.Heading(L.T("Hand", "局", "局")),
            Cell.Heading(L.T("Player", "玩家", "プレイヤー")), Cell.Heading(L.T("Penalty", "罰則", "罰則")), Cell.NumberHeading(L.T("Points", "分數", "点数")),
            Cell.Heading(L.T("Reason", "原因", "理由")), Cell.Heading(L.T("Time", "時間", "時刻")),
        ];
        List<IReadOnlyList<Cell>> rows = [.. Title(t), heads];
        // The tournament is over, so no table is being played.
        foreach (var e in t.PenaltyRecord([]))
        {
            rows.Add(
            [
                Round(L, t.Rounds[e.Round - 1]), e.Table, e.Hand is { } hand ? L.Round(hand) : null, t.NameOf(e.Player), Kind(L, e.Kind),
                Cell.Of(e.Points == 0 ? null : -e.Points, CellStyle.Whole), AdjustmentText.Why(L, e),
                e.At?.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
            ]);
        }
        if (rows.Count == 3) rows.Add([L.T("No penalties", "沒有罰則", "罰則なし")]);
        return new(L.T("Penalties", "罰則", "罰則"), rows, 3);
    }

    private static string Kind(Lang L, PenaltyKind kind) => kind switch
    {
        PenaltyKind.DeadHand => L.T("Dead hand", "放棄和牌", "アガリ放棄"),
        PenaltyKind.Warning => L.T("Warning", "警告", "警告"),
        PenaltyKind.Pool => L.T("Into the pool", "放到供託", "供託"),
        PenaltyKind.Replaced => L.T("For being replaced", "被替補", "交代"),
        _ => L.T("Off the result", "從結果扣除", "結果から減点"),
    };

    private static IEnumerable<TournamentRound> Finished(Tournament t) => t.Rounds.Where(r => r.State == RoundState.Finished);

    /// <summary>Its name, and the days it was played.</summary>
    private static IEnumerable<IReadOnlyList<Cell>> Title(Tournament t)
    {
        yield return [Cell.Heading(t.Name)];
        var first = t.Rounds.Select(r => r.StartedAt).FirstOrDefault(at => at is not null);
        var last = t.Rounds.Select(r => r.FinishedAt).LastOrDefault(at => at is not null);
        string?[] days = [.. new[] { first, last }.Select(at => at?.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).Where(d => d is not null).Distinct()];
        yield return [string.Join(" – ", days)];
    }

    private static string Round(Lang L, TournamentRound r) => r.Final ? L.T("Final", "決賽", "決勝") : L.T($"Round {r.Number}", $"第 {r.Number} 輪", $"{r.Number}回戦");

    /// <summary>As <see cref="TournamentText.Points"/>, from tenths.</summary>
    private static Cell Points(Tournament t, int? tenths) => t.Rules.PlacePoints is not null ? Cell.Of(tenths / 10m, CellStyle.Number) : Score(t, tenths);

    private static Cell Score(Tournament t, int? tenths) =>
        Cell.Of(tenths / 10m, t.Rules.Game.Ruleset == RulesetKind.Japanese ? CellStyle.SignedTenths : CellStyle.SignedWhole);
}
