using System.Threading.RateLimiting;
using MahjongSessionKeeper.Api.Sessions;
using MahjongSessionKeeper.Domain.Tournaments;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace MahjongSessionKeeper.Api.Tournaments;

/// <summary>
/// Tournaments. The organizer holds the keeper key it was made with; judges hold the judge code (<see cref="JudgeHeader"/>);
/// players are known by the guest key of the phone they entered on (<see cref="TableSeats.Header"/>); anyone with the
/// tournament's code, which is on the big screen, can look.
/// </summary>
public static class TournamentEndpoints
{
    public const string JudgeHeader = "X-Judge-Code";

    /// <summary>
    /// The tag of the copy the caller holds, in place of If-None-Match: with that one, browsers ask leave (an OPTIONS
    /// request) before every single request to another site, however long they were told to remember the answer.
    /// </summary>
    public const string HaveHeader = "X-Have";
    public const string RateLimitPolicy = "tournaments";
    private const long MaxBodyBytes = 64 * 1024;

    public static void AddTournaments(this IServiceCollection services, IConfiguration configuration, bool cosmos)
    {
        services.Configure<TournamentOptions>(configuration.GetSection(TournamentOptions.Section));
        if (cosmos) services.AddSingleton<ITournamentStore, CosmosTournamentStore>();
        else services.AddSingleton<ITournamentStore, FileTournamentStore>();
        services.AddSingleton<TournamentLimits>();
        services.AddSingleton<TournamentService>();
        services.AddSingleton<Once>();
        services.AddSingleton<WebPush>();
        // The addresses come from phones: a redirect could lead anywhere.
        services.AddHttpClient(WebPush.Client, c => c.Timeout = TimeSpan.FromSeconds(10))
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false });
        var perMinute = configuration.GetSection(TournamentOptions.Section).Get<TournamentOptions>()?.RequestsPerMinute ?? new TournamentOptions().RequestsPerMinute;
        services.AddRateLimiter(o => o.AddPolicy(RateLimitPolicy, http => RateLimitPartition.GetSlidingWindowLimiter(GuestGuard.ClientKey(http),
            _ => new SlidingWindowRateLimiterOptions { PermitLimit = Math.Max(1, perMinute), Window = TimeSpan.FromMinutes(1), SegmentsPerWindow = 6, QueueLimit = 0 })));
    }

    public static void MapTournamentEndpoints(this IEndpointRouteBuilder app)
    {
        // ---- The organizer ----

        var mine = app.MapGroup("/api/tournaments").RequireRateLimiting(RateLimitPolicy).AddEndpointFilter(Answer).WithMetadata(new RequestSizeLimitAttribute(MaxBodyBytes));

        mine.MapGet("/", async (HttpContext http, TournamentService tournaments, CancellationToken ct) =>
        {
            if (KeeperKeys.OwnerOf(http) is not { } owner) return NoKey();
            var now = tournaments.Now;
            return Results.Ok((await tournaments.ListAsync(owner, http, ct)).Where(d => !d.IsExpired(now)).Select(d => new TournamentSummary(d.Id,
                d.Snapshot.Tournament.Name, d.TournamentCode, d.UpdatedAt, d.Snapshot.Tournament.Entrants.Count, d.Snapshot.Tournament.Rounds.Count,
                d.Snapshot.Tournament.IsOver)).ToList());
        });

        mine.MapPut("/{id:guid}", async (Guid id, [FromBody] TournamentSetup setup, HttpContext http, TournamentService tournaments,
            KeeperGuard limits, ITurnstile turnstile, IOptions<KeeperOptions> options, CancellationToken ct) =>
        {
            if (KeeperKeys.OwnerOf(http) is not { } owner) return NoKey();
            // As for a new game: a person's browser behind it when Turnstile is set up, and only so many an hour.
            if (turnstile.IsEnabled && !await turnstile.VerifyAsync(http.Request.Headers[CloudflareTurnstile.Header].ToString(), CloudflareTurnstile.RemoteIp(http), ct))
                return Results.Problem("Confirm you're a person to save a new game, then try again.", statusCode: StatusCodes.Status428PreconditionRequired);
            switch (limits.TryStartTournament(GuestGuard.LockoutKey(http)))
            {
                case KeeperGuard.Verdict.TooMany: return TooMany(http, "Too many new tournaments from here. Try again later.");
                case KeeperGuard.Verdict.Busy: return Busy(http);
            }
            return Results.Ok(await ViewAsync(await tournaments.CreateAsync(id, owner, setup, options.Value.KeepDays * 24 * 60 * 60), tournaments, ct));
        });

        mine.MapGet("/{id:guid}", async (Guid id, HttpContext http, TournamentService tournaments, CancellationToken ct) =>
        {
            if (KeeperKeys.OwnerOf(http) is not { } owner) return NoKey();
            if (await tournaments.GetAsync(id, ct, http) is not { } d || d.OrganizerKeyHash != owner) return Results.NotFound();
            return Unchanged(http, d.UpdatedAt.UtcTicks, await tournaments.TablesChangedAsync(d.Snapshot.Tournament, ct)) ?? Results.Ok(await ViewAsync(d, tournaments, ct));
        });

        mine.MapPost("/{id:guid}", async (Guid id, [FromBody] OrganizerCommand command, HttpContext http, TournamentService tournaments, Once once, CancellationToken ct) =>
        {
            if (KeeperKeys.OwnerOf(http) is not { } owner) return NoKey();
            TournamentDocument? d = null;
            if (!await once.RunAsync(http, owner, async () => d = await tournaments.CommandAsync(id, owner, command, http)))
                d = await tournaments.GetAsync(id, ct, http) is { } now && now.OrganizerKeyHash == owner ? now : null;
            return d is null ? Results.NotFound() : Results.Ok(await ViewAsync(d, tournaments, ct));
        });

        mine.MapDelete("/{id:guid}", async (Guid id, HttpContext http, TournamentService tournaments, CancellationToken ct) =>
        {
            if (KeeperKeys.OwnerOf(http) is not { } owner) return NoKey();
            await tournaments.DeleteAsync(id, owner, http);
            return Results.NoContent();
        });

        // ---- Everyone else ----

        var open = app.MapGroup("/api/tournament").RequireRateLimiting(RateLimitPolicy).AddEndpointFilter(Answer).WithMetadata(new RequestSizeLimitAttribute(MaxBodyBytes));

        // Any code goes in here: the tournament's (with a nickname to enter), a player's own, or the judges'.
        open.MapPost("/enter", async ([FromBody] EntryRequest entry, HttpContext http, TournamentService tournaments, CancellationToken ct) =>
        {
            if (TableSeats.GuestOf(http) is not { } phone) return NoGuestKey();
            if (await tournaments.FindAsync(entry.Code, http, ct) is not { } d) return NoSuchCode();
            var code = ShareCodes.Normalize(entry.Code)!;
            IResult As(EntryKind kind) => Results.Ok(new EntryAnswer(kind, d.TournamentCode, d.Snapshot.Tournament.Name));

            if (code == d.JudgeCode) return As(EntryKind.Judge);
            if (d.Snapshot.Tournament.Players.Any(p => p.Code == code || p.UsedCode == code))
            {
                await tournaments.EnterAsync(d.Id, http, t => tournaments.UseCode(t, code, phone));
                return As(EntryKind.Player);
            }
            if (entry.Name is null)
                return As(d.Snapshot.Tournament.Players.Any(p => p.Phone == phone) ? EntryKind.Player : EntryKind.Tournament);
            var after = await tournaments.EnterAsync(d.Id, http, t => tournaments.Join(t, entry.Name, phone));
            // Not a player yet where the organizer lets each one in.
            return As(after?.Snapshot.Tournament.Players.Any(p => p.Phone == phone) == true ? EntryKind.Player : EntryKind.Tournament);
        });

        open.MapGet("/{code}", async (string code, HttpContext http, TournamentService tournaments, bool? live, bool? changes, CancellationToken ct) =>
        {
            if (await FindOpenAsync(code, http, tournaments, ct) is not { } d) return NoSuchCode();
            var t = d.Snapshot.Tournament;
            var phone = TableSeats.GuestOf(http);
            var me = phone is null ? null : t.Players.FirstOrDefault(p => p.Phone == phone);
            var table = me is null || t.Current?.TableOf(me.Id) is not { } at ? null : await tournaments.GetTableAsync(at.SessionId, ct);
            var judge = tournaments.IsJudge(http, d);
            var all = live == true;
            var tag = Unchanged(http, d.UpdatedAt.UtcTicks, table?.UpdatedAt.UtcTicks ?? 0, all ? await tournaments.TablesChangedAsync(t, ct) : 0, me?.Id ?? 0, judge ? 1 : 0);
            if (tag is not null) return tag;
            // With ?changes=true, what the caller's copy already has right is left out: most news is a score at some other table.
            var held = changes == true ? Held(http) : [];
            var samePhone = held.Length == 5 && held[3] == (me?.Id ?? 0) && held[4] == (judge ? 1 : 0); // a judge's copy holds more
            var sameTournament = samePhone && held[0] == d.UpdatedAt.UtcTicks;
            var sameTable = samePhone && table is not null && held[1] == table.UpdatedAt.UtcTicks;

            bool? tenpai = null;
            if (table is not null)
            {
                var seat = t.Current!.TableOf(me!.Id)!.Seats.ToList().IndexOf(me.Id);
                tenpai = table.Calls?.LastOrDefault(c => c.Kind == TableCallKind.Tenpai && c.Seat == seat && c.Hand == table.Snapshot.Hands.Count)?.Ready;
            }
            return Results.Ok(new TournamentView(d.TournamentCode, sameTournament ? null! : t.Public(penalties: judge), tournaments.Now, me?.Id, me?.Code,
                table is null || sameTable ? null : table.Snapshot with { Id = GuestEndpoints.GuestId(table.ShareCode!) }, tenpai, judge,
                all ? await tournaments.LiveAsync(t, ct, penalties: judge) : null, all ? await tournaments.HandsToShowAsync(t, ct) : null, sameTournament, sameTable,
                phone is null ? null : t.Waiting.FirstOrDefault(w => w.Phone == phone)?.Name));
        });

        // The organizer's logo, for the big screen. As text, so that no address here serves a picture.
        open.MapGet("/{code}/logo", async (string code, HttpContext http, TournamentService tournaments, CancellationToken ct) =>
        {
            if (await FindOpenAsync(code, http, tournaments, ct) is not { } d) return NoSuchCode();
            http.Response.Headers.CacheControl = "no-store";
            return await tournaments.LogoAsync(d, http, ct) is { } data ? Results.Ok(new LogoAnswer(data)) : Results.Problem("This tournament has no logo.", statusCode: StatusCodes.Status404NotFound);
        });

        // A player declares something at their own table: recorded at once.
        open.MapPost("/{code}/call", async (string code, [FromBody] PlayerCall call, HttpContext http, TournamentService tournaments, Once once, CancellationToken ct) =>
        {
            if (TableSeats.GuestOf(http) is not { } phone) return NoGuestKey();
            if (await FindOpenAsync(code, http, tournaments, ct) is not { } d) return NoSuchCode();
            if (d.Snapshot.Tournament.Players.FirstOrDefault(p => p.Phone == phone) is not { } player)
                return Results.Problem("This phone isn't playing in the tournament. Enter your own code first.", statusCode: StatusCodes.Status403Forbidden);
            await once.RunAsync(http, phone, () => tournaments.ChangeTableAsync(d.Id, round => round.TableOf(player.Id),
                (document, table) => TableRules.Apply(document, table.Seats.ToList().IndexOf(player.Id), call, tournaments.Now), phone));
            return Results.NoContent();
        });

        // A judge (or the organizer) corrects a table.
        open.MapPost("/{code}/tables/{number:int}/judge", async (string code, int number, [FromBody] JudgeCall call, HttpContext http,
            TournamentService tournaments, Once once, CancellationToken ct) =>
        {
            if (await FindOpenAsync(code, http, tournaments, ct) is not { } d) return NoSuchCode();
            if (!tournaments.IsJudge(http, d)) return NotAJudge();
            await once.RunAsync(http, $"judge:{d.Id}", () => tournaments.ChangeTableAsync(d.Id, round => round.Tables.FirstOrDefault(t => t.Number == number),
                (document, _) => TableRules.Apply(document, call, tournaments.Now)));
            return Results.NoContent();
        });

        // Notifications for a judge's phone, which reach it while it is locked too.
        open.MapGet("/{code}/alerts", async (string code, HttpContext http, TournamentService tournaments, WebPush push, CancellationToken ct) =>
            await FindOpenAsync(code, http, tournaments, ct) is not { } d ? NoSuchCode()
            : tournaments.IsJudge(http, d) ? Results.Ok(new AlertKey(await push.PublicKeyAsync())) : NotAJudge());

        open.MapPost("/{code}/alerts", async (string code, [FromBody] AlertRequest request, HttpContext http, TournamentService tournaments, CancellationToken ct) =>
        {
            if (await FindOpenAsync(code, http, tournaments, ct) is not { } d) return NoSuchCode();
            if (!tournaments.IsJudge(http, d)) return NotAJudge();
            var language = request.Language is { Length: <= 10 } l ? l : "English";
            var phone = new JudgePhone(request.Endpoint ?? "", request.P256dh ?? "", request.Auth ?? "", language, KeeperKeys.OwnerOf(http) == d.OrganizerKeyHash);
            await tournaments.SetJudgePhoneAsync(d.Id, phone, request.On);
            if (request is { On: true, Try: true }) await tournaments.TryJudgePhoneAsync(d, phone);
            return Results.NoContent();
        });
    }

    private static IResult NotAJudge() => Results.Problem("Only a judge can do that.", statusCode: StatusCodes.Status403Forbidden);

    /// <summary>The tournament with this code of its own: a player's or judge's code in the address isn't one.</summary>
    private static async Task<TournamentDocument?> FindOpenAsync(string code, HttpContext http, TournamentService tournaments, CancellationToken ct) =>
        await tournaments.FindAsync(code, http, ct) is { } d && d.TournamentCode == ShareCodes.Normalize(code) ? d : null;

    private static async Task<OrganizerView> ViewAsync(TournamentDocument d, TournamentService tournaments, CancellationToken ct)
    {
        var t = d.Snapshot.Tournament;
        // The organizer hands the players' codes out; the phones' keys stay here all the same.
        var shown = t.Public(penalties: true) with { Players = [.. t.Players.Select(p => p with { UsedCode = null, Phone = p.Phone is null ? null : "yes" })], Waiting = [.. t.Waiting.Select(w => w with { Phone = "" })] };
        return new OrganizerView(d.Id, d.TournamentCode, d.JudgeCode, shown, tournaments.Now, d.ExpiresAt, await tournaments.LiveAsync(t, ct, penalties: true));
    }

    /// <summary>Tags the answer by what it is made from; an answer without content when the caller already has it, otherwise null.</summary>
    private static IResult? Unchanged(HttpContext http, params long[] parts)
    {
        var etag = $"\"{string.Join('-', parts.Select(p => p.ToString("x")))}\"";
        http.Response.Headers.ETag = etag;
        http.Response.Headers.CacheControl = "no-store"; // the app keeps its own copy
        return http.Request.Headers[HaveHeader] == etag ? Results.NoContent() : null;
    }

    /// <summary>The parts of the tag the caller sent, as <see cref="Unchanged"/> made it; empty when it isn't one.</summary>
    private static long[] Held(HttpContext http)
    {
        var parts = http.Request.Headers[HaveHeader].ToString().Trim('"').Split('-');
        var held = new long[parts.Length];
        for (var i = 0; i < parts.Length; i++)
            if (!long.TryParse(parts[i], System.Globalization.NumberStyles.AllowHexSpecifier, null, out held[i])) return [];
        return held;
    }

    /// <summary>Turns refusals into answers the apps can show.</summary>
    internal static async ValueTask<object?> Answer(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        try
        {
            return await next(context);
        }
        catch (InvalidOperationException e)
        {
            return Results.Problem(e.Message, statusCode: StatusCodes.Status409Conflict);
        }
        catch (FormatException e)
        {
            return Results.Problem(e.Message, statusCode: StatusCodes.Status400BadRequest);
        }
        catch (TournamentLimits.TooManyException e)
        {
            return TooMany(context.HttpContext, e.Message);
        }
        catch (TournamentLimits.BusyException)
        {
            return Busy(context.HttpContext);
        }
        catch (TournamentService.LockedOutException)
        {
            return TooMany(context.HttpContext, "Too many wrong codes. Wait a while and try again.");
        }
    }

    private static IResult Busy(HttpContext http)
    {
        http.Response.Headers.RetryAfter = "30";
        return Results.Problem("The server is busy. Try again shortly.", statusCode: StatusCodes.Status503ServiceUnavailable);
    }

    private static IResult TooMany(HttpContext http, string message)
    {
        http.Response.Headers.RetryAfter = "60";
        return Results.Problem(message, statusCode: StatusCodes.Status429TooManyRequests);
    }

    private static IResult NoSuchCode() => Results.Problem("No tournament has that code. Check it with the organizer.", statusCode: StatusCodes.Status404NotFound);

    private static IResult NoKey() => Results.Problem("A keeper key is needed (the X-Keeper-Key header).", statusCode: StatusCodes.Status401Unauthorized);

    private static IResult NoGuestKey() => Results.Problem("A guest key is needed (the X-Guest-Key header).", statusCode: StatusCodes.Status401Unauthorized);
}
