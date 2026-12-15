namespace MahjongSessionKeeper.App.Services;

/// <summary>Share codes as people type and read them. The server makes and checks them; this only tidies input.</summary>
public static class ShareCode
{
    private const string Alphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";
    public const int Length = 8;

    /// <summary>"abcd-2345" → "ABCD2345", or null when it can't be a code.</summary>
    public static string? Normalize(string? input)
    {
        if (string.IsNullOrEmpty(input) || input.Length > 16) return null;
        var code = new string([.. input.Where(c => c is not ('-' or ' ')).Select(char.ToUpperInvariant)]);
        return code.Length == Length && code.All(Alphabet.Contains) ? code : null;
    }

    /// <summary>"ABCD-2345".</summary>
    public static string Display(string code) => code.Length == Length ? $"{code[..4]}-{code[4..]}" : code;
}
