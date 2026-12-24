using MahjongSessionKeeper.Api.Hosting;
using MahjongSessionKeeper.Api.Live;
using MahjongSessionKeeper.Api.Sessions;
using MahjongSessionKeeper.Api.Tournaments;
using MahjongSessionKeeper.Domain.Sessions;
using System.IO.Compression;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.AspNetCore.ResponseCompression;

// The score-sharing API. There are no accounts: a game belongs to the keeper key it was saved with
// (Sessions/KeeperKeys.cs), guests watch with a share code, and limits keep scripts from running up costs.
var builder = WebApplication.CreateBuilder(args);

// Every request is small (a game is a few kilobytes), so refuse anything big.
builder.WebHost.ConfigureKestrel(o => o.Limits.MaxRequestBodySize = SessionEndpoints.MaxBodyBytes);

builder.Services.Configure<CorsOptions>(builder.Configuration.GetSection(CorsOptions.Section));
builder.Services.Configure<StorageOptions>(builder.Configuration.GetSection(StorageOptions.Section));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<SessionLocks>();

// Games go to Cosmos DB when it's configured, otherwise to JSON files (local runs and tests).
builder.Services.Configure<CosmosOptions>(builder.Configuration.GetSection(CosmosOptions.Section));
var cosmos = builder.Configuration.GetSection(CosmosOptions.Section).Get<CosmosOptions>() ?? new();
var storage = builder.Configuration.GetSection(StorageOptions.Section).Get<StorageOptions>() ?? new();
if (cosmos.IsConfigured)
{
    builder.Services.AddSingleton(_ => CosmosSessionStore.CreateClient(cosmos));
    builder.Services.AddSingleton<CosmosSessionStore>();
    builder.Services.AddSingleton<ISessionStore>(sp => sp.GetRequiredService<CosmosSessionStore>());
}
else
{
    builder.Services.AddSingleton<ISessionStore, FileSessionStore>();
}

var origins = (builder.Configuration.GetSection(CorsOptions.Section).Get<CorsOptions>()?.AllowedOrigins ?? "")
    .Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
builder.Services.AddCors(options => options.AddDefaultPolicy(policy =>
{
    policy.WithOrigins(origins).WithHeaders("Content-Type", "If-None-Match", KeeperKeys.Header, CloudflareTurnstile.Header, TableSeats.Header,
            TournamentEndpoints.JudgeHeader, TournamentEndpoints.HaveHeader, Once.Header, OwnerEndpoints.Header).AllowAnyMethod()
        .WithExposedHeaders("ETag", "Retry-After")
        // Browsers ask leave before every request from another site, and forget it after 5 seconds unless told otherwise.
        .SetPreflightMaxAge(TimeSpan.FromHours(2));
}));

builder.Services.Configure<JsonOptions>(o =>
{
    foreach (var converter in SessionSnapshot.JsonOptions.Converters) o.SerializerOptions.Converters.Add(converter);
});
// Answers are repetitive JSON, and a hall full of phones asks for them all day. Nothing here can be fetched by another
// site with someone's key, so compressing over HTTPS gives nothing away.
builder.Services.AddResponseCompression(o => o.EnableForHttps = true);
builder.Services.Configure<BrotliCompressionProviderOptions>(o => o.Level = CompressionLevel.Fastest);
builder.Services.Configure<GzipCompressionProviderOptions>(o => o.Level = CompressionLevel.Fastest);
builder.Services.AddProblemDetails();
builder.Services.AddGuestAccess(builder.Configuration);
builder.Services.AddKeeperAccess(builder.Configuration);
builder.Services.AddTournaments(builder.Configuration, cosmos.IsConfigured);
builder.Services.AddOwner(builder.Configuration);

// Pages only ever send a code or a key.
builder.Services.AddSignalR(o => o.MaximumReceiveMessageSize = 1024);
builder.Services.AddSingleton<LiveSignals>();
builder.Services.Configure<LiveOptions>(builder.Configuration.GetSection(LiveOptions.Section));
builder.Services.AddSingleton<LiveLimits>();

var app = builder.Build();

app.Logger.LogInformation("Games are kept in {Store}", cosmos.IsConfigured
    ? $"Cosmos DB ({cosmos.Database}/{cosmos.Container})"
    : $"files under {Path.GetFullPath(storage.Directory)}");

app.UseResponseCompression();
app.UseExceptionHandler();
app.Use((http, next) =>
{
    http.Response.Headers.XContentTypeOptions = "nosniff";
    return next(http);
});
app.UseCors();
app.UseRateLimiter();
// CORS doesn't cover WebSockets, so other sites' pages are turned away here.
app.Use((http, next) =>
{
    if (http.Request.Path.StartsWithSegments(LiveHub.Path) && http.Request.Headers.Origin.ToString() is { Length: > 0 } origin
        && !origins.Contains(origin, StringComparer.OrdinalIgnoreCase))
    {
        http.Response.StatusCode = StatusCodes.Status403Forbidden;
        return Task.CompletedTask;
    }
    return next(http);
});
app.Use((http, next) => http.RequestServices.GetRequiredService<LiveLimits>().CountAsync(http, next));

app.MapGet("/api/health", () => Results.Ok(new { status = "ok" }));
app.MapSessionEndpoints();
app.MapGuestEndpoints();
app.MapTableSeats();
app.MapTournamentEndpoints();
app.MapOwner();
app.MapHub<LiveHub>(LiveHub.Path, o => o.Transports = HttpTransportType.WebSockets).RequireRateLimiting(GuestEndpoints.RateLimitPolicy);

app.Run();

public partial class Program;
