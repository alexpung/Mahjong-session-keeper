using System.Security.Claims;
using MahjongSessionKeeper.Api.Auth;
using MahjongSessionKeeper.Api.Sessions;
using MahjongSessionKeeper.Domain.Sessions;
using Microsoft.AspNetCore.Authentication.BearerToken;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http.Json;

var builder = WebApplication.CreateBuilder(args);

// Every request is small (a session is a few kilobytes), so refuse anything big.
builder.WebHost.ConfigureKestrel(o => o.Limits.MaxRequestBodySize = SessionEndpoints.MaxBodyBytes);

builder.Services.Configure<AuthOptions>(builder.Configuration.GetSection(AuthOptions.Section));
builder.Services.Configure<CorsOptions>(builder.Configuration.GetSection(CorsOptions.Section));
builder.Services.Configure<StorageOptions>(builder.Configuration.GetSection(StorageOptions.Section));

var storage = builder.Configuration.GetSection(StorageOptions.Section).Get<StorageOptions>() ?? new();
var tokenDays = builder.Configuration.GetSection(AuthOptions.Section).Get<AuthOptions>()?.TokenLifetimeDays ?? 30;

// Sign-in tokens are protected with keys kept next to the data, so they survive restarts.
builder.Services.AddDataProtection()
    .SetApplicationName("MahjongSessionKeeper")
    .PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(Path.GetFullPath(storage.Directory), "keys")));

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<IGoogleTokenValidator, GoogleTokenValidator>();
builder.Services.AddSingleton<AllowList>();
builder.Services.AddSingleton<IAuthorizationHandler, AllowedUserHandler>();
// Sessions go to Cosmos DB when it's configured, otherwise to JSON files (local runs and tests).
builder.Services.Configure<CosmosOptions>(builder.Configuration.GetSection(CosmosOptions.Section));
var cosmos = builder.Configuration.GetSection(CosmosOptions.Section).Get<CosmosOptions>() ?? new();
if (cosmos.IsConfigured)
{
    builder.Services.AddSingleton(_ => CosmosSessionStore.CreateClient(cosmos));
    builder.Services.AddSingleton<ISessionStore, CosmosSessionStore>();
}
else
{
    builder.Services.AddSingleton<ISessionStore, FileSessionStore>();
}

builder.Services.AddAuthentication(BearerTokenDefaults.AuthenticationScheme)
    .AddBearerToken(options =>
    {
        options.BearerTokenExpiration = TimeSpan.FromDays(tokenDays);
        options.Events.OnMessageReceived = context =>
        {
            // WebSockets can't send headers, so the hub takes the token from the query string.
            var token = context.Request.Query["access_token"];
            if (!string.IsNullOrEmpty(token) && context.Request.Path.StartsWithSegments(SessionHub.Path))
                context.Token = token;
            return Task.CompletedTask;
        };
    });

builder.Services.AddAuthorizationBuilder()
    .AddPolicy(AllowedUserRequirement.Policy, p => p.RequireAuthenticatedUser().AddRequirements(new AllowedUserRequirement()));

builder.Services.AddCors(options => options.AddDefaultPolicy(policy =>
{
    var origins = (builder.Configuration.GetSection(CorsOptions.Section).Get<CorsOptions>()?.AllowedOrigins ?? "")
        .Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    policy.WithOrigins(origins).AllowAnyHeader().AllowAnyMethod().AllowCredentials();
}));

builder.Services.Configure<JsonOptions>(o =>
{
    foreach (var converter in SessionSnapshot.JsonOptions.Converters) o.SerializerOptions.Converters.Add(converter);
});
builder.Services.AddSignalR().AddJsonProtocol(o =>
{
    foreach (var converter in SessionSnapshot.JsonOptions.Converters) o.PayloadSerializerOptions.Converters.Add(converter);
});
builder.Services.AddProblemDetails();

var app = builder.Build();

if (!app.Services.GetRequiredService<AllowList>().IsConfigured)
    app.Logger.LogWarning("Auth:AllowedEmails is empty, so nobody can sign in. Set it to the Google accounts that may use the app.");
if (string.IsNullOrWhiteSpace(app.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<AuthOptions>>().Value.GoogleClientId))
    app.Logger.LogWarning("Auth:GoogleClientId is empty, so Google sign-in can't be checked and nobody can sign in.");

app.Logger.LogInformation("Sessions are kept in {Store}", cosmos.IsConfigured
    ? $"Cosmos DB ({cosmos.Database}/{cosmos.Container})"
    : $"files under {Path.GetFullPath(storage.Directory)}");

app.UseExceptionHandler();
app.UseCors();
app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/api/health", () => Results.Ok(new { status = "ok" }));

app.MapPost("/api/auth/google", async (GoogleSignIn request, IGoogleTokenValidator google, AllowList allowList,
    ILogger<Program> log, CancellationToken ct) =>
{
    if (string.IsNullOrWhiteSpace(request.Credential)) return Results.Problem("Missing Google credential.", statusCode: 400);

    var user = await google.ValidateAsync(request.Credential, ct);
    if (user is null) return Results.Problem("Google sign-in couldn't be verified. Try again.", statusCode: 401);
    if (!allowList.IsAllowed(user.Email))
    {
        log.LogWarning("Refused sign-in: {Email} isn't on the allow list (list configured: {Configured}).",
            user.Email, allowList.IsConfigured);
        return Results.Problem($"{user.Email} isn't allowed to use this app. Ask the organiser to add it.", statusCode: 403);
    }

    var identity = new ClaimsIdentity(
        [new Claim(ClaimTypes.NameIdentifier, user.Subject), new Claim(ClaimTypes.Email, user.Email), new Claim(ClaimTypes.Name, user.Name)],
        BearerTokenDefaults.AuthenticationScheme);
    return Results.SignIn(new ClaimsPrincipal(identity), authenticationScheme: BearerTokenDefaults.AuthenticationScheme);
});

app.MapGet("/api/me", (ClaimsPrincipal user) => new { email = user.Email(), name = user.DisplayName() })
    .RequireAuthorization(AllowedUserRequirement.Policy);

app.MapSessionEndpoints();
app.MapHub<SessionHub>(SessionHub.Path);

app.Run();

public sealed record GoogleSignIn(string? Credential);

public partial class Program;
