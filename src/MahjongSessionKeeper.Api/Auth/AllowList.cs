using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;

namespace MahjongSessionKeeper.Api.Auth;

/// <summary>The Google accounts allowed to use the API (from <see cref="AuthOptions.AllowedEmails"/>).</summary>
public sealed class AllowList(IOptionsMonitor<AuthOptions> options)
{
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

public sealed class AllowedUserHandler(AllowList allowList) : AuthorizationHandler<AllowedUserRequirement>
{
    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, AllowedUserRequirement requirement)
    {
        if (context.User.Identity?.IsAuthenticated == true && allowList.IsAllowed(context.User.FindFirstValue(ClaimTypes.Email)))
            context.Succeed(requirement);
        return Task.CompletedTask;
    }
}

public static class UserExtensions
{
    public static string Email(this ClaimsPrincipal user) => user.FindFirstValue(ClaimTypes.Email) ?? "";

    public static string DisplayName(this ClaimsPrincipal user) => user.FindFirstValue(ClaimTypes.Name) ?? user.Email();
}
