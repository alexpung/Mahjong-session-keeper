using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MahjongSessionKeeper.Domain.Sessions;
using MahjongSessionKeeper.Domain.Tournaments;
using Microsoft.JSInterop;

namespace MahjongSessionKeeper.App.Services;

/// <summary>A game in the cloud, as listed for its key.</summary>
public sealed record SessionSummaryDto(
    Guid Id, DateTimeOffset UpdatedAt, DateTimeOffset ExpiresAt, DateTimeOffset StartedAt,
    IReadOnlyList<string> Players, int HandsPlayed, bool IsOver);

/// <summary>A game in the cloud, read back with its key.</summary>
public sealed record KeptSessionDto(Guid Id, DateTimeOffset UpdatedAt, DateTimeOffset ExpiresAt, SessionSnapshot Snapshot, string? ShareCode = null);

/// <summary>What a save answers: the code guests watch with, and when the cloud copy expires.</summary>
public sealed record SavedDto(string? ShareCode, DateTimeOffset ExpiresAt);

/// <summary>
/// A table as a guest sees it through its share code: which seats are claimed, the seat this phone holds, and
/// whether its riichi or win is waiting for the scorekeeper's phone, and its answer (ready or not) at a draw.
/// </summary>
public sealed record GuestTableDto(SessionSnapshot Snapshot, DateTimeOffset UpdatedAt, IReadOnlyList<bool>? Taken = null, int? MySeat = null,
    bool RiichiSent = false, bool WinSent = false, bool? TenpaiSent = null, bool Tournament = false);

public enum TableCallKind { Riichi, Win, Tenpai }

/// <summary>A riichi, a win or an answer at a draw, declared from a player's phone and waiting to be recorded.</summary>
public sealed record TableCallDto(Guid Id, int Seat, int Hand, DateTimeOffset At, TableCallKind Kind = TableCallKind.Riichi,
    WinDeclaration? Win = null, bool Ready = false);

/// <summary>The seats claimed at a table and what players declared, as the scorekeeper's phone reads them.</summary>
public sealed record TableStateDto(IReadOnlyList<bool> Taken, IReadOnlyList<TableCallDto> Calls);

/// <summary>A call to the API failed; <see cref="Exception.Message"/> is fit to show.</summary>
public sealed class ApiException(string message, HttpStatusCode? status = null) : Exception(message)
{
    public HttpStatusCode? Status { get; } = status;

    /// <summary>Worth trying again later: no answer, or a server-side failure.</summary>
    public bool IsTransient => Status is null or >= HttpStatusCode.InternalServerError or HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests;
}

/// <summary>Calls the score-sharing API with this phone's keeper key.</summary>
public sealed class ApiClient(ApiOptions options, Account account, IJSRuntime js)
{
    private static readonly JsonSerializerOptions Json = SessionSnapshot.JsonOptions;

    private HttpClient? http;

    private HttpClient Http => http ??= new HttpClient { BaseAddress = options.BaseUri, Timeout = TimeSpan.FromSeconds(30) };

    public Task<List<SessionSummaryDto>> ListSessionsAsync(CancellationToken ct = default) =>
        SendAsync<List<SessionSummaryDto>>(new HttpRequestMessage(HttpMethod.Get, "api/sessions"), ct)!;

    public Task<KeptSessionDto> GetSessionAsync(Guid id, CancellationToken ct = default) =>
        SendAsync<KeptSessionDto>(new HttpRequestMessage(HttpMethod.Get, $"api/sessions/{id}"), ct)!;

    /// <summary>
    /// Saves the game; returns the code guests can watch it with and when the cloud copy expires. When the server
    /// wants proof that a person is starting a new game (428), gets a Cloudflare Turnstile token and tries once more.
    /// </summary>
    public Task<SavedDto> SaveSessionAsync(SessionSnapshot snapshot, CancellationToken ct = default) =>
        PutAsPersonAsync<SavedDto>($"api/sessions/{snapshot.Id}", snapshot, ct);

    private async Task<T> PutAsPersonAsync<T>(string address, object body, CancellationToken ct)
    {
        HttpRequestMessage Put(string? token)
        {
            var request = new HttpRequestMessage(HttpMethod.Put, address) { Content = JsonContent.Create(body, body.GetType(), options: Json) };
            if (token is not null) request.Headers.TryAddWithoutValidation("X-Turnstile-Token", token);
            return request;
        }

        try
        {
            return await SendAsync<T>(Put(null), ct);
        }
        catch (ApiException e) when (e.Status == HttpStatusCode.PreconditionRequired && !string.IsNullOrWhiteSpace(options.TurnstileSiteKey))
        {
            string token;
            try
            {
                var module = await js.InvokeAsync<IJSObjectReference>("import", ct, "./js/turnstile.js");
                token = await module.InvokeAsync<string>("getToken", ct, options.TurnstileSiteKey);
            }
            catch (JSException)
            {
                throw new ApiException("Couldn't confirm you're a person. Try again.");
            }
            return await SendAsync<T>(Put(token), ct);
        }
    }

    /// <summary>Replaces the game's share code; the old one stops working.</summary>
    public Task<SavedDto> NewShareCodeAsync(Guid id, CancellationToken ct = default) =>
        SendAsync<SavedDto>(new HttpRequestMessage(HttpMethod.Post, $"api/sessions/{id}/share-code"), ct);

    /// <summary>Removes the game from the cloud now.</summary>
    public Task DeleteSessionAsync(Guid id, CancellationToken ct = default) =>
        SendAsync<JsonElement>(new HttpRequestMessage(HttpMethod.Delete, $"api/sessions/{id}"), ct);

    /// <summary>
    /// The table behind a share code, without signing in. Returns null for the table when it hasn't changed
    /// since <paramref name="etag"/>. Throws with the status for an unknown code (404) or too many tries (429).
    /// </summary>
    public async Task<(GuestTableDto? Table, string? ETag)> WatchAsync(string code, string? etag, string? guestKey = null, CancellationToken ct = default)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, $"api/watch/{Uri.EscapeDataString(code)}");
        if (etag is not null) request.Headers.TryAddWithoutValidation("If-None-Match", etag);
        if (guestKey is not null) request.Headers.TryAddWithoutValidation(GuestKeyHeader, guestKey);
        HttpResponseMessage response;
        try
        {
            response = await Http.SendAsync(request, ct);
        }
        catch (HttpRequestException)
        {
            throw new ApiException("Can't reach the score server. Check the connection.");
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new ApiException("The score server took too long to answer.");
        }
        if (response.StatusCode == HttpStatusCode.NotModified) return (null, etag);
        var table = await ReadAsync<GuestTableDto>(response, ct);
        return (table, response.Headers.ETag?.ToString());
    }

    private const string GuestKeyHeader = "X-Guest-Key";

    /// <summary>Claims a seat at the table being watched (null leaves the one held). Throws with the reason when it's taken.</summary>
    public Task ClaimSeatAsync(string code, int? seat, string guestKey, CancellationToken ct = default) =>
        GuestSendAsync(new HttpRequestMessage(HttpMethod.Put, $"api/watch/{Uri.EscapeDataString(code)}/seat")
        {
            Content = JsonContent.Create(new { seat }, options: Json),
        }, guestKey, ct);

    /// <summary>Declares riichi for the seat this phone holds; the scorekeeper's phone records it.</summary>
    public Task DeclareRiichiAsync(string code, string guestKey, CancellationToken ct = default) =>
        GuestSendAsync(new HttpRequestMessage(HttpMethod.Post, $"api/watch/{Uri.EscapeDataString(code)}/riichi"), guestKey, ct);

    /// <summary>Declares a win for the seat this phone holds, in the hand with this number; the scorekeeper's phone records it.</summary>
    public Task DeclareWinAsync(string code, int hand, WinDeclaration win, string guestKey, CancellationToken ct = default) =>
        GuestSendAsync(new HttpRequestMessage(HttpMethod.Post, $"api/watch/{Uri.EscapeDataString(code)}/win")
        {
            Content = JsonContent.Create(new { hand, win }, options: Json),
        }, guestKey, ct);

    /// <summary>Takes a declared win back, while the scorekeeper's phone hasn't recorded it.</summary>
    public Task TakeBackWinAsync(string code, string guestKey, CancellationToken ct = default) =>
        GuestSendAsync(new HttpRequestMessage(HttpMethod.Delete, $"api/watch/{Uri.EscapeDataString(code)}/win"), guestKey, ct);

    /// <summary>Says whether the player was ready, at the draw being called.</summary>
    public Task DeclareTenpaiAsync(string code, int hand, bool ready, string guestKey, CancellationToken ct = default) =>
        GuestSendAsync(new HttpRequestMessage(HttpMethod.Post, $"api/watch/{Uri.EscapeDataString(code)}/tenpai")
        {
            Content = JsonContent.Create(new { hand, ready }, options: Json),
        }, guestKey, ct);

    /// <summary>The seats claimed from guests' phones and what players declared, for the keeper.</summary>
    public Task<TableStateDto> GetTableAsync(Guid id, CancellationToken ct = default) =>
        SendAsync<TableStateDto>(new HttpRequestMessage(HttpMethod.Get, $"api/sessions/{id}/table"), ct);

    /// <summary>Frees a claimed seat.</summary>
    public Task FreeSeatAsync(Guid id, int seat, CancellationToken ct = default) =>
        SendAsync<JsonElement>(new HttpRequestMessage(HttpMethod.Delete, $"api/sessions/{id}/seats/{seat}"), ct);

    // ---- Tournaments ----

    private const string JudgeHeader = "X-Judge-Code";

    /// <summary>The tag of the copy held. Not If-None-Match, which costs an extra request each time (see the server).</summary>
    private const string HaveHeader = "X-Have";

    /// <summary>This phone's tournaments: those made with its keeper key.</summary>
    public Task<List<TournamentSummary>> ListTournamentsAsync(CancellationToken ct = default) =>
        SendAsync<List<TournamentSummary>>(new HttpRequestMessage(HttpMethod.Get, "api/tournaments"), ct);

    public Task<OrganizerView> CreateTournamentAsync(Guid id, TournamentSetup setup, CancellationToken ct = default) =>
        PutAsPersonAsync<OrganizerView>($"api/tournaments/{id}", setup, ct);

    /// <summary>The organizer's view; null when it hasn't changed since <paramref name="etag"/>.</summary>
    public Task<(OrganizerView? View, string? ETag)> GetTournamentAsync(Guid id, string? etag, CancellationToken ct = default) =>
        GetIfChangedAsync<OrganizerView>(new HttpRequestMessage(HttpMethod.Get, $"api/tournaments/{id}"), etag, ct);

    public Task<OrganizerView> RunTournamentAsync(Guid id, OrganizerCommand command, CancellationToken ct = default) =>
        SendAsync<OrganizerView>(new HttpRequestMessage(HttpMethod.Post, $"api/tournaments/{id}") { Content = JsonContent.Create(command, options: Json) }, ct);

    public Task DeleteTournamentAsync(Guid id, CancellationToken ct = default) =>
        SendAsync<JsonElement>(new HttpRequestMessage(HttpMethod.Delete, $"api/tournaments/{id}"), ct);

    /// <summary>Enters any tournament code: the tournament's (with a nickname, to play), the player's own or the judges'.</summary>
    public async Task<EntryAnswer> EnterTournamentAsync(string code, string? name, CancellationToken ct = default)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "api/tournament/enter") { Content = JsonContent.Create(new EntryRequest(code, name), options: Json) };
        return await ReadAsync<EntryAnswer>(await AskAsync(await AsMyselfAsync(request, null), ct), ct);
    }

    /// <summary>A tournament by its code, as this phone may see it; null when it hasn't changed since <paramref name="etag"/>.</summary>
    /// <param name="held">The copy that <paramref name="etag"/> came with: only what changed since is sent.</param>
    public async Task<(TournamentView? View, string? ETag)> WatchTournamentAsync(string code, string? judgeCode, string? etag, TournamentView? held, CancellationToken ct = default)
    {
        var changes = etag is not null && held is not null;
        var (view, tag) = await GetIfChangedAsync<TournamentView>(await AsMyselfAsync(
            new HttpRequestMessage(HttpMethod.Get, $"api/tournament/{Uri.EscapeDataString(code)}?live=true{(changes ? "&changes=true" : "")}"), judgeCode), etag, ct, keeper: false);
        return (changes ? view?.Onto(held!) : view, tag);
    }

    /// <summary>Declares something at this player's table: it is recorded at once.</summary>
    public async Task DeclareAsync(string code, PlayerCall call, CancellationToken ct = default) =>
        await ReadAsync<JsonElement>(await AskAsync(await AsMyselfAsync(new HttpRequestMessage(HttpMethod.Post, $"api/tournament/{Uri.EscapeDataString(code)}/call")
        {
            Content = JsonContent.Create(call, options: Json),
        }, null), ct), ct);

    /// <summary>Corrects a table, as a judge or as the organizer (whose keeper key goes along when there is no judge code).</summary>
    public async Task JudgeAsync(string code, int table, JudgeCall call, string? judgeCode, CancellationToken ct = default)
    {
        var request = await AsMyselfAsync(new HttpRequestMessage(HttpMethod.Post, $"api/tournament/{Uri.EscapeDataString(code)}/tables/{table}/judge")
        {
            Content = JsonContent.Create(call, options: Json),
        }, judgeCode);
        if (judgeCode is null && account.Key is { } key) request.Headers.TryAddWithoutValidation("X-Keeper-Key", key);
        await ReadAsync<JsonElement>(await AskAsync(request, ct), ct);
    }

    private async Task<HttpRequestMessage> AsMyselfAsync(HttpRequestMessage request, string? judgeCode)
    {
        request.Headers.TryAddWithoutValidation(GuestKeyHeader, await account.GuestKeyAsync());
        if (judgeCode is not null) request.Headers.TryAddWithoutValidation(JudgeHeader, judgeCode);
        return request;
    }

    private async Task<(T?, string?)> GetIfChangedAsync<T>(HttpRequestMessage request, string? etag, CancellationToken ct, bool keeper = true) where T : class
    {
        if (keeper)
        {
            if (account.Key is not { } key) throw new ApiException("The score server isn't set up for this site.", HttpStatusCode.Unauthorized);
            request.Headers.TryAddWithoutValidation("X-Keeper-Key", key);
        }
        if (etag is not null) request.Headers.TryAddWithoutValidation(HaveHeader, etag);
        var response = await AskAsync(request, ct);
        if (response.StatusCode == HttpStatusCode.NoContent) return (null, etag);
        return (await ReadAsync<T>(response, ct), response.Headers.ETag?.ToString());
    }

    private async Task<HttpResponseMessage> AskAsync(HttpRequestMessage request, CancellationToken ct)
    {
        try
        {
            return await Http.SendAsync(request, ct);
        }
        catch (HttpRequestException)
        {
            throw new ApiException("Can't reach the score server. Check the connection.");
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new ApiException("The score server took too long to answer.");
        }
    }

    private async Task GuestSendAsync(HttpRequestMessage request, string guestKey, CancellationToken ct)
    {
        request.Headers.TryAddWithoutValidation(GuestKeyHeader, guestKey);
        HttpResponseMessage response;
        try
        {
            response = await Http.SendAsync(request, ct);
        }
        catch (HttpRequestException)
        {
            throw new ApiException("Can't reach the score server. Check the connection.");
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new ApiException("The score server took too long to answer.");
        }
        await ReadAsync<JsonElement>(response, ct);
    }

    private async Task<T> SendAsync<T>(HttpRequestMessage request, CancellationToken ct)
    {
        if (account.Key is not { } key) throw new ApiException("The score server isn't set up for this site.", HttpStatusCode.Unauthorized);
        request.Headers.TryAddWithoutValidation("X-Keeper-Key", key);

        HttpResponseMessage response;
        try
        {
            response = await Http.SendAsync(request, ct);
        }
        catch (HttpRequestException)
        {
            throw new ApiException("Can't reach the score server. Check the connection.");
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new ApiException("The score server took too long to answer.");
        }
        return await ReadAsync<T>(response, ct);
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, CancellationToken ct)
    {
        if (!response.IsSuccessStatusCode)
        {
            var message = $"The score server answered {(int)response.StatusCode}.";
            try
            {
                var problem = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
                if (problem.TryGetProperty("detail", out var detail) && detail.GetString() is { Length: > 0 } text) message = text;
            }
            catch (Exception e) when (e is JsonException or NotSupportedException) { }
            throw new ApiException(message, response.StatusCode);
        }
        if (typeof(T) == typeof(JsonElement) && (response.StatusCode == HttpStatusCode.NoContent || response.Content.Headers.ContentLength == 0)) return default!;
        return (await response.Content.ReadFromJsonAsync<T>(Json, ct))!;
    }
}
