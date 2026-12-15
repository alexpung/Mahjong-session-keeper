using System.Security.Cryptography;
using System.Text;

namespace MahjongSessionKeeper.Api.Sessions;

/// <summary>
/// A keeper key stands in for an account: the scorekeeper's phone makes one, sends it with every call, and
/// only the games saved with it can be read, changed or removed with it. It is 24 characters from the share
/// code alphabet (about 119 bits), so it can't be guessed. The server keeps only its SHA-256 hash: a copy of
/// the database can't be used to change anyone's games. No name, email or other account is involved.
/// </summary>
public static class KeeperKeys
{
    public const string Header = "X-Keeper-Key";
    public const int Length = 24;

    /// <summary>Longest input worth looking at: the key with dashes and a few spaces.</summary>
    public const int MaxInputLength = 40;

    /// <summary>The key in its stored form (upper case, no dashes or spaces), or null if it can't be a key.</summary>
    public static string? Normalize(string? input)
    {
        if (string.IsNullOrEmpty(input) || input.Length > MaxInputLength) return null;
        Span<char> key = stackalloc char[Length];
        var n = 0;
        foreach (var c in input)
        {
            if (c is '-' or ' ') continue;
            var upper = char.ToUpperInvariant(c);
            if (n == Length || !ShareCodes.Alphabet.Contains(upper)) return null;
            key[n++] = upper;
        }
        return n == Length ? new string(key) : null;
    }

    /// <summary>What is stored in place of the key: its SHA-256 hash in hex.</summary>
    public static string Hash(string normalizedKey) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.ASCII.GetBytes(normalizedKey)));

    /// <summary>The hash of the key the request carries, or null when it has none (or not a valid one).</summary>
    public static string? OwnerOf(HttpContext http) =>
        Normalize(http.Request.Headers[Header].ToString()) is { } key ? Hash(key) : null;

    public static string New() => RandomNumberGenerator.GetString(ShareCodes.Alphabet, Length);
}
