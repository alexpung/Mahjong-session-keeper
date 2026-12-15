using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading.RateLimiting;
using MahjongSessionKeeper.Domain.Sessions;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace MahjongSessionKeeper.Api.Sessions;

public sealed class GuestOptions
{
    public const string Section = "Guests";

    /// <summary>Guests can follow a table until this long after its last change.</summary>
    public int ViewHours { get; set; } = 24;

    /// <summary>
    /// Requests one address may make in a minute. A display asks every 2 seconds and a phone every 5, so this
    /// covers a display and several phones sharing one Wi-Fi.
    /// </summary>
    public int RequestsPerMinute { get; set; } = 180;

    /// <summary>Wrong codes one address may try before it is shut out for <see cref="LockoutMinutes"/>.</summary>
    public int FailedCodesAllowed { get; set; } = 10;

    public int LockoutMinutes { get; set; } = 15;

    /// <summary>Lookups in the database per minute for all guests together, however many addresses they come from.</summary>
    public int LookupsPerMinute { get; set; } = 600;
}

/// <summary>What a guest sees: the table, without who keeps it or the session's id.</summary>
public sealed record GuestTable(SessionSnapshot Snapshot, DateTimeOffset UpdatedAt);

/// <summary>
/// Protects the one endpoint that needs no sign-in. Besides the per-address rate limit
/// (<see cref="GuestEndpoints.RateLimitPolicy"/>):
/// an address that tries too many wrong codes is shut out for a while, the database is asked at most
/// <see cref="GuestOptions.LookupsPerMinute"/> times a minute in all, and a table found by its code is
/// kept in memory for a few seconds so that many phones watching it cost one read.
/// </summary>
public sealed class GuestGuard : IDisposable
{
    private static readonly TimeSpan CacheFor = TimeSpan.FromSeconds(3);

    private readonly GuestOptions options;
    private readonly MemoryCache failures = new(new MemoryCacheOptions { SizeLimit = 100_000 });
    private readonly MemoryCache tables = new(new MemoryCacheOptions { SizeLimit = 1_000 });
    private readonly FixedWindowRateLimiter lookups;

    public GuestGuard(IOptions<GuestOptions> options)
    {
        this.options = options.Value;
        lookups = new FixedWindowRateLimiter(new FixedWindowRateLimiterOptions
        {
            PermitLimit = Math.Max(1, this.options.LookupsPerMinute),
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
        });
    }

    public TimeSpan Lockout => TimeSpan.FromMinutes(options.LockoutMinutes);

    public bool IsLockedOut(string client) =>
        failures.TryGetValue(client, out FailureCount? count) && count!.Value >= options.FailedCodesAllowed;

    public void RecordFailure(string client)
    {
        // The count starts when the first wrong code arrives and is forgotten a lockout later.
        var count = failures.GetOrCreate(client, entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = Lockout;
            entry.Size = 1;
            return new FailureCount();
        });
        if (count is not null) Interlocked.Increment(ref count.Value);
    }

    public bool TryGetTable(string code, out SessionDocument? document) => tables.TryGetValue(code, out document);

    public void Remember(string code, SessionDocument document) =>
        tables.Set(code, document, new MemoryCacheEntryOptions { AbsoluteExpirationRelativeToNow = CacheFor, Size = 1 });

    /// <summary>Drops a remembered table, so a change or a replaced code shows at once.</summary>
    public void Forget(string? code)
    {
        if (code is not null) tables.Remove(code);
    }

    public bool TryStartLookup()
    {
        using var lease = lookups.AttemptAcquire();
        return lease.IsAcquired;
    }

    /// <summary>
    /// Who is asking, for the limits: the caller's address, with IPv6 cut to its /64 (one home or phone
    /// usually has the whole block). Behind Azure App Service the address comes from X-Forwarded-For,
    /// which the forwarded-headers middleware reads when ASPNETCORE_FORWARDEDHEADERS_ENABLED is true.
    /// </summary>
    public static string ClientKey(HttpContext http)
    {
        var address = http.Connection.RemoteIpAddress;
        if (address is null) return "unknown";
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            var bytes = address.GetAddressBytes();
            Array.Clear(bytes, 8, 8);
            address = new IPAddress(bytes);
        }
        return address.ToString();
    }

    public void Dispose()
    {
        failures.Dispose();
        tables.Dispose();
        lookups.Dispose();
    }

    private sealed class FailureCount
    {
        public int Value;
    }
}

public static class GuestEndpoints
{
    public const string RateLimitPolicy = "guests";

    public static void AddGuestAccess(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<GuestOptions>(configuration.GetSection(GuestOptions.Section));
        services.AddSingleton<GuestGuard>();
        var perMinute = configuration.GetSection(GuestOptions.Section).Get<GuestOptions>()?.RequestsPerMinute ?? new GuestOptions().RequestsPerMinute;
        services.AddRateLimiter(o =>
        {
            o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            o.OnRejected = (context, _) =>
            {
                context.HttpContext.Response.Headers.RetryAfter = "60";
                return ValueTask.CompletedTask;
            };
            o.AddPolicy(RateLimitPolicy, http => RateLimitPartition.GetSlidingWindowLimiter(GuestGuard.ClientKey(http),
                _ => new SlidingWindowRateLimiterOptions
                {
                    PermitLimit = Math.Max(1, perMinute),
                    Window = TimeSpan.FromMinutes(1),
                    SegmentsPerWindow = 6,
                    QueueLimit = 0,
                }));
        });
    }

    public static void MapGuestEndpoints(this IEndpointRouteBuilder app)
    {
        // The table behind a share code. No sign-in, so: limited per address, wrong codes counted, read only,
        // and nothing about who keeps the table. Unknown, replaced and expired codes all get the same 404.
        app.MapGet("/api/watch/{code}", async (string code, HttpContext http, ISessionStore store, GuestGuard guard,
            IOptions<GuestOptions> options, TimeProvider clock, ILogger<GuestGuard> log, CancellationToken ct) =>
        {
            var client = GuestGuard.ClientKey(http);
            if (guard.IsLockedOut(client))
            {
                http.Response.Headers.RetryAfter = ((int)guard.Lockout.TotalSeconds).ToString();
                return Results.Problem("Too many wrong codes. Wait a while and try again.", statusCode: StatusCodes.Status429TooManyRequests);
            }

            var normalized = ShareCodes.Normalize(code);
            SessionDocument? document = null;
            if (normalized is not null && !guard.TryGetTable(normalized, out document))
            {
                if (!guard.TryStartLookup())
                {
                    http.Response.Headers.RetryAfter = "30";
                    return Results.Problem("The server is busy. Try again shortly.", statusCode: StatusCodes.Status503ServiceUnavailable);
                }
                document = await store.FindByShareCodeAsync(normalized, ct);
                if (document is not null) guard.Remember(normalized, document);
            }

            var fresh = document is not null && clock.GetUtcNow() - document.UpdatedAt <= TimeSpan.FromHours(options.Value.ViewHours);
            if (document is null || document.ShareCode != normalized || !fresh)
            {
                guard.RecordFailure(client);
                if (guard.IsLockedOut(client)) log.LogWarning("Guest access shut out for {Client} after too many wrong codes.", client);
                return Results.Problem("No table has that code, or it has been changed.", statusCode: StatusCodes.Status404NotFound);
            }

            var etag = $"\"{document.UpdatedAt.UtcTicks:x}\"";
            http.Response.Headers.ETag = etag;
            http.Response.Headers.CacheControl = "no-cache";
            if (http.Request.Headers.IfNoneMatch.Contains(etag)) return Results.StatusCode(StatusCodes.Status304NotModified);

            // A stand-in id, the same for every guest of this code: the real one stays with signed-in users.
            return Results.Ok(new GuestTable(document.Snapshot with { Id = GuestId(normalized!) }, document.UpdatedAt));
        }).RequireRateLimiting(RateLimitPolicy);
    }

    private static Guid GuestId(string code) => new(SHA256.HashData(Encoding.UTF8.GetBytes("guest:" + code)).AsSpan(0, 16));
}
