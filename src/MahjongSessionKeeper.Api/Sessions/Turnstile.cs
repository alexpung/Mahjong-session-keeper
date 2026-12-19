using System.Text.Json;
using MahjongSessionKeeper.Api.Hosting;
using Microsoft.Extensions.Options;

namespace MahjongSessionKeeper.Api.Sessions;

public sealed class TurnstileOptions
{
    public const string Section = "Turnstile";

    /// <summary>
    /// The secret key of a Cloudflare Turnstile widget. When set, starting a new cloud game needs a token from
    /// that widget (the X-Turnstile-Token header), so scripts can't start games in bulk. Empty: no check.
    /// </summary>
    public string SecretKey { get; set; } = "";

    public bool IsEnabled => !string.IsNullOrWhiteSpace(SecretKey);
}

/// <summary>Checks a Turnstile token: proof that a person's browser, not a script, is starting a game.</summary>
public interface ITurnstile
{
    bool IsEnabled { get; }

    Task<bool> VerifyAsync(string? token, string? remoteIp, CancellationToken cancellationToken);
}

/// <summary>Asks Cloudflare's siteverify endpoint. A token works once; no answer counts as a failure.</summary>
public sealed class CloudflareTurnstile(HttpClient http, IOptions<TurnstileOptions> options, ILogger<CloudflareTurnstile> log) : ITurnstile
{
    public const string Header = "X-Turnstile-Token";
    public const int MaxTokenLength = 2048;
    private static readonly Uri Verify = new("https://challenges.cloudflare.com/turnstile/v0/siteverify");

    public bool IsEnabled => options.Value.IsEnabled;

    public async Task<bool> VerifyAsync(string? token, string? remoteIp, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length > MaxTokenLength) return false;
        var form = new Dictionary<string, string> { ["secret"] = options.Value.SecretKey, ["response"] = token };
        if (remoteIp is not null) form["remoteip"] = remoteIp;
        try
        {
            using var response = await http.PostAsync(Verify, new FormUrlEncodedContent(form), cancellationToken);
            if (!response.IsSuccessStatusCode) return false;
            using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
            return body.RootElement.TryGetProperty("success", out var success) && success.ValueKind == JsonValueKind.True;
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            log.LogWarning(e, "Turnstile check failed");
            return false;
        }
    }

    public static void Register(IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<TurnstileOptions>(configuration.GetSection(TurnstileOptions.Section));
        services.AddHttpClient<ITurnstile, CloudflareTurnstile>(c => c.Timeout = TimeSpan.FromSeconds(10));
    }

    /// <summary>The caller's address as Turnstile wants it, or null when unknown.</summary>
    public static string? RemoteIp(HttpContext http) => ClientAddress.Of(http)?.ToString();
}
