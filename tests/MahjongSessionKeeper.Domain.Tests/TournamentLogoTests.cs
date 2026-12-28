using System.Buffers.Binary;
using System.Text;
using MahjongSessionKeeper.Domain.Tournaments;

namespace MahjongSessionKeeper.Domain.Tests;

/// <summary>Logos sent straight to the server, without the app's drawing them anew first.</summary>
public class TournamentLogoTests
{
    // Made with Pillow. The first three hold "<script>hidden</script>" as a comment or metadata.
    private const string Jpeg = "/9j/4AAQSkZJRgABAQAAAQABAAD/4QASRXhpZgAATU0AKgAAAAgAAP/+ABk8c2NyaXB0PmhpZGRlbjwvc2NyaXB0Pv/bAEMAGxIUFxQRGxcWFx4cGyAoQisoJSUoUTo9MEJgVWVkX1VdW2p4mYFqcZBzW12FtYaQnqOrratngLzJuqbHmairpP/bAEMBHB4eKCMoTisrTqRuXW6kpKSkpKSkpKSkpKSkpKSkpKSkpKSkpKSkpKSkpKSkpKSkpKSkpKSkpKSkpKSkpKSkpP/AABEIAAgACAMBIgACEQEDEQH/xAAVAAEBAAAAAAAAAAAAAAAAAAAABP/EABQQAQAAAAAAAAAAAAAAAAAAAAD/xAAVAQEBAAAAAAAAAAAAAAAAAAAEBf/EABQRAQAAAAAAAAAAAAAAAAAAAAD/2gAMAwEAAhEDEQA/AIQB1h//2Q==";
    private const string LosslessWebP = "UklGRlAAAABXRUJQVlA4WAoAAAAUAAAAJwAAEwAAVlA4TBEAAAAvJ8AEEAdQjyLXo4CBiOh/AABYTVAgFwAAADxzY3JpcHQ+aGlkZGVuPC9zY3JpcHQ+AA==";
    private const string LossyWebPWithAlpha = "UklGRowAAABXRUJQVlA4WAoAAAAUAAAAJwAAEwAAQUxQSAoAAAABB1DAiAhERP8DVlA4IDwAAAAwAwCdASooABQAPtFmrFCoJaQipWgBABoJZwDOsA8KmggAAP7qZf9VU9frW//jeP8l39u+yk8rGE8AAABYTVAgFwAAADxzY3JpcHQ+aGlkZGVuPC9zY3JpcHQ+AA==";
    private const string AnimatedWebP = "UklGRoQAAABXRUJQVlA4WAoAAAASAAAAJwAAEwAAQU5JTQYAAAAAAAAAAABBTk1GKgAAAAAAAAAAACcAABMAAAAAAANWUDhMEQAAAC8nwAQQB1CPItejgIGI6H8AAEFOTUYmAAAAAAAAAAAAAAAAAAAAAAAAAFZQOEwNAAAALwAAABAHEBERiIj+BwA=";
    private const string HugeWebP = "UklGRhoAAABXRUJQVlA4TA4AAAAv/r//DwcQEf0PRET/Aw=="; // 16383 by 16383 in 38 bytes

    private static readonly byte[] Start = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    private static byte[] Chunk(string name, params byte[] data)
    {
        var length = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(length, data.Length);
        return [.. length, .. Encoding.ASCII.GetBytes(name), .. data, 1, 2, 3, 4];
    }

    private static byte[] Size(int width, int height)
    {
        var data = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(data, width);
        BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(4), height);
        data[8] = 8;
        return Chunk("IHDR", data);
    }

    private static readonly byte[] Pixels = Chunk("IDAT", 5, 6, 7), End = Chunk("IEND");

    private static string Url(string type, params byte[] picture) => $"data:image/{type};base64,{Convert.ToBase64String(picture)}";
    private static byte[] Taken(string url) => Convert.FromBase64String(TournamentLogo.Read(url).Data.Split(',')[1]);
    private static void Refused(string url) => Assert.Throws<InvalidOperationException>(() => TournamentLogo.Read(url));

    [Fact]
    public void A_png_keeps_only_its_picture()
    {
        byte[] plain = [.. Start, .. Size(640, 240), .. Chunk("PLTE", 1, 2, 3), .. Chunk("tRNS", 9), .. Pixels, .. Pixels, .. End];
        Assert.Equal(plain, Taken(Url("png", plain)));
        var hidden = "<script>hidden</script>"u8.ToArray();
        byte[] stuffed = [.. Start, .. Size(640, 240), .. Chunk("tEXt", hidden), .. Chunk("PLTE", 1, 2, 3), .. Chunk("eXIf", hidden), .. Chunk("tRNS", 9), .. Pixels, .. Pixels, .. Chunk("juNk", hidden), .. End, .. hidden];
        Assert.Equal(plain, Taken(Url("png", stuffed)));
        Assert.Equal(TournamentLogo.Read(Url("png", plain)), TournamentLogo.Read(Url("png", stuffed)));
    }

    [Fact]
    public void A_png_that_is_too_large_animated_or_damaged_is_refused()
    {
        Taken(Url("png", [.. Start, .. Size(TournamentLogo.MaxWidth, TournamentLogo.MaxHeight), .. Pixels, .. End]));
        foreach (var (width, height) in new[] { (TournamentLogo.MaxWidth + 1, 10), (10, TournamentLogo.MaxHeight + 1), (15000, 15000), (-1, 10), (0, 10), (10, 0), (0, 0) })
            Refused(Url("png", [.. Start, .. Size(width, height), .. Pixels, .. End]));
        Refused(Url("png", [.. Start, .. Size(9, 9), .. Chunk("acTL", 0, 0, 0, 2, 0, 0, 0, 0), .. Pixels, .. End]));
        Refused(Url("png", [.. Start, .. Size(9, 9), .. Size(9000, 9000), .. Pixels, .. End])); // two sizes
        Refused(Url("png", [.. Start, .. Pixels, .. Size(9, 9), .. End]));
        Refused(Url("png", [.. Start, .. Size(9, 9), .. End]));
        Refused(Url("png", [.. Start, .. "<?php hidden ?>"u8]));
        Refused(Url("png", [.. Start, .. Size(9, 9), 0xFF, 0xFF, 0xFF, 0xFF, .. "IDAT"u8]));
    }

    [Theory]
    [InlineData("jpeg", Jpeg)]
    [InlineData("webp", LosslessWebP)]
    [InlineData("webp", LossyWebPWithAlpha)]
    public void A_jpeg_or_webp_loses_what_is_hidden_in_it(string type, string picture)
    {
        var file = Convert.FromBase64String(picture);
        Assert.Contains("hidden", Encoding.Latin1.GetString(file));
        var plain = Taken(Url(type, [.. file, .. "<script>hidden</script>"u8]));
        Assert.DoesNotContain("hidden", Encoding.Latin1.GetString(plain));
        Assert.Equal(plain, Taken(Url(type, plain))); // still a picture, with nothing left to take out
    }

    [Theory]
    [InlineData("jpeg", Jpeg)]
    [InlineData("webp", LosslessWebP)]
    [InlineData("webp", LossyWebPWithAlpha)]
    public void A_picture_cut_short_is_refused(string type, string picture)
    {
        var plain = Taken(Url(type, Convert.FromBase64String(picture)));
        for (var length = 0; length < plain.Length; length++) Refused(Url(type, plain[..length]));
    }

    [Fact]
    public void A_huge_or_animated_jpeg_or_webp_is_refused()
    {
        Refused(Url("webp", Convert.FromBase64String(HugeWebP)));
        Refused(Url("webp", Convert.FromBase64String(AnimatedWebP)));
        var huge = Convert.FromBase64String(Jpeg);
        var at = huge.AsSpan().IndexOf([(byte)0xFF, (byte)0xC0]);
        huge.AsSpan(at + 5, 4).Fill(0xF0);
        Refused(Url("jpeg", huge));
        Refused(Url("jpeg", [0xFF, 0xD8, 0xFF, .. "<script>hidden</script>"u8]));
    }
}
