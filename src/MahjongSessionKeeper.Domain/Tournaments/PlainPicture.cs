using System.Buffers.Binary;

namespace MahjongSessionKeeper.Domain.Tournaments;

/// <summary>
/// Takes a PNG, JPEG or WebP apart and puts it together again with only the parts that draw one still picture. Comments,
/// metadata and anything after the picture's end are left out. The app draws a logo anew before sending it, but someone can
/// send a file straight to the server.
/// </summary>
/// <remarks>The pixels stay as they came: they aren't decoded here.</remarks>
internal static class PlainPicture
{
    /// <summary>
    /// The picture without its extras; null for one that is damaged, animated or larger than this. A few bytes can claim to
    /// be a picture so large that it takes a browser over a gigabyte to show.
    /// </summary>
    public static byte[]? Read(ReadOnlySpan<byte> file, string type, int maxWidth, int maxHeight)
    {
        try
        {
            using var kept = new MemoryStream(file.Length + 18);
            var (width, height) = type switch
            {
                "image/png" => Png(file, kept),
                "image/jpeg" => Jpeg(file, kept),
                "image/webp" => WebP(file, kept),
                _ => default,
            };
            return width is > 0 && height is > 0 && width <= maxWidth && height <= maxHeight ? kept.ToArray() : null;
        }
        // Cut short, or a length that points outside the file.
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
        catch (IndexOutOfRangeException)
        {
            return null;
        }
    }

    private static (long Width, long Height) Png(ReadOnlySpan<byte> file, MemoryStream kept)
    {
        (long, long) size = default;
        var pixels = false;
        kept.Write(file[..8]);
        for (var at = 8; ;)
        {
            var length = BinaryPrimitives.ReadUInt32BigEndian(file[at..]);
            if (length > file.Length) return default;
            var chunk = file.Slice(at, (int)length + 12); // its length, name and checksum too
            var name = chunk.Slice(4, 4);
            var data = chunk.Slice(8, (int)length);
            at += chunk.Length;
            // The size comes first, and once.
            if (name.SequenceEqual("IHDR"u8) != (size == default)) return default;
            if (name.SequenceEqual("IHDR"u8))
            {
                if (length != 13) return default;
                size = (BinaryPrimitives.ReadUInt32BigEndian(data), BinaryPrimitives.ReadUInt32BigEndian(data[4..]));
                if (size == default) return default;
            }
            else if (name.SequenceEqual("acTL"u8)) return default; // animated
            else if (name.SequenceEqual("IDAT"u8)) pixels = true;
            else if (name.SequenceEqual("IEND"u8))
            {
                if (length != 0) return default;
                kept.Write(chunk);
                return pixels ? size : default;
            }
            else if (!name.SequenceEqual("PLTE"u8) && !name.SequenceEqual("tRNS"u8)) continue;
            kept.Write(chunk);
        }
    }

    private static (long Width, long Height) Jpeg(ReadOnlySpan<byte> file, MemoryStream kept)
    {
        (long, long) size = default;
        var pixels = false;
        // The start, and the plain JFIF header that says how the colours are stored; the file's own may hold a thumbnail.
        kept.Write([0xFF, 0xD8, 0xFF, 0xE0, 0, 16, (byte)'J', (byte)'F', (byte)'I', (byte)'F', 0, 1, 1, 0, 0, 1, 0, 1, 0, 0]);
        for (var at = 2; ;)
        {
            if (file[at] != 0xFF) return default;
            while (file[at + 1] == 0xFF) at++; // padding
            var marker = file[at + 1];
            if (marker == 0xD9)
            {
                kept.Write([0xFF, 0xD9]);
                return pixels ? size : default;
            }
            var length = BinaryPrimitives.ReadUInt16BigEndian(file[(at + 2)..]);
            if (length < 2) return default;
            var segment = file.Slice(at, length + 2);
            at += segment.Length;
            switch (marker)
            {
                case 0xC0 or 0xC1 or 0xC2: // the size: baseline, extended or progressive
                    if (size != default) return default;
                    size = (BinaryPrimitives.ReadUInt16BigEndian(segment[7..]), BinaryPrimitives.ReadUInt16BigEndian(segment[5..]));
                    if (size == default) return default;
                    break;
                case 0xC4 or 0xDB or 0xDD: // tables
                    break;
                case 0xDA: // the pixels follow, up to the next marker that isn't part of them
                    if (size == default) return default;
                    pixels = true;
                    kept.Write(segment);
                    var start = at;
                    while (file[at] != 0xFF || file[at + 1] is 0 or (>= 0xD0 and <= 0xD7)) at++;
                    kept.Write(file[start..at]);
                    continue;
                case (>= 0xE0 and <= 0xEF) or 0xFE: // metadata and comments
                    continue;
                default:
                    return default;
            }
            kept.Write(segment);
        }
    }

    private static (long Width, long Height) WebP(ReadOnlySpan<byte> file, MemoryStream kept)
    {
        (long, long) canvas = default, size = default;
        var end = BinaryPrimitives.ReadUInt32LittleEndian(file[4..]) + 8L;
        if (end > file.Length) return default;
        file = file[..(int)end];
        kept.Write(file[..12]);
        for (var at = 12; at < file.Length;)
        {
            var length = BinaryPrimitives.ReadUInt32LittleEndian(file[(at + 4)..]);
            if (length > file.Length) return default;
            var chunk = file.Slice(at, (int)length + 8);
            var name = chunk[..4];
            var data = chunk[8..];
            var first = at == 12;
            at += chunk.Length + (int)(length & 1);
            if (name.SequenceEqual("VP8X"u8))
            {
                if (!first || length != 10 || (data[0] & 0x02) != 0) return default; // 0x02: animated
                canvas = (1 + (data[4] | data[5] << 8 | data[6] << 16), 1 + (data[7] | data[8] << 8 | data[9] << 16));
                kept.Write(chunk[..8]);
                kept.WriteByte((byte)(data[0] & 0x10)); // only whether one can see through it, not the metadata left out
                kept.Write([0, 0, 0]);
                kept.Write(data[4..]);
                continue;
            }
            if (name.SequenceEqual("ANIM"u8) || name.SequenceEqual("ANMF"u8)) return default;
            var (lossy, lossless) = (name.SequenceEqual("VP8 "u8), name.SequenceEqual("VP8L"u8));
            if (lossy || lossless)
            {
                if (size != default) return default;
                if (lossy)
                {
                    if (!data.Slice(3, 3).SequenceEqual((ReadOnlySpan<byte>)[0x9D, 0x01, 0x2A])) return default;
                    size = (BinaryPrimitives.ReadUInt16LittleEndian(data[6..]) & 0x3FFF, BinaryPrimitives.ReadUInt16LittleEndian(data[8..]) & 0x3FFF);
                }
                else
                {
                    if (data[0] != 0x2F) return default;
                    var bits = BinaryPrimitives.ReadUInt32LittleEndian(data[1..]);
                    size = (1 + (bits & 0x3FFF), 1 + (bits >> 14 & 0x3FFF));
                }
                if (size == default) return default;
            }
            else if (!name.SequenceEqual("ALPH"u8)) continue;
            kept.Write(chunk);
            if ((length & 1) != 0) kept.WriteByte(0);
        }
        if (canvas != default && canvas != size) return default;
        var whole = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(whole, (uint)kept.Length - 8);
        kept.Position = 4;
        kept.Write(whole);
        return size;
    }
}
