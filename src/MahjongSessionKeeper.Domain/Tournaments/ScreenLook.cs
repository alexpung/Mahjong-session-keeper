using System.Security.Cryptography;

namespace MahjongSessionKeeper.Domain.Tournaments;

/// <summary>The backgrounds the big screen has ready.</summary>
public enum ScreenBackground
{
    Green,
    Red,
    Navy,
    Ink,
    Gold,
    Tiles,
}

/// <summary>The organizer's logo. It is saved and sent apart from the tournament, which only knows its <see cref="Tag"/>.</summary>
/// <param name="Data">A data: URL, ready to show.</param>
public sealed record TournamentLogo(string Tag, string Data)
{
    /// <summary>The app shrinks a picture to this before sending it.</summary>
    public const int MaxBytes = 30_000;

    /// <summary>Takes only a small PNG, JPEG or WebP, by what is in it: never SVG, which can hold more than a picture.</summary>
    public static TournamentLogo Read(string? data)
    {
        if (data?.Split(";base64,", 2) is not [var type, var text]) throw NotAPicture();
        var bytes = new byte[MaxBytes + 3];
        if (text.Length > (MaxBytes + 2) / 3 * 4 || !Convert.TryFromBase64String(text, bytes, out var length) || length > MaxBytes)
            throw new InvalidOperationException("The logo is too big, or damaged. Choose another picture.");
        ReadOnlySpan<byte> picture = bytes.AsSpan(0, length);
        var found = picture.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]) ? "data:image/png"
            : picture.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]) ? "data:image/jpeg"
            : length > 12 && picture.StartsWith("RIFF"u8) && picture[8..].StartsWith("WEBP"u8) ? "data:image/webp"
            : null;
        if (found is null || found != type) throw NotAPicture();
        return new(Convert.ToHexString(SHA256.HashData(picture))[..16], $"{found};base64,{Convert.ToBase64String(picture)}");
    }

    private static InvalidOperationException NotAPicture() => new("That file isn't a picture the app can read.");
}

public sealed partial record Tournament
{
    /// <summary>Behind everything on the big screen.</summary>
    public ScreenBackground Background { get; init; }

    /// <summary>The <see cref="TournamentLogo.Tag"/> of the logo beside the tournament's name on the big screen; null without one.</summary>
    public string? Logo { get; init; }

    /// <summary>Changes the big screen's background, at any point.</summary>
    public Tournament ChangeBackground(ScreenBackground background) =>
        Enum.IsDefined(background) ? this with { Background = background } : throw new InvalidOperationException("A tournament setting is out of range.");
}
