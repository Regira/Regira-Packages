using System.Buffers.Binary;
using System.Globalization;
using Regira.Media.Drawing.Dimensions;

namespace Regira.Media.Drawing.Utilities;

/// <summary>
/// The width and height an image file declares, read from its headers without decoding a pixel: PNG (APNG frames
/// included), JPEG (every frame header before the scan), GIF (the logical screen and every frame), BMP, WebP (animation
/// frames included), TIFF and BigTIFF (every directory), PNM (PBM, PGM, PPM, PAM) and JPEG 2000 (a JP2 file's image
/// header and codestream, or a raw codestream). For a decoder that offers no way
/// to look before it allocates.
/// </summary>
public static class ImageHeaderUtility
{
    /// <summary>The formats <see cref="GetDeclaredSize"/> reads, as named in its messages.</summary>
    public const string ReadFormats = "PNG, JPEG, GIF, BMP, WebP, TIFF, BigTIFF, PNM and JPEG 2000";

    // the walks stop here, so reading a header stays cheap whatever the file holds
    private const int MaxDirectories = 1024;
    private const int MaxChunks = 1_000_000;

    /// <summary>
    /// The largest size the file declares anywhere a decoder reads one, or null for another format or a header cut short:
    /// the widest and the tallest of an animation's canvas and frames, or of a TIFF's directories.
    /// </summary>
    public static ImageSize? GetDeclaredSize(ReadOnlySpan<byte> file) => Declare(file)?.Size;

    /// <summary>
    /// Refuses an image file whose headers declare more pixels than <see cref="ImageLimits.MaxPixels"/>: its largest
    /// size, and for a GIF the frames together, which its decoder holds all at once. A file whose size cannot be read
    /// (another format, or a header cut short) is refused as well, unless <see cref="ImageLimits.AllowUnsizedImages"/>
    /// passes it on to the decoder.
    /// </summary>
    /// <exception cref="ArgumentException">The headers declare more pixels than <see cref="ImageLimits.MaxPixels"/>, or
    /// declare no size this reads</exception>
    public static void EnsureWithinLimit(ReadOnlySpan<byte> file, string? paramName = null)
    {
        if (Declare(file) is not { } declared)
        {
            if (!ImageLimits.AllowUnsizedImages)
            {
                throw new ArgumentException(
                    $"The image's size cannot be read from its header, so it cannot be held to {nameof(ImageLimits)}.{nameof(ImageLimits.MaxPixels)} before it is decoded. "
                    + $"{ReadFormats} are read; to pass other formats to the decoder unchecked, set {nameof(ImageLimits)}.{nameof(ImageLimits.AllowUnsizedImages)}.",
                    paramName);
            }
            return;
        }
        ImageLimits.EnsureWithinLimit(declared.Size, paramName);
        if (declared.TotalPixels > ImageLimits.MaxPixels)
        {
            throw new ArgumentException(
                string.Create(CultureInfo.InvariantCulture,
                    $"The image's frames, or a JPEG 2000 image's components, hold {declared.TotalPixels:N0} pixels together, more than the {ImageLimits.MaxPixels:N0} pixels allowed ({nameof(ImageLimits)}.{nameof(ImageLimits.MaxPixels)})."),
                paramName);
        }
    }

    /// <param name="Size">The widest and tallest declared.</param>
    /// <param name="TotalPixels">What a decoder holds at once: the frames together, for a format whose decoder reads them all.</param>
    private readonly record struct Declared(ImageSize Size, long TotalPixels);

    private static Declared? Declare(ReadOnlySpan<byte> file)
    {
        try
        {
            return Png(file) ?? Gif(file) ?? Bmp(file) ?? WebP(file) ?? Jpeg(file) ?? Tiff(file) ?? Pnm(file) ?? Jpeg2000(file);
        }
        catch (ArgumentOutOfRangeException)
        {
            // a header cut short
            return null;
        }
    }

    private sealed class Largest
    {
        private long _width, _height, _total;
        public bool Any { get; private set; }

        public void Add(long width, long height, long totalPixels = 0)
        {
            _width = Math.Max(_width, width);
            _height = Math.Max(_height, height);
            _total = Math.Max(_total, totalPixels);
            Any = true;
        }

        public Declared? Result(long totalPixels = 0)
            => Any ? new Declared(Size(_width, _height), Math.Max(Math.Max(totalPixels, _total), 0)) : null;
    }

    private static Declared? Png(ReadOnlySpan<byte> b)
    {
        if (b.Length < 24 || !b[..8].SequenceEqual((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]) || !b[12..16].SequenceEqual("IHDR"u8))
        {
            return null;
        }
        var largest = new Largest();
        largest.Add(BinaryPrimitives.ReadUInt32BigEndian(b[16..]), BinaryPrimitives.ReadUInt32BigEndian(b[20..]));
        // an APNG's frame control chunks (fcTL), which an APNG decoder honours
        long at = 8;
        for (var n = 0; n < MaxChunks && at + 12 <= b.Length; n++)
        {
            var length = BinaryPrimitives.ReadUInt32BigEndian(b[(int)at..]);
            var type = b.Slice((int)at + 4, 4);
            if (type.SequenceEqual("fcTL"u8) && at + 8 + 12 <= b.Length)
            {
                largest.Add(BinaryPrimitives.ReadUInt32BigEndian(b[(int)(at + 12)..]), BinaryPrimitives.ReadUInt32BigEndian(b[(int)(at + 16)..]));
            }
            if (type.SequenceEqual("IEND"u8))
            {
                break;
            }
            at += 12L + length;
        }
        return largest.Result();
    }

    private static Declared? Gif(ReadOnlySpan<byte> b)
    {
        if (b.Length < 13 || !(b[..6].SequenceEqual("GIF87a"u8) || b[..6].SequenceEqual("GIF89a"u8)))
        {
            return null;
        }
        var largest = new Largest();
        largest.Add(BinaryPrimitives.ReadUInt16LittleEndian(b[6..]), BinaryPrimitives.ReadUInt16LittleEndian(b[8..]));
        long total = 0;
        var at = 13 + ColorTable(b[10]);
        // giflib reads every frame, each at the size its own descriptor gives, which may pass the logical screen
        for (var n = 0; n < MaxChunks && at < b.Length; n++)
        {
            var block = b[at];
            if (block == 0x2C && at + 10 <= b.Length)
            {
                long width = BinaryPrimitives.ReadUInt16LittleEndian(b[(at + 5)..]);
                long height = BinaryPrimitives.ReadUInt16LittleEndian(b[(at + 7)..]);
                largest.Add(width, height);
                total += width * height;
                // the descriptor, its colour table, the LZW code size, then the data's sub-blocks
                at = SkipSubBlocks(b, at + 10 + ColorTable(b[at + 9]) + 1);
            }
            else if (block == 0x21 && at + 2 <= b.Length)
            {
                at = SkipSubBlocks(b, at + 2);
            }
            else
            {
                // the trailer, or something giflib stops at
                break;
            }
        }
        return largest.Result(total);

        static int ColorTable(byte packed) => (packed & 0x80) != 0 ? 3 << ((packed & 7) + 1) : 0;
    }

    private static int SkipSubBlocks(ReadOnlySpan<byte> b, int at)
    {
        while (at < b.Length && b[at] != 0)
        {
            at += 1 + b[at];
        }
        return at + 1;
    }

    private static Declared? Bmp(ReadOnlySpan<byte> b)
    {
        if (b.Length < 26 || b[0] != (byte)'B' || b[1] != (byte)'M')
        {
            return null;
        }
        var largest = new Largest();
        // BITMAPCOREHEADER (12 bytes) has 16-bit sizes; every later header 32-bit ones, the height negative top-down
        if (BinaryPrimitives.ReadUInt32LittleEndian(b[14..]) == 12)
        {
            largest.Add(BinaryPrimitives.ReadUInt16LittleEndian(b[18..]), BinaryPrimitives.ReadUInt16LittleEndian(b[20..]));
        }
        else
        {
            largest.Add(Math.Abs((long)BinaryPrimitives.ReadInt32LittleEndian(b[18..])), Math.Abs((long)BinaryPrimitives.ReadInt32LittleEndian(b[22..])));
        }
        return largest.Result();
    }

    private static Declared? WebP(ReadOnlySpan<byte> b)
    {
        if (b.Length < 30 || !b[..4].SequenceEqual("RIFF"u8) || !b[8..12].SequenceEqual("WEBP"u8))
        {
            return null;
        }
        var largest = new Largest();
        WebPChunks(b, 12, b.Length, largest, 0);
        return largest.Result();
    }

    // the canvas (VP8X), each animation frame (ANMF) with its offset, and every bitstream (VP8, VP8L) inside them
    private static void WebPChunks(ReadOnlySpan<byte> b, long at, long end, Largest largest, int depth)
    {
        for (var n = 0; n < MaxChunks && at + 8 <= end; n++)
        {
            var type = b.Slice((int)at, 4);
            var size = BinaryPrimitives.ReadUInt32LittleEndian(b[(int)(at + 4)..]);
            var data = (int)at + 8;
            if (type.SequenceEqual("VP8X"u8) && data + 10 <= b.Length)
            {
                largest.Add(ReadUInt24(b[(data + 4)..]) + 1L, ReadUInt24(b[(data + 7)..]) + 1L);
            }
            else if (type.SequenceEqual("VP8L"u8) && data + 5 <= b.Length)
            {
                var bits = BinaryPrimitives.ReadUInt32LittleEndian(b[(data + 1)..]);
                largest.Add((bits & 0x3FFF) + 1, ((bits >> 14) & 0x3FFF) + 1);
            }
            else if (type.SequenceEqual("VP8 "u8) && data + 10 <= b.Length)
            {
                largest.Add(BinaryPrimitives.ReadUInt16LittleEndian(b[(data + 6)..]) & 0x3FFF, BinaryPrimitives.ReadUInt16LittleEndian(b[(data + 8)..]) & 0x3FFF);
            }
            else if (type.SequenceEqual("ANMF"u8) && data + 16 <= b.Length && depth == 0)
            {
                largest.Add(ReadUInt24(b[data..]) * 2L + ReadUInt24(b[(data + 6)..]) + 1, ReadUInt24(b[(data + 3)..]) * 2L + ReadUInt24(b[(data + 9)..]) + 1);
                WebPChunks(b, data + 16, Math.Min(end, data + (long)size), largest, depth + 1);
            }
            at = data + (long)size + (size & 1);
        }
    }

    private static Declared? Jpeg(ReadOnlySpan<byte> b)
    {
        if (b.Length < 4 || b[0] != 0xFF || b[1] != 0xD8)
        {
            return null;
        }
        var largest = new Largest();
        var i = 2;
        while (i + 1 < b.Length)
        {
            // libjpeg skips bytes that are not a marker, with a warning: so does this
            if (b[i] != 0xFF)
            {
                i++;
                continue;
            }
            var marker = b[i + 1];
            if (marker == 0xFF)
            {
                i++;
                continue;
            }
            // the scan starts: the frame headers a decoder honours are all before it
            if (marker is 0xDA or 0xD9)
            {
                break;
            }
            if (marker is 0xD8 or 0x01 or 0x00 or >= 0xD0 and <= 0xD7)
            {
                i += 2;
                continue;
            }
            if (i + 4 > b.Length)
            {
                break;
            }
            // a start of frame: every SOFn but DHT (C4), JPG (C8) and DAC (CC)
            if (marker is >= 0xC0 and <= 0xCF and not 0xC4 and not 0xC8 and not 0xCC && i + 9 <= b.Length)
            {
                largest.Add(BinaryPrimitives.ReadUInt16BigEndian(b[(i + 7)..]), BinaryPrimitives.ReadUInt16BigEndian(b[(i + 5)..]));
            }
            i += 2 + BinaryPrimitives.ReadUInt16BigEndian(b[(i + 2)..]);
        }
        return largest.Result();
    }

    private static Declared? Tiff(ReadOnlySpan<byte> b)
    {
        if (b.Length < 8)
        {
            return null;
        }
        bool little;
        if (b[0] == (byte)'I' && b[1] == (byte)'I') little = true;
        else if (b[0] == (byte)'M' && b[1] == (byte)'M') little = false;
        else return null;
        var version = U16(b, 2, little);
        var big = version == 43;
        if (version != 42 && !(big && b.Length >= 16 && U16(b, 4, little) == 8))
        {
            return null;
        }

        // every directory: a decoder may read any page, so the largest counts
        var largest = new Largest();
        var visited = new HashSet<ulong>();
        var ifd = big ? U64(b, 8, little) : U32(b, 4, little);
        for (var n = 0; n < MaxDirectories && ifd != 0 && ifd < (ulong)b.Length && visited.Add(ifd); n++)
        {
            var at = (int)ifd;
            var entries = at + (big ? 8 : 2);
            var entrySize = big ? 20 : 12;
            // a directory cut short ends the walk: the directories read before it still count
            if (entries > b.Length)
            {
                break;
            }
            var count = big ? U64(b, at, little) : U16(b, at, little);
            if (count > (ulong)((b.Length - entries) / entrySize))
            {
                break;
            }
            long width = 0, height = 0;
            for (var e = 0; e < (int)count; e++)
            {
                var entry = entries + e * entrySize;
                var tag = U16(b, entry, little);
                if (tag is not (256 or 257))
                {
                    continue;
                }
                var type = U16(b, entry + 2, little);
                var valueAt = entry + (big ? 12 : 8);
                long value = type switch
                {
                    3 => U16(b, valueAt, little),
                    16 when big => (long)Math.Min(U64(b, valueAt, little), long.MaxValue),
                    _ => U32(b, valueAt, little)
                };
                // a tag given twice: the larger counts, whichever the decoder takes
                if (tag == 256) width = Math.Max(width, value);
                else height = Math.Max(height, value);
            }
            if (width > 0 || height > 0)
            {
                largest.Add(width, height);
            }
            var next = entries + (long)count * entrySize;
            if (next + (big ? 8 : 4) > b.Length)
            {
                break;
            }
            ifd = big ? U64(b, (int)next, little) : U32(b, (int)next, little);
        }
        return largest.Result();
    }

    // PBM, PGM, PPM (P1 to P6) and PAM (P7): the width and height are text, before any pixel
    private static Declared? Pnm(ReadOnlySpan<byte> b)
    {
        if (b.Length < 3 || b[0] != (byte)'P' || b[1] is < (byte)'1' or > (byte)'7' || !IsSpace(b[2]))
        {
            return null;
        }
        var at = 2;
        if (b[1] == (byte)'7')
        {
            long width = -1, height = -1;
            while (NextToken(b, ref at) is { } token && !token.SequenceEqual("ENDHDR"u8))
            {
                if (token.SequenceEqual("WIDTH"u8)) width = Number(NextToken(b, ref at));
                else if (token.SequenceEqual("HEIGHT"u8)) height = Number(NextToken(b, ref at));
            }
            return width >= 0 && height >= 0 ? new Declared(Size(width, height), 0) : null;
        }
        var w = Number(NextToken(b, ref at));
        var h = Number(NextToken(b, ref at));
        return w >= 0 && h >= 0 ? new Declared(Size(w, h), 0) : null;
    }

    // JPEG 2000: a raw codestream (SOC, then SIZ), or a JP2 file whose image header box and codestream box both declare
    // a size, the larger taken
    private static Declared? Jpeg2000(ReadOnlySpan<byte> b)
    {
        if (b.Length >= 4 && b[0] == 0xFF && b[1] == 0x4F && b[2] == 0xFF && b[3] == 0x51)
        {
            return Siz(b);
        }
        if (b.Length < 12 || !b[..12].SequenceEqual((ReadOnlySpan<byte>)[0, 0, 0, 0x0C, 0x6A, 0x50, 0x20, 0x20, 0x0D, 0x0A, 0x87, 0x0A]))
        {
            return null;
        }
        var largest = new Largest();
        Jp2Boxes(b, 12, b.Length, largest, 0);
        return largest.Result();
    }

    private static void Jp2Boxes(ReadOnlySpan<byte> b, long at, long end, Largest largest, int depth)
    {
        // a box cut short ends the walk; what was read before it is kept
        for (var n = 0; n < MaxChunks && at + 8 <= end; n++)
        {
            long length = BinaryPrimitives.ReadUInt32BigEndian(b[(int)at..]);
            var type = b.Slice((int)at + 4, 4);
            var header = 8L;
            if (length == 1)
            {
                if (at + 16 > end)
                {
                    return;
                }
                length = (long)Math.Min(BinaryPrimitives.ReadUInt64BigEndian(b[(int)(at + 8)..]), long.MaxValue);
                header = 16;
            }
            else if (length == 0)
            {
                length = end - at;
            }
            if (length < header)
            {
                return;
            }
            // a length past the end reads to the end, and ends the walk there (at + length could overflow)
            var contentEnd = length > end - at ? end : at + length;
            var content = at + header;
            if (type.SequenceEqual("ihdr"u8) && content + 8 <= contentEnd)
            {
                largest.Add(BinaryPrimitives.ReadUInt32BigEndian(b[(int)(content + 4)..]), BinaryPrimitives.ReadUInt32BigEndian(b[(int)content..]));
            }
            else if (type.SequenceEqual("jp2h"u8) && depth == 0)
            {
                Jp2Boxes(b, content, contentEnd, largest, depth + 1);
            }
            else if (type.SequenceEqual("jp2c"u8) && contentEnd > content && Siz(b[(int)content..(int)contentEnd]) is { } declared)
            {
                largest.Add(declared.Size.Width, declared.Size.Height, declared.TotalPixels);
            }
            if (length >= end - at)
            {
                return;
            }
            at += length;
        }
    }

    // the image area a codestream's SIZ marker declares: the reference grid less the image offset. A decoder holds each
    // component, so past four, each group of four counts as the area once more
    private static Declared? Siz(ReadOnlySpan<byte> b)
    {
        if (b.Length < 24 || b[0] != 0xFF || b[1] != 0x4F || b[2] != 0xFF || b[3] != 0x51)
        {
            return null;
        }
        long xsiz = BinaryPrimitives.ReadUInt32BigEndian(b[8..]), ysiz = BinaryPrimitives.ReadUInt32BigEndian(b[12..]);
        long xo = BinaryPrimitives.ReadUInt32BigEndian(b[16..]), yo = BinaryPrimitives.ReadUInt32BigEndian(b[20..]);
        if (xo >= xsiz || yo >= ysiz)
        {
            return null;
        }
        long components = b.Length >= 42 ? BinaryPrimitives.ReadUInt16BigEndian(b[40..]) : 0;
        var total = components > 4 ? (long)Math.Min((double)(xsiz - xo) * (ysiz - yo) * ((components + 3) / 4), long.MaxValue) : 0;
        return new Declared(Size(xsiz - xo, ysiz - yo), total);
    }

    private static bool IsSpace(byte c) => c is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n' or 0x0B or 0x0C;

    // the next token of a PNM header, past white space and comments; null at the end
    private static ReadOnlySpan<byte> NextToken(ReadOnlySpan<byte> b, ref int at)
    {
        while (at < b.Length && at < 4096)
        {
            if (IsSpace(b[at]))
            {
                at++;
            }
            else if (b[at] == (byte)'#')
            {
                while (at < b.Length && b[at] != (byte)'\n' && b[at] != (byte)'\r')
                {
                    at++;
                }
            }
            else
            {
                var start = at;
                while (at < b.Length && !IsSpace(b[at]) && b[at] != (byte)'#')
                {
                    at++;
                }
                return b[start..at];
            }
        }
        return default;
    }

    private static long Number(ReadOnlySpan<byte> token)
    {
        if (token.IsEmpty || token.Length > 18)
        {
            return token.Length > 18 && token.IndexOfAnyExceptInRange((byte)'0', (byte)'9') < 0 ? int.MaxValue : -1;
        }
        long value = 0;
        foreach (var c in token)
        {
            if (c is < (byte)'0' or > (byte)'9')
            {
                return -1;
            }
            value = value * 10 + (c - '0');
        }
        return value;
    }

    private static ulong U64(ReadOnlySpan<byte> b, int at, bool little)
        => little ? BinaryPrimitives.ReadUInt64LittleEndian(b[at..]) : BinaryPrimitives.ReadUInt64BigEndian(b[at..]);
    private static uint U32(ReadOnlySpan<byte> b, int at, bool little)
        => little ? BinaryPrimitives.ReadUInt32LittleEndian(b[at..]) : BinaryPrimitives.ReadUInt32BigEndian(b[at..]);
    private static ushort U16(ReadOnlySpan<byte> b, int at, bool little)
        => little ? BinaryPrimitives.ReadUInt16LittleEndian(b[at..]) : BinaryPrimitives.ReadUInt16BigEndian(b[at..]);

    private static uint ReadUInt24(ReadOnlySpan<byte> b) => (uint)(b[0] | b[1] << 8 | b[2] << 16);

    // a declared size past int is taken as int.MaxValue, which no limit allows
    private static ImageSize Size(long width, long height)
        => new((int)Math.Clamp(width, 0, int.MaxValue), (int)Math.Clamp(height, 0, int.MaxValue));
}
