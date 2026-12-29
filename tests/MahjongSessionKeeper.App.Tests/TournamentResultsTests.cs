using System.IO.Compression;
using System.Xml.Linq;
using MahjongSessionKeeper.App.Services;
using MahjongSessionKeeper.Domain.Rules;
using MahjongSessionKeeper.Domain.Rules.Japanese;
using MahjongSessionKeeper.Domain.Sessions;
using MahjongSessionKeeper.Domain.Tournaments;

namespace MahjongSessionKeeper.App.Tests;

/// <summary>The spreadsheet of a tournament's results says what its standings and tables say.</summary>
public class TournamentResultsTests
{
    private static readonly Lang English = new(null!);
    private static readonly DateTimeOffset T0 = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);
    private static readonly XNamespace X = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private int codes;

    private string Code() => $"CODE{++codes:0000}";

    private static readonly TournamentRules Riichi = new() { Game = SettingsSnapshot.From(JapaneseSettings.Default), Format = TournamentFormat.RoundRobin, Rounds = 2 };

    private Tournament Make(TournamentRules rules, params string[] names) =>
        Tournament.Create("Winter: Open", rules, EntryMode.NameList, new Random(1)).AddPlayers(names, Code);

    private Tournament Play(Tournament t, bool finish = true)
    {
        t = t.PairNextRound(new Random(1), Code).StartRound(T0);
        return finish ? Finish(t) : t;
    }

    private static Tournament Finish(Tournament t) =>
        t.FinishRound(t.Current!.Tables.ToDictionary(x => x.Number, _ => new TableResult([40000, 30000, 20000, 10000], [523, 100, -200, -423], [1, 2, 3, 4])), T0.AddHours(1));

    private static IReadOnlyList<IReadOnlyList<Cell>> Rows(Tournament t, int sheet) => Rows(t, sheet, []);

    private static IReadOnlyList<IReadOnlyList<Cell>> Rows(Tournament t, int sheet, IReadOnlyList<LiveTable> live) => TournamentResults.Sheets(English, t, live, T0)[sheet].Rows;

    private static string[] Heads(Tournament t, int sheet) => [.. Rows(t, sheet)[2].Select(c => c.Text!)];

    [Fact]
    public void The_standings_come_with_the_points_of_every_round()
    {
        var t = Play(Play(Make(Riichi, "Ann", "Ben", "Cai", "Dee", "Eve")));
        Assert.True(t.IsOver);
        Assert.Equal(["#", "Player", "Round 1", "Round 2", "Total", "First places", "Note"], Heads(t, 0));
        var standings = t.Standings();
        foreach (var (row, cells) in standings.Zip(Rows(t, 0).Skip(3)))
        {
            Assert.Equal(row.Rank, cells[0].Number);
            Assert.Equal(t.NameOf(row.Player), cells[1].Text);
            Assert.Equal(row.Points.Select(p => p / 10m), cells.Skip(2).Take(2).Select(c => c.Number));
            Assert.Equal(row.Total / 10m, cells[4].Number);
            Assert.Equal(row.Firsts, cells[5].Number);
        }
        Assert.Equal(standings.Count + 3, Rows(t, 0).Count);
    }

    [Fact]
    public void Every_table_is_listed_with_those_who_sat_out()
    {
        var t = Play(Play(Make(Riichi, "Ann", "Ben", "Cai", "Dee", "Eve")));
        var rows = Rows(t, 1).Skip(3).ToList();
        Assert.Equal(10, rows.Count);
        var first = t.Rounds[0].Tables[0];
        Assert.Equal(first.Seats.Select(t.NameOf).Append(t.NameOf(t.Rounds[0].Byes[0])), rows.Take(5).Select(r => r[3].Text));
        Assert.Equal(["East", "South", "West", "North", null], rows.Take(5).Select(r => r[2].Text));
        Assert.Equal([40000, 30000, 20000, 10000, null], rows.Take(5).Select(r => r[4].Number));
        Assert.Equal([1, 2, 3, 4, null], rows.Take(5).Select(r => r[5].Number));
        Assert.Equal([52.3m, 10, -20, -42.3m, null], rows.Take(5).Select(r => r[6].Number));
        Assert.Equal("sat out", rows[4][7].Text);
    }

    [Fact]
    public void Place_points_and_carry_overs_have_columns_of_their_own()
    {
        var rules = Riichi with { PlacePoints = [40, 20, 10, 0], Schedule = new() { CarryOvers = [new(50, 1)] } };
        var t = Play(Play(Make(rules, "Ann", "Ben", "Cai", "Dee")));
        Assert.Equal(["#", "Player", "Round 1", "Carried over (50%)", "Round 2", "Score", "Points", "First places", "Note"], Heads(t, 0));
        foreach (var (row, cells) in t.Standings().Zip(Rows(t, 0).Skip(3)))
        {
            Assert.Equal(row.Carried![0] / 10m, cells[3].Number);
            Assert.Equal(row.Score / 10m, cells[5].Number);
            Assert.Equal(cells[6].Number, cells[3].Number + cells[4].Number);
        }
        Assert.Equal([52.3m, 4m], Rows(t, 1)[3].Skip(6).Take(2).Select(c => c.Number));
    }

    [Fact]
    public void A_replaced_player_keeps_only_the_penalty()
    {
        var t = Make(Riichi with { Rounds = 1 }, "Ann", "Ben", "Cai", "Dee").AddSubstitutes(["Sub"], Code);
        t = Play(t, finish: false);
        var gone = t.Current!.Tables[0].Seats[1];
        t = Finish(t.Replace(gone, t.Players.Single(p => p.Substitute).Id, 2000, disqualify: true));
        var rows = Rows(t, 1).Skip(3).ToList();
        Assert.Equal((string?[])["Sub", $"replaced {t.NameOf(gone)}"], (IEnumerable<string?>)[rows[1][3].Text, rows[1][7].Text]);
        var own = rows[4];
        Assert.Equal((string?[])[t.NameOf(gone), "was replaced"], (IEnumerable<string?>)[own[3].Text, own[7].Text]);
        var standing = t.Standings().Single(r => r.Player == gone);
        Assert.True(standing.Total < 0);
        Assert.Equal(standing.Total / 10m, own[6].Number);
        var last = Rows(t, 0)[^1];
        Assert.Equal((string?[])["–", t.NameOf(gone), "Disqualified"], (IEnumerable<string?>)[last[0].Text, last[1].Text, last[^1].Text]);
    }

    [Fact]
    public void The_penalties_are_on_a_sheet_of_their_own()
    {
        var t = Make(Riichi with { Rounds = 1 }, "Ann", "Ben", "Cai", "Dee").AddSubstitutes(["Sub"], Code);
        Assert.Equal("No penalties", Rows(Play(t), 2)[3][0].Text);

        t = Play(t, finish: false);
        var seats = t.Current!.Tables[0].Seats;
        TablePenalty[] given =
        [
            new(0, PenaltyKind.Points, 20000, AdjustmentReason.FalseWin, "ron on 5p", new(0, 1, 2), T0.AddMinutes(5)),
            new(2, PenaltyKind.DeadHand, 0, AdjustmentReason.Other, "Too few tiles", null, T0.AddMinutes(9)),
            new(3, PenaltyKind.Pool, 1000, AdjustmentReason.WrongCall, null, null, T0.AddMinutes(12)),
            new(3, PenaltyKind.Warning, 0, AdjustmentReason.Conduct, "Phone rang", null, T0.AddMinutes(15)),
        ];
        t = t.Replace(seats[1], t.Players.Single(p => p.Substitute).Id, 2000, disqualify: false);
        t = t.FinishRound(new Dictionary<int, TableResult> { [1] = new([40000, 30000, 20000, 10000], [323, 100, -200, -423], [1, 2, 3, 4]) { Penalties = given } }, T0.AddHours(1));
        var rows = Rows(t, 2).Skip(3).ToList();
        Assert.Equal([seats[0], seats[2], seats[3], seats[3], seats[1]], rows.Select(r => t.Players.Single(p => p.Name == r[3].Text).Id));
        Assert.Equal((string?[])["East 2, 2 honba", null, null, null, null], rows.Select(r => r[2].Text));
        Assert.Equal((string?[])["Off the result", "Dead hand", "Into the pool", "Warning", "For being replaced"], rows.Select(r => r[4].Text));
        Assert.Equal([-20000, null, -1000, null, -2000], rows.Select(r => r[5].Number));
        Assert.Equal((string?[])["Chombo: false win · ron on 5p", "Too few tiles", "Wrong call", "Slow play or conduct · Phone rang", null], rows.Select(r => r[6].Text));
        Assert.All(rows, r => Assert.Equal(["Round 1", 1m], new object?[] { r[0].Text, r[1].Number }));
    }

    [Fact]
    public void A_backup_during_a_round_has_every_table_as_it_stands()
    {
        var t = Play(Make(Riichi, [.. Enumerable.Range(1, 17).Select(i => $"P{i}")])).AddSubstitutes(["Sub"], Code);
        t = Play(t, finish: false);
        var round = t.Current!;
        var gone = round.Tables[0].Seats[1];
        t = t.Replace(gone, t.Players.Single(p => p.Substitute).Id, 2000, disqualify: false);
        TablePenalty warning = new(3, PenaltyKind.Warning, 0, AdjustmentReason.Conduct, null, null, T0);
        LiveTable[] live =
        [
            new(1, [33000, 25000, 25000, 17000], 3, new(0, 2, 1), false, false, [230, 0, 0, -230], [1, 2, 3, 4]) { Played = true, Penalties = [warning], FormerPenalties = new Dictionary<int, int> { [gone] = 1000 } },
            new(2, [40000, 30000, 20000, 10000], 9, new(1, 3, 0), true, false, [300, 100, -100, -300], [1, 2, 3, 4]) { Played = true },
            new(3, [25000, 25000, 25000, 25000], 0, new(0, 0, 0), false, false),
            new(4, [25000, 25000, 24000, 25000], 0, new(0, 0, 0), false, false, [0, -200, 0, 0], [1, 2, 3, 4]), // only a penalty and a riichi so far
        ];

        // The ranking is that of the finished round.
        Assert.Equal(["#", "Player", "Round 1", "Total", "First places", "Note"], Heads(t, 0));
        Assert.StartsWith("Not over yet: round 2 is being played.", Rows(t, 0, live)[1][0].Text);

        var rows = Rows(t, 1, live).Skip(3).Where(r => r[0].Text == "Round 2").ToList();
        Assert.Equal(18, rows.Count); // 16 at tables, the replaced player and the one sitting out
        Assert.Equal([33000m, 1m, 23m], rows[0].Skip(4).Take(3).Select(c => c.Number!.Value));
        Assert.Equal("playing: East 3, 1 honba", rows[0][7].Text);
        Assert.Equal($"replaced {t.NameOf(gone)} · playing: East 3, 1 honba", rows[1][7].Text);
        Assert.Equal((t.NameOf(gone), -3m, "was replaced"), (rows[4][3].Text!, rows[4][6].Number!.Value, rows[4][7].Text!));
        Assert.All(rows.Skip(5).Take(4), r => Assert.Equal("finished", r[7].Text));
        Assert.All(rows.Skip(9).Take(4), r => Assert.Equal((null, null, "not started"), (r[4].Number, r[6].Number, r[7].Text)));
        Assert.All(rows.Skip(13).Take(4), r => Assert.Null(r[5].Number));
        Assert.Equal(-20m, rows[14][6].Number);
        Assert.Equal("sat out", rows[17][7].Text);

        Assert.Contains(Rows(t, 2, live), r => r.Count > 4 && r[4].Text == "Warning");
        Assert.NotEmpty(TournamentResults.File(English, t, live, T0));
    }

    [Fact]
    public void A_backup_before_the_round_starts_has_the_seats()
    {
        var t = Make(Riichi, "Ann", "Ben", "Cai", "Dee").PairNextRound(new Random(1), Code);
        var rows = Rows(t, 1).Skip(3).ToList();
        Assert.Equal(t.Current!.Tables[0].Seats.Select(t.NameOf), rows.Select(r => r[3].Text));
        Assert.All(rows, r => Assert.Equal("not started", r[7].Text));
    }

    [Fact]
    public void A_backup_is_named_after_its_time() =>
        Assert.Equal($"Open - backup {T0.ToLocalTime():yyyy-MM-dd HHmm}.xlsx", TournamentResults.FileName(English, new Tournament { Name = "Open" }, T0));

    [Fact]
    public void The_file_holds_the_cells_whatever_the_names()
    {
        string[] names = ["=1+1", "<b>&\"", "麻雀🀄", "a\u0001b"];
        var t = Play(Make(Riichi with { Rounds = 1 }, names));
        using var zip = new ZipArchive(new MemoryStream(TournamentResults.File(English, t, [], T0)));
        XDocument Part(string path)
        {
            using var stream = zip.GetEntry(path)!.Open();
            return XDocument.Load(stream);
        }
        foreach (var entry in zip.Entries) Part(entry.FullName);

        var texts = Part("xl/sharedStrings.xml").Descendants(X + "t").Select(e => e.Value).ToList();
        var cells = Part("xl/worksheets/sheet1.xml").Descendants(X + "c").ToDictionary(c => (string)c.Attribute("r")!,
            c => (string?)c.Attribute("t") == "s" ? texts[(int)c.Element(X + "v")!] : c.Element(X + "v")!.Value);
        Assert.Equal("Winter: Open", cells["A1"]);
        Assert.Equal("2026-12-22", cells["A2"]);
        Assert.Equal("Player", cells["B3"]);
        Assert.Equal(["52.3", "10", "-20", "-42.3"], Enumerable.Range(4, 4).Select(r => cells[$"D{r}"]));
        Assert.Equal(names.Select(n => n.Replace("\u0001", "")).Order(StringComparer.Ordinal), Enumerable.Range(4, 4).Select(r => cells[$"B{r}"]).Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("Winter: Open 1/2", "Winter  Open 1 2 - results.xlsx")]
    [InlineData("冬季大賽", "冬季大賽 - results.xlsx")]
    [InlineData("???", "results.xlsx")]
    public void The_file_is_named_after_the_tournament(string name, string file) => Assert.Equal(file, TournamentResults.FileName(English, new Tournament { Name = name, EndedEarly = true }, T0));
}
