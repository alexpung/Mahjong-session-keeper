namespace MahjongSessionKeeper.Api.Auth;

public sealed class AuthOptions
{
    public const string Section = "Auth";

    /// <summary>The OAuth client ID of the web app; Google sign-in tokens must be issued for it.</summary>
    public string GoogleClientId { get; set; } = "";

    /// <summary>
    /// Google accounts that may use the API, separated by commas, semicolons or new lines.
    /// Checked on every request, so removing an address locks that account out straight away.
    /// </summary>
    public string AllowedEmails { get; set; } = "";

    /// <summary>How long a sign-in lasts before the user has to sign in with Google again.</summary>
    public int TokenLifetimeDays { get; set; } = 30;
}

public sealed class CorsOptions
{
    public const string Section = "Cors";

    /// <summary>Web origins allowed to call the API, separated by commas, e.g. https://alexpung.github.io.</summary>
    public string AllowedOrigins { get; set; } = "";
}

public sealed class StorageOptions
{
    public const string Section = "Storage";

    /// <summary>Folder for saved sessions and sign-in keys. On Azure App Service use a folder under /home, which persists.</summary>
    public string Directory { get; set; } = "data";
}
