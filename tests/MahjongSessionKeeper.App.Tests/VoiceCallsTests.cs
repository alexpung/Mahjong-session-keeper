using MahjongSessionKeeper.App.Services;
using MahjongSessionKeeper.Domain.Rules.Japanese;
using MahjongSessionKeeper.Domain.Rules.Japanese.Scoring;
using MahjongSessionKeeper.Domain.Rules.ZungJung;
using MahjongSessionKeeper.Domain.Rules.ZungJung.Scoring;
using MahjongSessionKeeper.Domain.Sessions;

namespace MahjongSessionKeeper.App.Tests;

/// <summary>The win screen calls out Zung Jung patterns, and every pattern has its clip.</summary>
public class VoiceCallsTests
{
    private static IReadOnlyList<string> Calls(params string[] patterns)
    {
        var session = GameSession.Start(ZungJungSettings.Default, ["Ann", "Ben", "Cai", "Dee"], new Random(2), DateTimeOffset.UnixEpoch)
            .RecordWin(0, true, null, 40, patterns, DateTimeOffset.UnixEpoch);
        return [.. VoiceCalls.ForWin(session, (WinRecord)session.Hands[^1]).Select(c => c.Split('?')[0])];
    }

    [Fact]
    public void Every_Zung_Jung_pattern_has_a_clip()
    {
        var root = Path.Combine(Root(), "src", "MahjongSessionKeeper.App", "wwwroot");
        foreach (var name in ZungJungPatterns.All.Select(p => p.Name).Append(ZungJungPatterns.ChickenHand))
            Assert.True(File.Exists(Path.Combine(root, Assert.Single(Calls(name)))), $"No clip for {name}");
    }

    [Fact]
    public void Every_riichi_yaku_has_a_clip()
    {
        var root = Path.Combine(Root(), "src", "MahjongSessionKeeper.App", "wwwroot");
        var start = GameSession.Start(JapaneseSettings.Default, ["Ann", "Ben", "Cai", "Dee"], new Random(2), DateTimeOffset.UnixEpoch);
        foreach (var yaku in RiichiYaku.All.Concat(RiichiYaku.Local.Select(l => l.Yaku)))
        {
            var session = start.RecordRiichiWin(0, 1, new RiichiValue(1, 30), [yaku.Name], DateTimeOffset.UnixEpoch);
            var clip = Assert.Single(VoiceCalls.ForWin(session, (WinRecord)session.Hands[^1])).Split('?')[0];
            Assert.True(File.Exists(Path.Combine(root, clip)), $"No clip for {yaku.Name}");
        }
    }

    [Fact]
    public void Patterns_are_called_once_each_in_the_order_listed() =>
        Assert.Equal(["audio/yue/mixed-one-suit.mp3", "audio/yue/value-honor.mp3"], Calls("Mixed One-Suit", "Value Honor"));

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void Value_Honor_is_called_with_its_number_of_sets(int sets)
    {
        var clip = Assert.Single(Calls($"Value Honor ×{sets}"));
        Assert.Equal($"audio/yue/value-honor-{sets}.mp3", clip);
        Assert.True(File.Exists(Path.Combine(Root(), "src", "MahjongSessionKeeper.App", "wwwroot", clip)));
    }

    [Fact]
    public void A_hand_with_its_tiles_is_called_from_the_scorers_patterns()
    {
        var session = DemoTable.For("win");
        var win = (WinRecord)session.Hands[^1];
        Assert.Equal(win.Details!.Patterns.Length, VoiceCalls.ForWin(session, win).Count);
    }

    private static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(dir!.FullName, "README.md"))) dir = dir.Parent;
        return dir.FullName;
    }
}
