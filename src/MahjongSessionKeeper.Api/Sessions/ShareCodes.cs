using System.Security.Cryptography;

namespace MahjongSessionKeeper.Api.Sessions;

/// <summary>
/// Codes that let guests watch one table without signing in. A code is 8 characters from 31 letters and
/// digits that can't be mixed up (no 0/O, 1/I/L), about 40 bits: with the guest limits in
/// <see cref="GuestGuard"/> it can't be guessed. Only the server makes codes; the keeper can replace one.
/// </summary>
public static class ShareCodes
{
    public const string Alphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";
    public const int Length = 8;

    /// <summary>Longest input worth looking at: the code with a dash and a few spaces.</summary>
    public const int MaxInputLength = 16;

    public static string New() => RandomNumberGenerator.GetString(Alphabet, Length);

    /// <summary>The code in its stored form (upper case, no dash or spaces), or null if it can't be a code.</summary>
    public static string? Normalize(string? input)
    {
        if (string.IsNullOrEmpty(input) || input.Length > MaxInputLength) return null;
        Span<char> code = stackalloc char[Length];
        var n = 0;
        foreach (var c in input)
        {
            if (c is '-' or ' ') continue;
            var upper = char.ToUpperInvariant(c);
            if (n == Length || !Alphabet.Contains(upper)) return null;
            code[n++] = upper;
        }
        return n == Length ? new string(code) : null;
    }

    /// <summary>"ABCD-EFGH": easier to read out and type.</summary>
    public static string Display(string code) => code.Length == Length ? $"{code[..4]}-{code[4..]}" : code;
}
