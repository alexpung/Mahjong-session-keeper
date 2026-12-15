using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using MahjongSessionKeeper.Domain.Sessions;

namespace MahjongSessionKeeper.App.Services;

public sealed record SessionSummaryDto(
    Guid Id, string OwnerName, bool Mine, DateTimeOffset UpdatedAt, DateTimeOffset StartedAt,
    IReadOnlyList<string> Players, int HandsPlayed, bool IsOver);

public sealed record SessionDocumentDto(Guid Id, string OwnerName, DateTimeOffset UpdatedAt, SessionSnapshot Snapshot, string? ShareCode = null);

/// <summary>A table as a guest sees it through its share code.</summary>
public sealed record GuestTableDto(SessionSnapshot Snapshot, DateTimeOffset UpdatedAt);

/// <summary>A call to the API failed; <see cref="Exception.Message"/> is fit to show.</summary>
public sealed class ApiException(string message, HttpStatusCode? status = null) : Exception(message)
{
    public HttpStatusCode? Status { get; } = status;

    /// <summary>Worth trying again later: no answer, or a server-side failure.</summary>
    public bool IsTransient => Status is null or >= HttpStatusCode.InternalServerError or HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests;
}

/// <summary>Calls the score-sharing API with the signed-in account's token.</summary>
public sealed class ApiClient(ApiOptions options, Account account)
{
    private static readonly JsonSerializerOptions Json = SessionSnapshot.JsonOptions;

    private HttpClient? http;

    private HttpClient Http => http ??= new HttpClient { BaseAddress = options.BaseUri, Timeout = TimeSpan.FromSeconds(30) };

    public Task<List<SessionSummaryDto>> ListSessionsAsync(CancellationToken ct = default) =>
        SendAsync<List<SessionSummaryDto>>(new HttpRequestMessage(HttpMethod.Get, "api/sessions"), ct)!;

    public Task<SessionDocumentDto> GetSessionAsync(Guid id, CancellationToken ct = default) =>
        SendAsync<SessionDocumentDto>(new HttpRequestMessage(HttpMethod.Get, $"api/sessions/{id}"), ct)!;

    /// <summary>Saves the session; returns the code guests can watch it with.</summary>
    public async Task<string?> SaveSessionAsync(SessionSnapshot snapshot, CancellationToken ct = default)
    {
        var body = await SendAsync<JsonElement>(new HttpRequestMessage(HttpMethod.Put, $"api/sessions/{snapshot.Id}")
        {
            Content = JsonContent.Create(snapshot, options: Json),
        }, ct);
        return ShareCodeOf(body);
    }

    /// <summary>Replaces the session's share code; the old one stops working.</summary>
    public async Task<string?> NewShareCodeAsync(Guid id, CancellationToken ct = default) =>
        ShareCodeOf(await SendAsync<JsonElement>(new HttpRequestMessage(HttpMethod.Post, $"api/sessions/{id}/share-code"), ct));

    private static string? ShareCodeOf(JsonElement body) =>
        body.ValueKind == JsonValueKind.Object && body.TryGetProperty("shareCode", out var code) ? code.GetString() : null;

    /// <summary>
    /// The table behind a share code, without signing in. Returns null for the table when it hasn't changed
    /// since <paramref name="etag"/>. Throws with the status for an unknown code (404) or too many tries (429).
    /// </summary>
    public async Task<(GuestTableDto? Table, string? ETag)> WatchAsync(string code, string? etag, CancellationToken ct = default)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, $"api/watch/{Uri.EscapeDataString(code)}");
        if (etag is not null) request.Headers.TryAddWithoutValidation("If-None-Match", etag);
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

    /// <summary>Exchanges a Google sign-in credential for an API token.</summary>
    public async Task<(string Token, DateTimeOffset ExpiresAt)> SignInAsync(string googleCredential, CancellationToken ct = default)
    {
        var response = await Http.SendAsync(new HttpRequestMessage(HttpMethod.Post, "api/auth/google")
        {
            Content = JsonContent.Create(new { credential = googleCredential }),
        }, ct);
        var body = await ReadAsync<JsonElement>(response, ct);
        return (body.GetProperty("accessToken").GetString()!, DateTimeOffset.UtcNow.AddSeconds(body.GetProperty("expiresIn").GetInt64()));
    }

    public async Task<(string Email, string Name)> MeAsync(CancellationToken ct = default)
    {
        var body = await SendAsync<JsonElement>(new HttpRequestMessage(HttpMethod.Get, "api/me"), ct);
        return (body.GetProperty("email").GetString()!, body.GetProperty("name").GetString()!);
    }

    private async Task<T> SendAsync<T>(HttpRequestMessage request, CancellationToken ct)
    {
        if (account.Token is not { } token) throw new ApiException("Sign in first.", HttpStatusCode.Unauthorized);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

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

        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            await account.SignOutAsync("Your sign-in has expired. Sign in again.");
            throw new ApiException("Your sign-in has expired. Sign in again.", response.StatusCode);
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
        if (typeof(T) == typeof(JsonElement) && response.Content.Headers.ContentLength == 0) return default!;
        return (await response.Content.ReadFromJsonAsync<T>(Json, ct))!;
    }
}
