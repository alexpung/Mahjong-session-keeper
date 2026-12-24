using System.Text.RegularExpressions;
using System.Xml.Linq;
using MahjongSessionKeeper.App.Services;

namespace MahjongSessionKeeper.App.Tests;

/// <summary>Keeps sitemap.xml and robots.txt in step with the app's pages.</summary>
public partial class SitemapTests
{
    private const string Site = PublicPages.Site;

    /// <summary>Pages with nothing to find in a search: they ask for a code, or only make sense in the middle of a game.</summary>
    private static readonly string[] Unlisted = ["/watch", "/display", "/win", "/not-found"];

    private static readonly string App = Path.Combine(Root(), "src", "MahjongSessionKeeper.App");
    private static readonly string[] Robots = File.ReadAllLines(Path.Combine(App, "wwwroot", "robots.txt"));

    [Fact]
    public void Sitemap_lists_every_public_page_and_no_other()
    {
        var blocked = Robots.Where(l => l.StartsWith("Disallow: ")).Select(l => l["Disallow: ".Length..]).ToList();
        var pages = Directory.GetFiles(Path.Combine(App, "Pages"), "*.razor")
            .SelectMany(f => Route().Matches(File.ReadAllText(f)))
            .Select(m => m.Groups[1].Value)
            .Where(p => !p.Contains('{') && !Unlisted.Contains(p) && !blocked.Any(p.StartsWith));

        // A page missing here is new: add it to sitemap.xml, to robots.txt as Disallow, or to Unlisted above.
        Assert.Equal(pages.Order(), Listed().Order());
    }

    /// <summary>tools/prerender makes the files from <see cref="PublicPages"/>.</summary>
    [Fact]
    public void Sitemap_lists_the_public_pages_in_each_language() =>
        Assert.Equal(
            from p in PublicPages.All
            from l in new[] { Language.English, Language.Chinese, Language.Japanese }
            orderby PublicPages.Address(p.Path, l)
            select "/" + PublicPages.Address(p.Path, l),
            Listed().Order());

    [Fact]
    public void Robots_names_the_sitemap() => Assert.Contains($"Sitemap: {Site}/sitemap.xml", Robots);

    /// <summary>Without these, Google showed the hidden "An unhandled error has occurred" as the site's description.</summary>
    [Fact]
    public void Search_results_get_a_description_and_not_the_error_message()
    {
        var html = File.ReadAllText(Path.Combine(App, "wwwroot", "index.html"));
        Assert.Matches(@"<meta name=""description"" content=""[^""]{50,160}"" />", html);
        Assert.Contains(@"<div id=""blazor-error-ui"" data-nosnippet>", html);
    }

    private static IEnumerable<string> Listed()
    {
        XNamespace ns = "http://www.sitemaps.org/schemas/sitemap/0.9";
        foreach (var loc in XDocument.Load(Path.Combine(App, "wwwroot", "sitemap.xml")).Descendants(ns + "loc"))
        {
            Assert.StartsWith(Site + "/", loc.Value);
            yield return loc.Value[Site.Length..];
        }
    }

    private static string Root()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "MahjongSessionKeeper.slnx"))) return dir.FullName;
        throw new InvalidOperationException("Couldn't find the repository root.");
    }

    [GeneratedRegex(@"^@page ""([^""]+)""", RegexOptions.Multiline)]
    private static partial Regex Route();
}
