using System.IO.Compression;
using System.Buffers.Binary;

namespace Drawing.Testing.Limits;

/// <summary>Image files built in memory: a PNG of any size packs into a few kilobytes when its pixels are all black.</summary>
public static class TestImages
{
    /// <summary>
    /// A grey-scale PNG of black pixels. Truncated, it holds the header and its first rows only: what a decoder that
    /// sizes its buffer from the header receives from a bomb.
    /// </summary>
    public static byte[] BlackPng(int width, int height, bool truncated = false)
    {
        var ms = new MemoryStream();
        ms.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var ihdr = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr, width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4), height);
        ihdr[8] = 8; // bit depth, colour type 0 (grey)
        Chunk(ms, "IHDR", ihdr);
        var raw = new MemoryStream();
        using (var z = new ZLibStream(raw, CompressionLevel.SmallestSize, true))
        {
            var row = new byte[width + 1]; // filter byte, then the row
            for (var y = 0; y < (truncated ? Math.Min(height, 4) : height); y++) z.Write(row);
        }
        Chunk(ms, "IDAT", raw.ToArray());
        if (!truncated)
        {
            Chunk(ms, "IEND", []);
        }
        return ms.ToArray();
    }

    private static void Chunk(Stream s, string type, byte[] data)
    {
        Span<byte> length = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(length, data.Length);
        s.Write(length);
        var typed = System.Text.Encoding.ASCII.GetBytes(type).Concat(data).ToArray();
        s.Write(typed);
        Span<byte> crc = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crc, Crc32(typed));
        s.Write(crc);
    }

    private static uint Crc32(byte[] bytes)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var b in bytes)
        {
            crc ^= b;
            for (var k = 0; k < 8; k++) crc = (crc & 1) != 0 ? 0xEDB88320u ^ (crc >> 1) : crc >> 1;
        }
        return ~crc;
    }
}
