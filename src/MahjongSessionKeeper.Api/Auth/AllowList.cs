using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;

namespace MahjongSessionKeeper.Api.Auth;

/// <summary>
/// The Google accounts allowed to use the API (from <see cref="AuthOptions.AllowedEmails"/>).
/// This is the real security boundary: Google proves who someone is, the list decides whether
/// they get in. An empty list fails closed and lets nobody in.
/// </summary>
public sealed class AllowList(IOptionsMonitor<AuthOptions> options)
{
    public bool IsConfigured => Parse(options.CurrentValue.AllowedEmails).Count > 0;

    public bool IsAllowed(string? email)
    {
        if (string.IsNullOrWhiteSpace(email)) return false;
        return Parse(options.CurrentValue.AllowedEmails).Contains(email.Trim());
    }

    public static HashSet<string> Parse(string? list) =>
        new((list ?? "").Split([',', ';', '\n', '\r', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
            StringComparer.OrdinalIgnoreCase);
}

/// <summary>Signed in, and the account is still on the allow list.</summary>
public sealed class AllowedUserRequirement : IAuthorizationRequirement
{
    public const string Policy = "AllowedUser";
}

public sealed class AllowedUserHandler(AllowList allowList, ILogger<AllowedUserHandler> log) : AuthorizationHandler<AllowedUserRequirement>
{
    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, AllowedUserRequirement requirement)
    {
        if (context.User.Identity?.IsAuthenticated != true) return Task.CompletedTask;

        var email = context.User.FindFirstValue(ClaimTypes.Email);
        if (allowList.IsAllowed(email))
        {
            context.Succeed(requirement);
        }
        else
        {
            // Say what was seen and whether a list is set at all, so a refusal is easy to diagnose.
            log.LogWarning("Refused a signed-in request: {Email} isn't on the allow list (list configured: {Configured}).",
                email, allowList.IsConfigured);
        }
        return Task.CompletedTask;
    }
}

public static class UserExtensions
{
    public static string Email(this ClaimsPrincipal user) => user.FindFirstValue(ClaimTypes.Email) ?? "";

    public static string DisplayName(this ClaimsPrincipal user) => user.FindFirstValue(ClaimTypes.Name) ?? user.Email();
}
