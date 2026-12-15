using System.Security.Cryptography;

namespace MahjongSessionKeeper.App.Services;

/// <summary>
/// The key that stands in for an account: made on this phone, sent with every save, and the only way to read or
/// change the games saved with it. 24 characters from the share-code alphabet (about 119 bits). The server keeps
/// only a hash of it.
/// </summary>
public static class KeeperKey
{
    public const string Alphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";
    public const int Length = 24;

    public static string New() => RandomNumberGenerator.GetString(Alphabet, Length);

    /// <summary>"abcd-efgh-…" → "ABCDEFGH…", or null when it can't be a key.</summary>
    public static string? Normalize(string? input)
    {
        if (string.IsNullOrEmpty(input) || input.Length > 40) return null;
        var key = new string([.. input.Where(c => c is not ('-' or ' ')).Select(char.ToUpperInvariant)]);
        return key.Length == Length && key.All(Alphabet.Contains) ? key : null;
    }

    /// <summary>"ABCD-EFGH-JKMN-PQRS-TUVW-XYZ2": easier to read out, copy and type.</summary>
    public static string Display(string key) => string.Join('-', key.Chunk(4).Select(c => new string(c)));
}
