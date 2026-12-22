namespace MahjongSessionKeeper.App.Services;

/// <summary>
/// What a QR code holds for this app: a table's or a tournament's code. Only the code is taken from it, never the
/// address, so a QR code can't lead to another site.
/// </summary>
/// <param name="Page">"watch" or "tournament", or null when it is a bare code that doesn't say which.</param>
/// <param name="Personal">A player's own code, which isn't in the address itself (see <see cref="PlayerLink"/>).</param>
public sealed record ScannedCode(string? Page, string Code, bool Personal = false)
{
    /// <summary>The page in this app that the code opens.</summary>
    public string Path => Personal ? $"tournament#{Code}" : $"{Page}/{Code}";

    public static string TableLink(string baseUri, string code) => $"{baseUri}watch/{code}";

    public static string TournamentLink(string baseUri, string code) => $"{baseUri}tournament/{code}";

    /// <summary>A player's own code goes after a #, which browsers don't send to any server.</summary>
    public static string PlayerLink(string baseUri, string code) => $"{baseUri}tournament#{code}";

    /// <summary>The code after the # in the address of the tournaments page, or null.</summary>
    public static string? InAddress(string uri) =>
        Parse(uri) is { Page: "tournament", Personal: true } link ? link.Code : null;

    public static ScannedCode? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        text = text.Trim();
        if (ShareCode.Normalize(text) is { } bare) return new(null, bare);
        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri) || uri.Scheme is not ("https" or "http")) return null;

        var parts = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < parts.Length; i++)
        {
            var page = parts[i].ToLowerInvariant() switch
            {
                "watch" or "display" => "watch",
                "tournament" => "tournament",
                _ => null,
            };
            if (page is null) continue;
            if (i + 1 < parts.Length) return ShareCode.Normalize(parts[i + 1]) is { } code ? new(page, code) : null;
            return page == "tournament" && ShareCode.Normalize(uri.Fragment.TrimStart('#')) is { } own ? new(page, own, Personal: true) : null;
        }
        return null;
    }
}
