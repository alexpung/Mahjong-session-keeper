namespace MahjongSessionKeeper.Api.Hosting;

public sealed class CorsOptions
{
    public const string Section = "Cors";

    /// <summary>Web origins allowed to call the API, separated by commas, e.g. https://alexpung.github.io.</summary>
    public string AllowedOrigins { get; set; } = "";
}

public sealed class StorageOptions
{
    public const string Section = "Storage";

    /// <summary>Folder for saved games when no database is configured (local runs and tests).</summary>
    public string Directory { get; set; } = "data";
}
