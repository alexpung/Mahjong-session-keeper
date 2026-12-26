using System.Security.Cryptography;
using System.Text;
using MahjongSessionKeeper.Api.Sessions;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace MahjongSessionKeeper.Api.Tournaments;

public sealed class OwnerOptions
{
    public const string Section = "Owner";

    /// <summary>
    /// The key of whoever runs this server, to delete any tournament with: 24 letters and digits, as the app's /owner page
    /// makes them. Empty, or anything else, and nobody can.
    /// </summary>
    public string Key { get; set; } = "";
}

/// <summary>
/// For whoever runs the server: anyone can make a tournament, with any names in it, so somebody must be able to take one down.
/// </summary>
public static class OwnerEndpoints
{
    public const string Header = "X-Owner-Key";
    private const int WrongKeysAllowed = 10;
    private static readonly TimeSpan Lockout = TimeSpan.FromMinutes(15);

    /// <summary>The wrong keys each address tried.</summary>
    private sealed class WrongKeys : IDisposable
    {
        public readonly MemoryCache Tried = new(new MemoryCacheOptions { SizeLimit = 50_000 });
        public void Dispose() => Tried.Dispose();
    }

    private sealed class Count
    {
        public int Value;
    }

    public static void AddOwner(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<OwnerOptions>(configuration.GetSection(OwnerOptions.Section));
        services.AddSingleton<WrongKeys>();
    }

    public static void MapOwner(this IEndpointRouteBuilder app) =>
        app.MapDelete("/api/owner/tournaments/{code}", async (string code, HttpContext http, IOptions<OwnerOptions> options, WrongKeys wrong,
            TournamentService tournaments, ILogger<TournamentService> log, CancellationToken ct) =>
        {
            if (KeeperKeys.Normalize(options.Value.Key) is not { } key)
                return Results.Problem("No owner key is set on the score server.", statusCode: StatusCodes.Status404NotFound);

            var client = GuestGuard.LockoutKey(http);
            var tried = wrong.Tried.GetOrCreate(client, entry =>
            {
                entry.AbsoluteExpirationRelativeToNow = Lockout;
                entry.Size = 1;
                return new Count();
            });
            if (tried is null || Volatile.Read(ref tried.Value) >= WrongKeysAllowed)
            {
                http.Response.Headers.RetryAfter = ((int)Lockout.TotalSeconds).ToString();
                return Results.Problem("Too many wrong keys. Wait a while, then try again.", statusCode: StatusCodes.Status429TooManyRequests);
            }
            var given = KeeperKeys.Normalize(http.Request.Headers[Header].ToString()) ?? "";
            if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(given), Encoding.ASCII.GetBytes(key)))
            {
                Interlocked.Increment(ref tried.Value);
                log.LogWarning("Wrong owner key."); // The lockout above counts by address, in memory; the log leaves the address out.
                return Results.Problem("That isn't the owner key.", statusCode: StatusCodes.Status403Forbidden);
            }

            if (await tournaments.FindAsync(code, http, ct) is not { } d || d.TournamentCode != ShareCodes.Normalize(code))
                return Results.Problem("No tournament has that code. Check it with the organizer.", statusCode: StatusCodes.Status404NotFound);
            await tournaments.TakeDownAsync(d.Id);
            log.LogInformation("The owner deleted tournament {Id}.", d.Id);
            return Results.NoContent();
        }).RequireRateLimiting(TournamentEndpoints.RateLimitPolicy).AddEndpointFilter(TournamentEndpoints.Answer);
}
