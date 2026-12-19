using System.Buffers.Binary;

namespace Regira.IO.Compression;

/// <summary>
/// The layout of a ZIP as its end record and central directory declare it, read without inflating anything: the entry
/// count, and whether two entries share compressed bytes, at every place a reader may take the central directory from.
/// A stream without an end record, which no reader opens, is left to the reader.
/// </summary>
internal static class ZipLayout
{
    internal sealed record Result(long EntryCount, bool Overlaps);

    private const uint EndRecord = 0x06054b50;
    private const uint Zip64Locator = 0x07064b50;
    private const uint Zip64EndRecord = 0x06064b50;
    private const uint CentralHeader = 0x02014b50;
    private const uint LocalHeader = 0x04034b50;

    /// <summary>
    /// The entry count of the ZIP in <paramref name="zip"/> and whether entries overlap; <c>null</c> when it holds no
    /// end record, which no reader opens. The central directory is read wherever a reader may take it from: at the end
    /// record's offset as declared, unless that offset is saturated (.NET); shifted by the bytes between the directory
    /// and the end record, as SharpZipLib reads an archive behind a prefix (a self-extractor), unless a saturated field
    /// sends it to a ZIP64 record; and at the offset of the ZIP64 end record named by the locator exactly 20 bytes before
    /// the end record (.NET) and by the first locator found searching back up to 4 KiB (SharpZipLib). The largest count
    /// and any overlap count. Each place is walked once, and all walks together read at most four directories' worth.
    /// Each directory is walked as the readers walk it, by signature and bounded by the stream, not by the size the end
    /// record declares, one record at a time (its fixed header, and its extra field only for a ZIP64 value) and at most
    /// <paramref name="maxEntries"/> + 1 records, so memory grows with the entries read, never with what is declared.
    /// </summary>
    public static Result? Read(Stream zip, int maxEntries)
    {
        var length = zip.Length;
        if (length < 22)
        {
            return null;
        }
        var tailStart = Math.Max(0, length - (22 + ushort.MaxValue));
        if (ReadAt(zip, tailStart, (int)(length - tailStart)) is not { } tail)
        {
            return null;
        }
        var end = -1;
        for (var i = tail.Length - 22; i >= 0; i--)
        {
            if (U32(tail, i) == EndRecord)
            {
                end = i;
                break;
            }
        }
        if (end < 0)
        {
            return null;
        }
        var endAt = tailStart + end;

        // (declared count, directory offset, shift of every offset)
        var readings = new List<(long Count, long Offset, long Shift)>();
        // the ZIP64 end records a reader follows: the one the locator exactly 20 bytes before the end record names (.NET),
        // and the one the first locator found searching back up to 4 KiB names (SharpZipLib); any other locator in
        // between is read by no reader
        var zip64Found = false;
        var windowStart = Math.Max(0, endAt - 20 - 4096);
        if (ReadAt(zip, windowStart, (int)(endAt - windowStart)) is { } window)
        {
            var exact = window.Length - 20;
            var first = -1;
            for (var i = exact; i >= 0 && first < 0; i--)
            {
                if (U32(window, i) == Zip64Locator)
                {
                    first = i;
                }
            }
            foreach (var at in first == exact ? [exact] : new[] { exact, first })
            {
                if (at < 0
                    || U32(window, at) != Zip64Locator
                    || ReadAt(zip, (long)Math.Min(U64(window, at + 8), long.MaxValue), 56) is not { } record
                    || U32(record, 0) != Zip64EndRecord)
                {
                    continue;
                }
                zip64Found = true;
                readings.Add(((long)Math.Min(U64(record, 32), long.MaxValue), (long)Math.Min(U64(record, 48), long.MaxValue), 0));
            }
        }
        long count = U16(tail, end + 10);
        long directorySize = U32(tail, end + 12);
        long directoryOffset = U32(tail, end + 16);
        var countSaturated = count == ushort.MaxValue;
        var sizeSaturated = directorySize == uint.MaxValue;
        var offsetSaturated = directoryOffset == uint.MaxValue;
        var disksSaturated = U16(tail, end + 4) == ushort.MaxValue || U16(tail, end + 6) == ushort.MaxValue;
        // .NET takes the end record's own offset unless that offset is saturated (with a saturated count or disk number
        // and a ZIP64 record it follows that record, read above); a saturated size alone it ignores
        if (!offsetSaturated)
        {
            // a saturated count stands for the ZIP64 record's, when there is one; without one .NET expects 65,535 entries
            readings.Add((countSaturated && zip64Found ? 0 : count, directoryOffset, 0));
            // SharpZipLib shifts the directory by the bytes between it and the end record (a prefix before the archive,
            // or bytes in between). It follows a ZIP64 locator directly before the end record whatever the fields say;
            // the shifted place is left out here only when a saturated field points there too, and is walked as well
            // in every other case, which costs one more walk and misses nothing
            var sharpZipLibFollowsZip64 = zip64Found && (countSaturated || sizeSaturated || disksSaturated);
            if (!sharpZipLibFollowsZip64 && !sizeSaturated && directoryOffset + directorySize < endAt)
            {
                var shift = endAt - (directoryOffset + directorySize);
                readings.Add((countSaturated ? 0 : count, directoryOffset + shift, shift));
            }
        }

        // each place walked once, and every walk together held to four directories' worth of records
        var budget = 4L * (maxEntries + 1L);
        var most = 0L;
        foreach (var group in readings.GroupBy(r => (r.Offset, r.Shift)))
        {
            var declared = group.Max(r => r.Count);
            if (declared > maxEntries)
            {
                return new Result(declared, false);
            }
            var (records, overlaps) = Walk(zip, group.Key.Offset, group.Key.Shift, (int)Math.Min(maxEntries, budget - 1));
            budget -= records;
            if (overlaps)
            {
                return new Result(Math.Max(declared, records), true);
            }
            most = Math.Max(most, Math.Max(declared, records));
            if (budget <= 0)
            {
                break;
            }
        }
        return new Result(most, false);
    }

    /// <summary>
    /// Walks the central directory at <paramref name="directoryOffset"/> by signature, to the first record without one
    /// or the end of the stream, reading at most <paramref name="maxEntries"/> + 1 records; returns how many it read and
    /// whether two of them share compressed bytes.
    /// </summary>
    private static (long Records, bool Overlaps) Walk(Stream zip, long directoryOffset, long shift, int maxEntries)
    {
        var length = zip.Length;
        var spans = new List<(long Start, long End)>();
        var records = 0;
        for (var p = directoryOffset; p >= 0 && p <= length - 46 && records <= maxEntries; records++)
        {
            if (ReadAt(zip, p, 46) is not { } header || U32(header, 0) != CentralHeader)
            {
                break;
            }
            long compressed = U32(header, 20);
            long uncompressed = U32(header, 24);
            long offset = U32(header, 42);
            int nameLength = U16(header, 28), extraLength = U16(header, 30), commentLength = U16(header, 32);
            var extraStart = p + 46 + nameLength;
            if (extraStart + extraLength > length)
            {
                break;
            }
            if (compressed == uint.MaxValue || uncompressed == uint.MaxValue || offset == uint.MaxValue)
            {
                if (ReadAt(zip, extraStart, extraLength) is not { } extra)
                {
                    break;
                }
                Zip64Values(extra, ref uncompressed, ref compressed, ref offset);
            }
            offset += shift;
            if (offset >= 0 && compressed >= 0 && ReadAt(zip, offset, 30) is { } local && U32(local, 0) == LocalHeader)
            {
                var dataStart = offset + 30 + U16(local, 26) + U16(local, 28);
                spans.Add((offset, dataStart + compressed));
            }
            p = extraStart + extraLength + commentLength;
        }

        spans.Sort((a, b) => a.Start.CompareTo(b.Start));
        for (var i = 1; i < spans.Count; i++)
        {
            if (spans[i].Start < spans[i - 1].End)
            {
                return (records, true);
            }
        }
        return (records, false);
    }

    // the ZIP64 extended information field holds, in this order, each value its header left at 0xFFFFFFFF
    private static void Zip64Values(ReadOnlySpan<byte> extra, ref long uncompressed, ref long compressed, ref long offset)
    {
        for (var q = 0; q + 4 <= extra.Length;)
        {
            int id = BinaryPrimitives.ReadUInt16LittleEndian(extra[q..]);
            int size = BinaryPrimitives.ReadUInt16LittleEndian(extra[(q + 2)..]);
            if (q + 4 + size > extra.Length)
            {
                return;
            }
            if (id == 1)
            {
                var field = extra.Slice(q + 4, size);
                var r = 0;
                if (uncompressed == uint.MaxValue && r + 8 <= field.Length)
                {
                    uncompressed = (long)Math.Min(BinaryPrimitives.ReadUInt64LittleEndian(field[r..]), long.MaxValue);
                    r += 8;
                }
                if (compressed == uint.MaxValue && r + 8 <= field.Length)
                {
                    compressed = (long)Math.Min(BinaryPrimitives.ReadUInt64LittleEndian(field[r..]), long.MaxValue);
                    r += 8;
                }
                if (offset == uint.MaxValue && r + 8 <= field.Length)
                {
                    offset = (long)Math.Min(BinaryPrimitives.ReadUInt64LittleEndian(field[r..]), long.MaxValue);
                }
                return;
            }
            q += 4 + size;
        }
    }

    private static byte[]? ReadAt(Stream zip, long offset, int count)
    {
        if (offset < 0 || count < 0 || offset > zip.Length - count)
        {
            return null;
        }
        zip.Position = offset;
        var buffer = new byte[count];
        try
        {
            zip.ReadExactly(buffer);
        }
        catch (EndOfStreamException)
        {
            return null;
        }
        return buffer;
    }

    private static ushort U16(byte[] bytes, int at) => BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(at));
    private static uint U32(byte[] bytes, int at) => BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(at));
    private static ulong U64(byte[] bytes, int at) => BinaryPrimitives.ReadUInt64LittleEndian(bytes.AsSpan(at));
}
