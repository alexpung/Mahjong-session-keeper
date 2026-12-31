// Writes a file for each public page in each language, from the published index.html: its own title, description
// and text, so search engines and link previews can read it without running the app.
// Usage: dotnet run --project tools/prerender -- <wwwroot> [api-base-url]
// Run it last, once index.html is final. Copy index.html to 404.html before: that one stays without any page's text.
using System.Net;
using System.Text.RegularExpressions;
using MahjongSessionKeeper.App.Pages;
using MahjongSessionKeeper.App.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using Prerender;

if (args.Length == 0)
{
    Console.Error.WriteLine("Usage: prerender <wwwroot> [api-base-url]");
    return 2;
}
var root = args[0];
var template = File.ReadAllText(Path.Combine(root, "index.html"));
var components = new Dictionary<string, Type>
{
    [""] = typeof(HomeText),
    ["table"] = typeof(TableText),
    ["hand"] = typeof(HandText),
    ["guide"] = typeof(Guide),
    ["guide/tournament"] = typeof(TournamentGuide),
    ["tournament"] = typeof(TournamentsText),
    ["terms"] = typeof(Terms),
    ["privacy"] = typeof(Privacy),
};
(Language Language, string Tag)[] languages = [(Language.English, "en"), (Language.Chinese, "zh-Hant"), (Language.Japanese, "ja")];

foreach (var page in PublicPages.All)
{
    foreach (var (language, tag) in languages)
    {
        var address = PublicPages.Address(page.Path, language);
        var title = WebUtility.HtmlEncode(page.Title.In(language));
        var description = WebUtility.HtmlEncode(page.Description.In(language));
        var links = string.Concat(languages.Select(l => $"\n    <link rel=\"alternate\" hreflang=\"{l.Tag}\" href=\"{Url(PublicPages.Address(page.Path, l.Language))}\" />"));

        var html = template;
        Swap("<html lang=\"en\">", $"<html lang=\"{tag}\">");
        Swap("<title>[^<]*</title>", $"<title>{title}</title>");
        Swap("<meta name=\"description\" content=\"[^\"]*\" />",
            $"<meta name=\"description\" content=\"{description}\" />\n    <link rel=\"canonical\" href=\"{Url(address)}\" />{links}"
            + $"\n    <link rel=\"alternate\" hreflang=\"x-default\" href=\"{Url(page.Path)}\" />\n    <meta property=\"og:url\" content=\"{Url(address)}\" />");
        Swap("(<meta property=\"og:title\" content=\")[^\"]*", "$1" + title);
        Swap("(<meta property=\"og:description\" content=\")[^\"]*", "$1" + description);
        Swap("<div id=\"app\">", $"<div id=\"app\">\n<div class=\"prerendered\">{(await TextAsync(components[page.Path], language)).Replace("$", "$$")}</div>");

        var file = Path.Combine(root, address == "" ? "index.html" : address + ".html");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, html);
        Console.WriteLine($"{Url(address)}  {page.Title.In(language)}");

        void Swap(string pattern, string by)
        {
            if (Regex.Count(html, pattern) != 1) throw new InvalidOperationException($"index.html should have this once: {pattern}");
            html = Regex.Replace(html, pattern, by);
        }
    }
}
return 0;

static string Url(string address) => $"{PublicPages.Site}/{address}";

async Task<string> TextAsync(Type component, Language language)
{
    var services = new ServiceCollection();
    services.AddLogging();
    services.AddSingleton<IJSRuntime, NoBrowser>();
    services.AddSingleton(new ApiOptions { BaseUrl = args.ElementAtOrDefault(1) ?? "" });
    services.AddSingleton<Lang>();
    services.AddSingleton<Account>();
    await using var provider = services.BuildServiceProvider();
    _ = provider.GetRequiredService<Lang>().SetAsync(language); // set at once; only saving it waits for a browser
    await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
    return await renderer.Dispatcher.InvokeAsync(async () => (await renderer.RenderComponentAsync(component)).ToHtmlString());
}

/// <summary>There is no browser here: a call to one never answers.</summary>
sealed class NoBrowser : IJSRuntime
{
    public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args) => new(new TaskCompletionSource<T>().Task);

    public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken cancellationToken, object?[]? args) => InvokeAsync<T>(identifier, args);
}
