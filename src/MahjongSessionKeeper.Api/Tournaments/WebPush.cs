using System.Buffers.Binary;
using System.Buffers.Text;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace MahjongSessionKeeper.Api.Tournaments;

/// <summary>
/// Notifications that reach a phone while the page is closed (Web Push). The message goes, encrypted for that browser
/// (RFC 8291), to the browser's maker, who passes it on. The server signs with a key of its own (RFC 8292), made the
/// first time one is needed and kept in the database, so there is nothing to set up.
/// </summary>
public sealed class WebPush(ITournamentStore store, IHttpClientFactory http, TimeProvider clock, ILogger<WebPush> log)
{
    public const string Client = "push";

    private const string Unusable = "This browser's notifications can't be used.";

    /// <summary>Who is sending, for the browser's maker to look up when something is wrong.</summary>
    private const string Subject = "https://mjkeeper.win";

    /// <summary>A call nobody could be told of for this long is old news.</summary>
    private const int KeepSeconds = 10 * 60;

    /// <summary>Only the browsers' makers: the address comes from a phone, and the server isn't to be sent just anywhere.</summary>
    private static readonly string[] Hosts = ["fcm.googleapis.com", "jmt17.google.com", "updates.push.services.mozilla.com"];
    private static readonly string[] HostEndings = [".push.apple.com", ".notify.windows.com"];

    private readonly SemaphoreSlim once = new(1, 1);
    private ECDsa? key;

    /// <summary>Refuses a subscription that can't be real.</summary>
    public static void Check(JudgePhone phone)
    {
        try
        {
            if (phone.Endpoint.Length <= 1000 && Uri.TryCreate(phone.Endpoint, UriKind.Absolute, out var address)
                && address.Scheme == Uri.UriSchemeHttps && address.IsDefaultPort && address.UserInfo.Length == 0
                && (Hosts.Contains(address.Host) || HostEndings.Any(address.Host.EndsWith))
                && Base64Url.DecodeFromChars(phone.Auth).Length == 16)
            {
                using var theirs = PublicKey(Base64Url.DecodeFromChars(phone.P256dh));
                return;
            }
        }
        catch (Exception e) when (e is FormatException or CryptographicException) { }
        throw new FormatException(Unusable);
    }

    public async Task<string> PublicKeyAsync() => Base64Url.EncodeToString(Point((await KeyAsync()).ExportParameters(false).Q));

    /// <summary>Sends it. False when the phone no longer takes them, and is to be forgotten.</summary>
    /// <param name="topic">Replaces an undelivered one with the same topic.</param>
    public async Task<bool> SendAsync(JudgePhone phone, object message, string topic)
    {
        try
        {
            var address = new Uri(phone.Endpoint);
            using var request = new HttpRequestMessage(HttpMethod.Post, address)
            {
                Content = new ByteArrayContent(Encrypt(JsonSerializer.SerializeToUtf8Bytes(message), Base64Url.DecodeFromChars(phone.P256dh), Base64Url.DecodeFromChars(phone.Auth))),
            };
            request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            request.Content.Headers.ContentEncoding.Add("aes128gcm");
            request.Headers.TryAddWithoutValidation("TTL", KeepSeconds.ToString());
            request.Headers.TryAddWithoutValidation("Urgency", "high");
            request.Headers.TryAddWithoutValidation("Topic", topic);
            request.Headers.TryAddWithoutValidation("Authorization", $"vapid t={await TokenAsync(address)}, k={await PublicKeyAsync()}");
            using var answer = await http.CreateClient(Client).SendAsync(request);
            if (answer.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone) return false;
            if (!answer.IsSuccessStatusCode) log.LogWarning("{Host} refused a notification: {Status}", address.Host, (int)answer.StatusCode);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            Failed(e);
        }
        return true;
    }

    public void Failed(Exception e) => log.LogWarning(e, "Couldn't send a notification.");

    private async Task<ECDsa> KeyAsync()
    {
        if (key is not null) return key;
        await once.WaitAsync();
        try
        {
            if (key is not null) return key;
            var kept = await store.KeepPushKeyAsync(() =>
            {
                using var made = ECDsa.Create(ECCurve.NamedCurves.nistP256);
                return Convert.ToBase64String(made.ExportPkcs8PrivateKey());
            }, CancellationToken.None);
            var loaded = ECDsa.Create();
            loaded.ImportPkcs8PrivateKey(Convert.FromBase64String(kept), out _);
            return key = loaded;
        }
        finally
        {
            once.Release();
        }
    }

    private async Task<string> TokenAsync(Uri address)
    {
        var claims = JsonSerializer.SerializeToUtf8Bytes(new
        {
            aud = address.GetLeftPart(UriPartial.Authority), exp = clock.GetUtcNow().AddHours(12).ToUnixTimeSeconds(), sub = Subject,
        });
        var text = $"{Base64Url.EncodeToString("""{"typ":"JWT","alg":"ES256"}"""u8)}.{Base64Url.EncodeToString(claims)}";
        return $"{text}.{Base64Url.EncodeToString((await KeyAsync()).SignData(Encoding.ASCII.GetBytes(text), HashAlgorithmName.SHA256))}";
    }

    /// <summary>The message as RFC 8291 has it: one aes128gcm record under a key only this browser can work out.</summary>
    /// <param name="mine">A key pair for this message alone, and <paramref name="salt"/>: given only by tests.</param>
    internal static byte[] Encrypt(byte[] message, byte[] theirPoint, byte[] auth, ECDiffieHellman? mine = null, byte[]? salt = null)
    {
        using var made = mine is null ? ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256) : null;
        mine ??= made!;
        salt ??= RandomNumberGenerator.GetBytes(16);
        using var theirs = PublicKey(theirPoint);
        var myPoint = Point(mine.ExportParameters(false).Q);
        var secret = HKDF.DeriveKey(HashAlgorithmName.SHA256, mine.DeriveRawSecretAgreement(theirs.PublicKey), 32, auth,
            [.. "WebPush: info\0"u8, .. theirPoint, .. myPoint]);
        var contentKey = HKDF.DeriveKey(HashAlgorithmName.SHA256, secret, 16, salt, "Content-Encoding: aes128gcm\0"u8.ToArray());
        var nonce = HKDF.DeriveKey(HashAlgorithmName.SHA256, secret, 12, salt, "Content-Encoding: nonce\0"u8.ToArray());

        byte[] record = [.. message, 2]; // 2 ends the last record
        var sealedRecord = new byte[record.Length];
        var tag = new byte[16];
        using var aes = new AesGcm(contentKey, tag.Length);
        aes.Encrypt(nonce, record, sealedRecord, tag);

        var size = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(size, 4096);
        return [.. salt, .. size, (byte)myPoint.Length, .. myPoint, .. sealedRecord, .. tag];
    }

    private static ECDiffieHellman PublicKey(byte[] point) => point is { Length: 65 } && point[0] == 4
        ? ECDiffieHellman.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = new ECPoint { X = point[1..33], Y = point[33..] } })
        : throw new FormatException(Unusable);

    private static byte[] Point(ECPoint q) => [4, .. q.X!, .. q.Y!];
}
