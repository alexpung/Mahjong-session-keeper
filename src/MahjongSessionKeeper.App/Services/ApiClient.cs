using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MahjongSessionKeeper.Domain.Sessions;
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
    bool RiichiSent = false, bool WinSent = false, bool? TenpaiSent = null);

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
    public async Task<SavedDto> SaveSessionAsync(SessionSnapshot snapshot, CancellationToken ct = default)
    {
        HttpRequestMessage Put(string? token)
        {
            var request = new HttpRequestMessage(HttpMethod.Put, $"api/sessions/{snapshot.Id}") { Content = JsonContent.Create(snapshot, options: Json) };
            if (token is not null) request.Headers.TryAddWithoutValidation("X-Turnstile-Token", token);
            return request;
        }

        try
        {
            return await SendAsync<SavedDto>(Put(null), ct);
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
            return await SendAsync<SavedDto>(Put(token), ct);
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
