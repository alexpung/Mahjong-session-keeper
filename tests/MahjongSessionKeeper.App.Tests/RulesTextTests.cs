using MahjongSessionKeeper.App.Forms;
using MahjongSessionKeeper.App.Services;
using MahjongSessionKeeper.Domain.Rules;
using MahjongSessionKeeper.Domain.Rules.Custom;
using MahjongSessionKeeper.Domain.Rules.Japanese;
using MahjongSessionKeeper.Domain.Rules.Japanese.Scoring;
using MahjongSessionKeeper.Domain.Rules.ZungJung;
using MahjongSessionKeeper.Domain.Sessions;
using MahjongSessionKeeper.Domain.Tournaments;

namespace MahjongSessionKeeper.App.Tests;

/// <summary>The rules shown to the players say what the game is really set to.</summary>
public class RulesTextTests
{
    private static readonly Lang English = new(null!);

    private static string Text(RulesetSettings s) =>
        string.Join("\n", RulesText.Groups(English, s).SelectMany(g => g.Rules).Select(r => $"{r.Name}: {r.Value}"));

    [Theory]
    [InlineData(RiichiPreset.Tenhou)]
    [InlineData(RiichiPreset.MahjongSoul)]
    [InlineData(RiichiPreset.MLeague)]
    [InlineData(RiichiPreset.Wrc)]
    [InlineData(RiichiPreset.Ema)]
    public void A_preset_is_named_after_a_trip_through_the_server_at_any_length(RiichiPreset preset)
    {
        foreach (var length in new SessionLength[] { new RoundLimit(1), new RoundLimit(2), new TimeLimit(60) })
            Assert.Equal(preset, JapaneseForm.PresetOf((JapaneseSettings)SettingsSnapshot.From(JapaneseSettings.For(preset) with { Length = length }).ToSettings()));
        Assert.Null(JapaneseForm.PresetOf(JapaneseSettings.For(preset) with { RedFives = 4 }));
    }

    [Fact]
    public void Every_riichi_setting_changes_the_text()
    {
        var s = JapaneseSettings.Default;
        JapaneseSettings[] changed =
        [
            s with { Length = new RoundLimit(1) }, s with { Length = new TimeLimit(45) }, s with { StartingScore = 20_000 }, s with { ReturnScore = 25_000 },
            s with { UmaSmall = 5 }, s with { UmaLarge = 30 }, s with { RedFives = 0 }, s with { OpenTanyao = !s.OpenTanyao }, s with { KiriageMangan = !s.KiriageMangan },
            s with { KazoeYakuman = !s.KazoeYakuman }, s with { DoubleYakuman = !s.DoubleYakuman }, s with { StackYakuman = !s.StackYakuman },
            s with { MultipleRon = MultipleRon.HeadBump }, s with { MultipleRon = MultipleRon.AllWinOwnSticksBack },
            s with { MultipleRon = MultipleRon.AllWinHonbaEach }, s with { Renhou = !s.Renhou },
            s with { SplitTies = !s.SplitTies }, s with { NagashiMangan = !s.NagashiMangan }, s with { NagashiAsWin = !s.NagashiAsWin },
            s with { TripleRonDraw = !s.TripleRonDraw }, s with { Pao = PaoRule.None }, s with { Pao = PaoRule.WholeHand }, s with { PaoFourKans = !s.PaoFourKans }, s with { PaoPaysHonba = !s.PaoPaysHonba },
            s with { AbortiveDraws = !s.AbortiveDraws }, s with { DoubleWindPairFourFu = !s.DoubleWindPairFourFu }, s with { DealerMayEndInLead = !s.DealerMayEndInLead },
            s with { PlayOnUntilReturnScore = !s.PlayOnUntilReturnScore }, s with { LeftoverSticksToFirst = !s.LeftoverSticksToFirst }, s with { AllowNegativeScores = !s.AllowNegativeScores },
        ];
        changed = [.. changed, .. RiichiYaku.Local.Select(l => s with { LocalYaku = l.Setting })];
        var chips = ChipRules.Tenhou;
        changed = [.. changed, .. new[] { chips, chips with { Value = 0 }, chips with { Value = 5000 }, chips with { RedFives = RedFiveChips.None }, chips with { RedFives = RedFiveChips.ClosedHand },
            chips with { YakumanRon = 5 }, chips with { YakumanTsumo = 3 }, chips with { Kazoe = true }, chips with { Bust = 1 }, chips with { Bust = 2 } }.Select(c => s with { Chips = c })];
        var texts = changed.Select(Text).Append(Text(s)).ToList();
        Assert.Equal(texts.Count, texts.Distinct().Count());

        var target = s with { PlayOnUntilReturnScore = true };
        Assert.NotEqual(Text(target), Text(target with { TargetScore = 35_000 }));
    }

    [Fact]
    public void Chips_survive_the_form_and_a_preset_takes_them_off()
    {
        var form = new JapaneseForm { Chips = ChipRules.Tenhou with { Bust = 1 } };
        Assert.Equal(form.Chips, form.ToSettings().Chips);
        Assert.Null(form.Matching());
        form.Apply(RiichiPreset.Tenhou);
        Assert.Null(form.ToSettings().Chips);
        Assert.Equal(RiichiPreset.Tenhou, form.Matching());
        Assert.All(new[] { ChipRules.Tenhou.Value, 5000 }, v => Assert.Contains(v, JapaneseForm.ChipValues));
        Assert.Contains((ChipRules.Tenhou.YakumanRon, ChipRules.Tenhou.YakumanTsumo), JapaneseForm.YakumanChipChoices);
    }

    [Fact]
    public void Local_yaku_survive_the_form_and_the_server_and_are_described()
    {
        var form = new JapaneseForm { LocalYaku = LocalYaku.All };
        var settings = form.ToSettings();
        Assert.Equal(LocalYaku.All, settings.LocalYaku);
        var json = System.Text.Json.JsonSerializer.Serialize(SettingsSnapshot.From(settings), SessionSnapshot.JsonOptions);
        Assert.Equal(settings, System.Text.Json.JsonSerializer.Deserialize<SettingsSnapshot>(json, SessionSnapshot.JsonOptions)!.ToSettings());
        Assert.Throws<FormatException>(() => (SettingsSnapshot.From(settings) with { LocalYaku = (LocalYaku)(1 << 30) }).ToSettings());

        Assert.Equal(LocalYaku.All, RiichiYaku.Local.Aggregate(LocalYaku.None, (sum, l) => sum | l.Setting));
        foreach (var (_, yaku) in RiichiYaku.Local)
        {
            Assert.True(LocalYakuText.Descriptions.ContainsKey(yaku.Name), yaku.Name);
            Assert.NotNull(Translations.Chinese(yaku.Name));
            Assert.NotNull(Translations.Japanese(yaku.Name));
        }

        // Three players have no 2 to 8 Characters.
        form.Choose(RiichiTable.ThreeTsumoLoss);
        Assert.Equal(LocalYaku.All & ~LocalYaku.FourPlayersOnly, form.ToSettings().LocalYaku);
        form.Apply(RiichiPreset.Tenhou);
        Assert.Equal(LocalYaku.None, form.ToSettings().LocalYaku);
    }

    [Theory]
    [InlineData(RiichiTable.ThreeTsumoLoss)]
    [InlineData(RiichiTable.ThreeNorthSplit)]
    public void Every_three_player_setting_changes_the_text(RiichiTable table)
    {
        var s = JapaneseSettings.DefaultFor(table);
        JapaneseSettings[] changed =
        [
            JapaneseSettings.Default, s with { Table = table == RiichiTable.ThreeTsumoLoss ? RiichiTable.ThreeNorthSplit : RiichiTable.ThreeTsumoLoss },
            s with { HonbaRon = 200 }, s with { HonbaTsumo = 300 }, s with { NotenPayment = 3000 }, s with { UmaLarge = 15 }, s with { RedFives = 0 }, s with { RedFives = 4 },
            s with { StartingScore = 30_000 }, s with { ReturnScore = 35_000 }, s with { AbortiveDraws = !s.AbortiveDraws }, s with { MultipleRon = MultipleRon.HeadBump },
        ];
        var texts = changed.Select(Text).Append(Text(s)).ToList();
        Assert.Equal(texts.Count, texts.Distinct().Count());
    }

    [Theory]
    [InlineData(RiichiPreset.Tenhou)]
    [InlineData(RiichiPreset.MahjongSoul)]
    public void A_three_player_preset_survives_the_form_and_the_server(RiichiPreset preset)
    {
        var form = new JapaneseForm();
        form.Choose(RiichiTable.ThreeTsumoLoss);
        Assert.Equal(JapaneseSettings.DefaultFor(RiichiTable.ThreeTsumoLoss), form.ToSettings());
        form.Apply(preset);
        var settings = form.ToSettings();
        Assert.Equal(JapaneseSettings.ForThreePlayers(preset), settings);
        Assert.Equal(preset, JapaneseForm.PresetOf((JapaneseSettings)SettingsSnapshot.From(settings).ToSettings()));
        form.Choose(RiichiTable.ThreeNorthSplit);
        Assert.Equal(settings with { Table = RiichiTable.ThreeNorthSplit }, form.ToSettings());
        form.Choose(RiichiTable.FourPlayers);
        Assert.Equal((25_000, 30_000, 300, 3000), (form.ToSettings().StartingScore, form.ToSettings().ReturnScore, form.ToSettings().HonbaRon, form.ToSettings().NotenPayment));
    }

    [Fact]
    public void Every_Zung_Jung_setting_changes_the_text()
    {
        var s = ZungJungSettings.Default;
        ZungJungSettings[] changed =
        [
            s with { Length = new RoundLimit(2) }, s with { Length = new TimeLimit(45) }, s with { StartingScore = 500 }, s with { AllowNegativeScores = false }, s with { DiscardCap = 30 },
            s with { DiscardPayout = DiscardPayout.EveryonePaysSame }, s with { ChickenHand = ChickenHandRule.ZeroPoints }, s with { ChickenHand = ChickenHandRule.NotAllowed }, s with { SplitTies = !s.SplitTies },
        ];
        var texts = changed.Select(Text).Append(Text(s)).ToList();
        Assert.Equal(texts.Count, texts.Distinct().Count());
    }

    private static readonly CustomSettings American = new() { Length = new RoundLimit(1), StartingScore = 0, Name = "American <Mahjong>", Description = "Use the 2026 card.\n\nJokers: 8." };

    [Fact]
    public void Rules_in_the_organizers_words_are_shown_as_written()
    {
        Assert.Equal("American &lt;Mahjong&gt;", RulesText.Title(English, American).Value);
        var written = RulesText.Groups(English, American)[0];
        Assert.Equal(["Use the 2026 card.", "", "Jokers: 8."], written.Rules.Select(r => r.Value.Value));
        CustomSettings[] changed = [American with { Description = "" }, American with { StartingScore = 100 }, American with { SplitTies = false }];
        var texts = changed.Select(Text).Append(Text(American)).ToList();
        Assert.Equal(texts.Count, texts.Distinct().Count());
    }

    [Theory]
    [InlineData("A rule that takes a sentence. ", 130)]
    [InlineData("一條規則佔一句。", 480)]
    [InlineData("nospaces", 500)]
    [InlineData("🀄", 1900)]
    [InlineData("A short line\n", 300)]
    public void Long_rules_are_cut_into_parts_for_the_big_screen_with_nothing_lost(string piece, int times)
    {
        var text = string.Concat(Enumerable.Repeat(piece, times));
        var parts = RulesText.ScreenParts(text);
        Assert.InRange(parts.Count, 2, 40);
        Assert.All(parts, p => Assert.InRange(p.Count, 1, 11));
        static string Bare(string s) => s.Replace(" ", "").Replace("\n", "");
        Assert.Equal(Bare(text), Bare(string.Concat(parts.SelectMany(p => p))));
        Assert.DoesNotContain(parts.SelectMany(p => p), line => char.IsLowSurrogate(line[0]));
    }

    [Theory]
    [InlineData("4", 40, true)]
    [InlineData(" 3,5 ", 35, true)]
    [InlineData("1000", 10000, true)]
    [InlineData("", 0, false)]
    [InlineData("4.25", 0, false)]
    [InlineData("99999999999", 0, false)]
    public void Place_points_are_read_as_typed_or_refused(string typed, int tenths, bool fine)
    {
        var form = new TournamentForm { UsePlacePoints = true };
        form.PlacePoints[0] = typed;
        form.PlacePoints[3] = "−1";
        var rules = form.ToRules(SettingsSnapshot.From(ZungJungSettings.Default), new(), new());
        Assert.Equal(fine, rules.Validate().Count == 0);
        if (!fine) return;
        Assert.Equal([tenths, 20, 10, -10], rules.PlacePoints!);
        Assert.Equal(rules.PlacePoints!, TournamentForm.From(rules).ToRules(rules.Game, new(), new()).PlacePoints!);
    }

    [Fact]
    public void Carry_overs_survive_the_form_and_are_told_to_the_players()
    {
        var form = new ScheduleForm();
        var rules = new TournamentRules { Format = TournamentFormat.RoundRobinThenElimination, Rounds = 4 };
        form.AddCarryOver(rules);
        form.AddCarryOver(rules);
        form.CarryOvers[1].Percent = 0;
        form.CarryOvers[1].AfterRound = 6;
        var schedule = ScheduleForm.From(form.ToSchedule()).ToSchedule();
        Assert.Equal([new CarryOver(50), new CarryOver(0, 6)], schedule.CarryOvers);
        var text = string.Join("\n", TournamentText.Summary(English, rules with { Schedule = schedule }));
        Assert.Contains("After the round robin, points so far are added up and 50% of them carry over.", text);
        Assert.Contains("After round 6, everyone starts again from 0 points.", text);
        form.CarryOvers[0].Percent = null;
        Assert.NotEmpty(form.ToSchedule().Validate());
    }
}
