using MahjongSessionKeeper.App.Services;

namespace MahjongSessionKeeper.App.Tests;

public sealed class ScannedCodeTests
{
    [Theory]
    [InlineData("https://mjkeeper.win/watch/ABCD2345", "watch", false)]
    [InlineData("https://mjkeeper.win/display/abcd-2345", "watch", false)]
    [InlineData("https://alexpung.github.io/Mahjong-session-keeper/tournament/ABCD2345/screen", "tournament", false)]
    [InlineData("https://mjkeeper.win/tournament#ABCD2345", "tournament", true)]
    [InlineData(" abcd-2345 ", null, false)]
    public void Finds_the_code(string text, string? page, bool personal) =>
        Assert.Equal(new ScannedCode(page, "ABCD2345", personal), ScannedCode.Parse(text));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("hello")]
    [InlineData("https://mjkeeper.win/")]
    [InlineData("https://mjkeeper.win/tournament")]
    [InlineData("https://mjkeeper.win/watch#ABCD2345")]
    [InlineData("https://mjkeeper.win/watch/nonsense")]
    [InlineData("https://example.com/ABCD2345")]
    [InlineData("javascript:alert('ABCD2345')")]
    public void Finds_nothing_in_anything_else(string? text) => Assert.Null(ScannedCode.Parse(text));

    [Fact]
    public void Its_own_links_come_back()
    {
        const string site = "https://mjkeeper.win/";
        Assert.Equal("watch/ABCD2345", ScannedCode.Parse(ScannedCode.TableLink(site, "ABCD2345"))!.Path);
        Assert.Equal("tournament/ABCD2345", ScannedCode.Parse(ScannedCode.TournamentLink(site, "ABCD2345"))!.Path);
        Assert.Equal("tournament#ABCD2345", ScannedCode.Parse(ScannedCode.PlayerLink(site, "ABCD2345"))!.Path);
        Assert.Equal("ABCD2345", ScannedCode.InAddress(ScannedCode.PlayerLink(site, "ABCD2345")));
        Assert.Null(ScannedCode.InAddress(ScannedCode.TournamentLink(site, "ABCD2345")));
    }
}
