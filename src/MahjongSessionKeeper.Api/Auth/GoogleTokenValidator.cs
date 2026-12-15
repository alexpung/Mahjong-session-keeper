using Google.Apis.Auth;
using Microsoft.Extensions.Options;

namespace MahjongSessionKeeper.Api.Auth;

/// <summary>A Google account, as proven by a sign-in token.</summary>
public sealed record GoogleUser(string Subject, string Email, string Name);

public interface IGoogleTokenValidator
{
    /// <summary>The account the token proves, or null when the token isn't valid for this app.</summary>
    Task<GoogleUser?> ValidateAsync(string credential, CancellationToken cancellationToken);
}

/// <summary>
/// Checks a Google Identity Services ID token: Google's signature, issuer, expiry, that it was
/// issued for this app's client ID, and that the email address is verified.
/// </summary>
public sealed class GoogleTokenValidator(IOptionsMonitor<AuthOptions> options, ILogger<GoogleTokenValidator> log) : IGoogleTokenValidator
{
    public async Task<GoogleUser?> ValidateAsync(string credential, CancellationToken cancellationToken)
    {
        var clientId = options.CurrentValue.GoogleClientId;
        if (string.IsNullOrWhiteSpace(clientId))
        {
            log.LogError("Auth:GoogleClientId isn't set, so nobody can sign in.");
            return null;
        }

        try
        {
            var payload = await GoogleJsonWebSignature.ValidateAsync(credential,
                new GoogleJsonWebSignature.ValidationSettings { Audience = [clientId] });
            if (!payload.EmailVerified || string.IsNullOrEmpty(payload.Email)) return null;
            return new GoogleUser(payload.Subject, payload.Email, payload.Name ?? payload.Email);
        }
        catch (InvalidJwtException e)
        {
            log.LogInformation("Rejected a Google token: {Reason}", e.Message);
            return null;
        }
    }
}
