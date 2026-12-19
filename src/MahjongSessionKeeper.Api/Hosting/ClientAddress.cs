using System.Net;
using System.Net.Sockets;

namespace MahjongSessionKeeper.Api.Hosting;

/// <summary>
/// Who is asking, for the per-address limits. Behind Azure App Service the address comes from
/// X-Forwarded-For, which the forwarded-headers middleware reads when ASPNETCORE_FORWARDEDHEADERS_ENABLED is
/// true (Azure adds the caller last, so it can't be faked). Behind Cloudflare's proxy that address is a
/// Cloudflare server shared by many people, so the player's own address is taken from CF-Connecting-IP, but
/// only when the request really came from Cloudflare: from anyone else the header is ignored.
/// </summary>
public static class ClientAddress
{
    public const string CloudflareHeader = "CF-Connecting-IP";

    /// <summary>Cloudflare's addresses, as published at https://www.cloudflare.com/ips/ (December 2026).</summary>
    public static readonly IReadOnlyList<IPNetwork> CloudflareRanges =
    [
        .. new[]
        {
            "173.245.48.0/20", "103.21.244.0/22", "103.22.200.0/22", "103.31.4.0/22", "141.101.64.0/18",
            "108.162.192.0/18", "190.93.240.0/20", "188.114.96.0/20", "197.234.240.0/22", "198.41.128.0/17",
            "162.158.0.0/15", "104.16.0.0/13", "104.24.0.0/14", "172.64.0.0/13", "131.0.72.0/22",
            "2400:cb00::/32", "2606:4700::/32", "2803:f800::/32", "2405:b500::/32", "2405:8100::/32",
            "2a06:98c0::/29", "2c0f:f248::/32",
        }.Select(IPNetwork.Parse),
    ];

    public static bool IsCloudflare(IPAddress address) => CloudflareRanges.Any(r => r.Contains(address));

    /// <summary>The caller's address: Cloudflare's CF-Connecting-IP when Cloudflare passed the request on.</summary>
    public static IPAddress? Of(HttpContext http)
    {
        var remote = Plain(http.Connection.RemoteIpAddress);
        if (remote is not null && IsCloudflare(remote) &&
            IPAddress.TryParse(http.Request.Headers[CloudflareHeader].ToString().Trim(), out var client))
            return Plain(client);
        return remote;
    }

    /// <summary>
    /// The caller as a limit counts it: the address, with IPv6 cut to its first <paramref name="ipv6PrefixBits"/>
    /// bits (one home or phone usually has a whole /64, and a customer often a /56 or /48).
    /// </summary>
    public static string Key(HttpContext http, int ipv6PrefixBits = 64)
    {
        var address = Of(http);
        if (address is null) return "unknown";
        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            var bytes = address.GetAddressBytes();
            var bits = Math.Clamp(ipv6PrefixBits, 0, 128);
            for (var i = 0; i < bytes.Length; i++)
            {
                var keep = Math.Clamp(bits - 8 * i, 0, 8);
                bytes[i] &= (byte)(0xFF << (8 - keep));
            }
            address = new IPAddress(bytes);
        }
        return address.ToString();
    }

    private static IPAddress? Plain(IPAddress? address) =>
        address is { IsIPv4MappedToIPv6: true } ? address.MapToIPv4() : address;
}
