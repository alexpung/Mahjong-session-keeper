namespace MahjongSessionKeeper.App.Services;

/// <summary>
/// Where the score-sharing API lives (wwwroot/appsettings.json, filled in at deploy time).
/// When it isn't set the app works on its own, without the cloud copy or the big-screen display.
/// </summary>
public sealed class ApiOptions
{
    public string BaseUrl { get; set; } = "";

    /// <summary>The site key of the Cloudflare Turnstile widget the API checks new games with, if any.</summary>
    public string TurnstileSiteKey { get; set; } = "";

    public bool IsConfigured => Uri.TryCreate(BaseUrl, UriKind.Absolute, out _);

    public Uri BaseUri => new(BaseUrl.EndsWith('/') ? BaseUrl : BaseUrl + "/");
}
