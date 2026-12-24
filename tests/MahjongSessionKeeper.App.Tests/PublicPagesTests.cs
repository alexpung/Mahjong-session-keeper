using MahjongSessionKeeper.App.Services;

namespace MahjongSessionKeeper.App.Tests;

/// <summary>The addresses and search texts of the pages search engines may show.</summary>
public class PublicPagesTests
{
    [Theory]
    [InlineData("", Language.Chinese, "zh")]
    [InlineData("zh", Language.English, "")]
    [InlineData("zh/", Language.Japanese, "ja")]
    [InlineData("zh/guide/tournament", Language.Japanese, "ja/guide/tournament")]
    [InlineData("tournament?code=ABCD2345", Language.Both, "zh/tournament?code=ABCD2345")]
    [InlineData("guide", Language.English, null)]
    [InlineData("zh/guide", Language.Both, null)]
    [InlineData("tournament/ABCD2345", Language.Chinese, null)]
    [InlineData("session", Language.Japanese, null)]
    public void The_address_follows_the_language_on_public_pages_only(string address, Language language, string? expected) =>
        Assert.Equal(expected, PublicPages.Switch(address, language));

    [Theory]
    [InlineData("zh", Language.Chinese)]
    [InlineData("ja/terms", Language.Japanese)]
    [InlineData("guide", null)]
    [InlineData("zh/session", null)]
    public void An_address_names_its_language(string address, Language? expected) => Assert.Equal(expected, PublicPages.LanguageOf(address));

    [Fact]
    public void Each_page_has_its_own_title_and_a_description_that_fits()
    {
        foreach (var language in new[] { Language.English, Language.Chinese, Language.Japanese })
        {
            Assert.Distinct(PublicPages.All.Select(p => p.Title.In(language)));
            Assert.Distinct(PublicPages.All.Select(p => p.Description.In(language)));
        }
        Assert.All(PublicPages.All, p => Assert.InRange(p.Description.English.Length, 50, 160));
    }
}
