namespace MahjongSessionKeeper.App.Services;

/// <summary>
/// Where the score-sharing API lives (wwwroot/appsettings.json, filled in at deploy time).
/// When it isn't set the app works on its own, without sign-in or the big-screen display.
/// </summary>
public sealed class ApiOptions
{
    public string BaseUrl { get; set; } = "";
    public string GoogleClientId { get; set; } = "";

    public bool IsConfigured => Uri.TryCreate(BaseUrl, UriKind.Absolute, out _) && !string.IsNullOrWhiteSpace(GoogleClientId);

    public Uri BaseUri => new(BaseUrl.EndsWith('/') ? BaseUrl : BaseUrl + "/");
}
