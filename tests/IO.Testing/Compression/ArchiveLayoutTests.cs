using System.IO.Compression;
using Regira.IO.Compression;
using Regira.IO.Compression.SharpZipLib;
using Regira.IO.Extensions;
using Regira.IO.Models;
using Regira.IO.Storage.Compression;

namespace IO.Testing.Compression;

/// <summary>
/// Archives that pass every per-entry limit and still unpack to far more than they weigh: many small entries, entries
/// that share their compressed bytes, and an entry whose declared size an archive open for update would allocate when
/// it is written over. At a safe scale: megabytes, never more.
/// </summary>
[TestFixture]
[Parallelizable(ParallelScope.All)]
public class ArchiveLayoutTests
{
    private const int MiB = 1 << 20;

    // 20 entries of 1 MiB of zeros: about 22 KB that unpack to 20 MiB, no entry over the 1 MiB ratio threshold
    private static byte[] SmallEntries(int count = 20)
    {
        var ms = new MemoryStream();
        using (var archive = new ZipArchive(ms, ZipArchiveMode.Create, true))
        {
            for (var i = 0; i < count; i++)
            {
                using var stream = archive.CreateEntry($"zeros{i:D3}.bin", CompressionLevel.SmallestSize).Open();
                stream.Write(new byte[MiB]);
            }
        }
        return ms.ToArray();
    }

    // one stored entry of random bytes, and `count` central-directory records that all point at it
    internal static byte[] Overlapping(int count = 20, int length = 256 * 1024)
    {
        var data = new byte[length];
        new Random(7).NextBytes(data);
        var ms = new MemoryStream();
        using (var archive = new ZipArchive(ms, ZipArchiveMode.Create, true))
        {
            using var stream = archive.CreateEntry("e000", CompressionLevel.NoCompression).Open();
            stream.Write(data);
        }
        var zip = ms.ToArray();
        var eocd = LastIndexOf(zip, 0x06054b50u);
        var cd = (int)BitConverter.ToUInt32(zip, eocd + 16);
        var record = zip[cd..eocd];
        var output = new List<byte>(zip[..cd]);
        for (var i = 0; i < count; i++)
        {
            var copy = (byte[])record.Clone();
            System.Text.Encoding.ASCII.GetBytes($"e{i:D3}").CopyTo(copy, 46);
            output.AddRange(copy);
        }
        var end = zip[eocd..];
        BitConverter.TryWriteBytes(end.AsSpan(8, 2), (ushort)count);
        BitConverter.TryWriteBytes(end.AsSpan(10, 2), (ushort)count);
        BitConverter.TryWriteBytes(end.AsSpan(12, 4), (uint)(record.Length * count));
        output.AddRange(end);
        return [.. output];
    }

    // a stored entry of 1,000 bytes whose headers declare 64 MiB
    private static byte[] DeclaringMore()
    {
        var ms = new MemoryStream();
        using (var archive = new ZipArchive(ms, ZipArchiveMode.Create, true))
        {
            using var stream = archive.CreateEntry("a.txt", CompressionLevel.NoCompression).Open();
            var data = new byte[1000];
            new Random(3).NextBytes(data);
            stream.Write(data);
        }
        var bytes = ms.ToArray();
        foreach (var (signature, offset) in new[] { (0x04034b50u, 22), (0x02014b50u, 24) })
        {
            BitConverter.TryWriteBytes(bytes.AsSpan(LastIndexOf(bytes, signature) + offset, 4), 64u * MiB);
        }
        return bytes;
    }

    private static int LastIndexOf(byte[] bytes, uint signature)
    {
        for (var i = bytes.Length - 4; i >= 0; i--)
        {
            if (BitConverter.ToUInt32(bytes, i) == signature)
            {
                return i;
            }
        }
        throw new InvalidOperationException("signature not found");
    }

    private static long Allocated(Action action)
    {
        var before = GC.GetAllocatedBytesForCurrentThread();
        action();
        return GC.GetAllocatedBytesForCurrentThread() - before;
    }

    [Test]
    public void The_Samples_Are_What_They_Claim()
    {
        Assert.That(SmallEntries().Length, Is.LessThan(64 * 1024));
        using var overlapping = new ZipArchive(new MemoryStream(Overlapping()), ZipArchiveMode.Read);
        Assert.That(overlapping.Entries, Has.Count.EqualTo(20));
        // System.IO.Compression reads every overlapping entry as a whole file
        Assert.That(overlapping.Entries.Sum(e => { using var s = e.Open(); var copy = new MemoryStream(); s.CopyTo(copy); return (int)copy.Length; }), Is.EqualTo(20 * 256 * 1024));
    }

    // --- many small entries: the archive as a whole is held to the ratio -------------------------------------------

    [Test]
    public void ZipUtility_Refuses_Many_Small_Entries_By_The_Archive_Ratio()
    {
        var ex = Assert.Throws<InvalidDataException>(() => ZipUtility.Unzip(SmallEntries().ToBinaryFile()));
        Assert.That(ex!.Message, Does.Contain("ArchiveLimits.MaxCompressionRatio"));
    }

    [Test]
    public void ZipUtility_Refuses_Many_Small_Entries_On_Disk()
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        try
        {
            Assert.Throws<InvalidDataException>(() => ZipUtility.Unzip(SmallEntries().ToBinaryFile(), folder));
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Test]
    public void ZipUtility_Refuses_Many_Small_Entries_Through_An_Open_Archive()
    {
        using var archive = new ZipArchive(new MemoryStream(SmallEntries()), ZipArchiveMode.Read);
        Assert.Throws<InvalidDataException>(() => archive.ExtractFiles());
    }

    [Test]
    public async Task ZipManager_Refuses_Many_Small_Entries()
        => await Assert.ThrowsAsync<InvalidDataException>(() => new ZipManager().Unzip(new MemoryStream(SmallEntries())));

    [Test]
    public async Task ZipFileService_Refuses_Many_Small_Entries()
    {
        using var service = new ZipFileServiceFactory().Create(SmallEntries().ToMemoryFile());
        var ex = await Assert.ThrowsAsync<InvalidDataException>(async () =>
        {
            foreach (var name in await service.List())
            {
                await service.GetBytes(name);
            }
        });
        Assert.That(ex!.Message, Does.Contain("ArchiveLimits.MaxCompressionRatio"));
    }

    [Test]
    public void An_Archive_Unpacking_To_Less_Than_The_Threshold_Is_Not_Held_To_The_Ratio()
    {
        // 1,000 entries of 1 KiB of zeros: about 120 KB for 1,000 KiB, under the 1 MiB floor
        var ms = new MemoryStream();
        using (var archive = new ZipArchive(ms, ZipArchiveMode.Create, true))
        {
            for (var i = 0; i < 1000; i++)
            {
                using var stream = archive.CreateEntry($"{i}.txt", CompressionLevel.SmallestSize).Open();
                stream.Write(new byte[1000]);
            }
        }
        using var files = ZipUtility.Unzip(ms.ToArray().ToBinaryFile());
        Assert.That(files.Count, Is.EqualTo(1000));
    }

    [Test]
    public void A_Raised_Ratio_Lets_Many_Small_Entries_Through()
    {
        using var files = ZipUtility.Unzip(SmallEntries().ToBinaryFile(), new ArchiveLimits { MaxCompressionRatio = 2000 });
        Assert.That(files.Count, Is.EqualTo(20));
    }

    // --- overlapping entries: refused, whatever the limits --------------------------------------------------------

    [Test]
    public void ZipUtility_Refuses_Overlapping_Entries()
    {
        var ex = Assert.Throws<InvalidDataException>(() => ZipUtility.Unzip(Overlapping().ToBinaryFile(), new ArchiveLimits { MaxCompressionRatio = 100_000 }));
        Assert.That(ex!.Message, Does.Contain("share"));
    }

    [Test]
    public void ZipUtility_Refuses_Overlapping_Entries_On_Disk_Before_Writing_Any()
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        try
        {
            Assert.Throws<InvalidDataException>(() => ZipUtility.Unzip(Overlapping().ToBinaryFile(), folder));
            Assert.That(Directory.GetFiles(folder), Is.Empty);
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Test]
    public async Task ZipManager_Refuses_Overlapping_Entries()
        => await Assert.ThrowsAsync<InvalidDataException>(() => new ZipManager().Unzip(new MemoryStream(Overlapping())));

    [Test]
    public async Task ZipFileService_Refuses_Overlapping_Entries()
    {
        using var service = new ZipFileServiceFactory().Create(Overlapping().ToMemoryFile());
        await Assert.ThrowsAsync<InvalidDataException>(() => service.Exists("e000"));
    }

    [Test]
    public void The_Entry_Count_Is_Refused_From_The_End_Record()
    {
        var ex = Assert.Throws<InvalidDataException>(() => ZipUtility.Unzip(Overlapping(50).ToBinaryFile(), new ArchiveLimits { MaxEntryCount = 10 }));
        Assert.That(ex!.Message, Does.Contain("ArchiveLimits.MaxEntryCount"));
    }

    // --- writing over an entry of an archive open for update -------------------------------------------------------

    [Test]
    public async Task ZipFileService_Save_Over_An_Entry_Does_Not_Inflate_It()
    {
        using var service = new ZipFileServiceFactory().Create(DeclaringMore().ToMemoryFile(), null, new ArchiveLimits { MaxEntryLength = MiB, MaxTotalLength = MiB });
        await service.Exists("a.txt");
        var allocated = Allocated(() => service.Save("a.txt", [1, 2, 3]).GetAwaiter().GetResult());
        Assert.That(allocated, Is.LessThan(8 * MiB));
        Assert.That(await service.GetBytes("a.txt"), Is.EqualTo(new byte[] { 1, 2, 3 }));
    }

    [Test]
    public async Task ZipFileService_Move_Onto_An_Entry_Does_Not_Inflate_It()
    {
        using var service = new ZipFileServiceFactory().Create(DeclaringMore().ToMemoryFile());
        await service.Save("b.txt", [4, 5]);
        var allocated = Allocated(() => service.Move("b.txt", "a.txt").GetAwaiter().GetResult());
        Assert.That(allocated, Is.LessThan(8 * MiB));
        Assert.That(await service.GetBytes("a.txt"), Is.EqualTo(new byte[] { 4, 5 }));
    }

    [Test]
    public void ZipUtility_AddFiles_Over_An_Entry_Does_Not_Inflate_It()
    {
        var stream = new MemoryStream();
        stream.Write(DeclaringMore());
        stream.Position = 0;
        var file = new BinaryFileItem { Identifier = "a.txt", Bytes = [7] };
        var allocated = Allocated(() => ZipUtility.AddFiles(stream, [file]));
        Assert.That(allocated, Is.LessThan(8 * MiB));
        stream.Position = 0;
        using var files = ZipUtility.Unzip(stream.ToArray().ToBinaryFile());
        Assert.That(files.Single().GetBytes(), Is.EqualTo(new byte[] { 7 }));
    }

    [Test]
    public async Task ZipBuilder_Over_An_Archive_Does_Not_Inflate_Its_Entries()
    {
        var stream = new MemoryStream(DeclaringMore().Length);
        stream.Write(DeclaringMore());
        stream.Position = 0;
        var before = GC.GetAllocatedBytesForCurrentThread();
        await new ZipBuilder().For(stream).For([new BinaryFileItem { Identifier = "a.txt", Bytes = [8] }]).Build();
        Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.LessThan(8 * MiB));
    }

    // --- a refused extraction to disk leaves no partial file --------------------------------------------------------

    [Test]
    public void A_Refused_Extraction_Removes_The_Entry_It_Was_Writing()
    {
        var ms = new MemoryStream();
        using (var archive = new ZipArchive(ms, ZipArchiveMode.Create, true))
        {
            using (var first = archive.CreateEntry("first.txt").Open())
            {
                first.Write("kept"u8);
            }
            using var big = archive.CreateEntry("big.bin", CompressionLevel.SmallestSize).Open();
            big.Write(new byte[8 * MiB]);
        }
        var folder = Directory.CreateTempSubdirectory().FullName;
        try
        {
            Assert.Throws<InvalidDataException>(() => ZipUtility.Unzip(ms.ToArray().ToBinaryFile(), folder, new ArchiveLimits { MaxEntryLength = 2 * MiB, MaxCompressionRatio = 100_000 }));
            Assert.That(Directory.GetFiles(folder).Select(Path.GetFileName), Is.EqualTo(new[] { "first.txt" }));
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    // --- the layout check's own cost, and an archive behind a prefix ------------------------------------------------

    [Test]
    public void The_Layout_Check_Does_Not_Allocate_The_Declared_Central_Directory()
    {
        // an end record declaring one entry and an 8 MiB central directory at offset 0, over 8 MiB of zeros
        const int size = 8 * MiB;
        var zip = new byte[size + 22];
        BitConverter.TryWriteBytes(zip.AsSpan(size, 4), 0x06054b50u);
        BitConverter.TryWriteBytes(zip.AsSpan(size + 8, 2), (ushort)1);
        BitConverter.TryWriteBytes(zip.AsSpan(size + 10, 2), (ushort)1);
        BitConverter.TryWriteBytes(zip.AsSpan(size + 12, 4), (uint)size);
        var stream = new MemoryStream(zip);

        var allocated = Allocated(() => new ArchiveReadBudget(new ArchiveLimits(), zip.Length).CheckZipLayout(stream));

        Assert.That(allocated, Is.LessThan(MiB));
    }

    private static byte[] Prefixed(byte[] zip) => [.. new byte[64 * 1024], .. zip];

    [Test]
    public async Task ZipManager_Refuses_Overlapping_Entries_Behind_A_Prefix()
    {
        var ex = await AssertThrowsAsync(() => new ZipManager().Unzip(new MemoryStream(Prefixed(Overlapping()))));
        Assert.That(ex.Message, Does.Contain("share"));
    }

    [Test]
    public async Task ZipManager_Reads_An_Archive_Behind_A_Prefix()
    {
        var a = new byte[3000];
        new Random(5).NextBytes(a);
        var zip = ZipUtility.Zip([new BinaryFileItem { FileName = "a.bin", Bytes = a }, new BinaryFileItem { FileName = "b.txt", Bytes = "b"u8.ToArray() }]).GetBytes()!;

        var files = await new ZipManager().Unzip(new MemoryStream(Prefixed(zip)));

        Assert.That(files.Select(x => x.FileName ?? x.Identifier), Is.EquivalentTo(new[] { "a.bin", "b.txt" }));
    }

    // --- where a reader may take the central directory from: every place is checked -------------------------------

    // bytes between the directory and the end record, whose offset and size are left as they were
    private static byte[] WithGap(byte[] zip, int gap)
    {
        var eocd = LastIndexOf(zip, 0x06054b50u);
        return [.. zip[..eocd], .. new byte[gap], .. zip[eocd..]];
    }

    // the overlapping directory, then a decoy directory of one entry that the end record names, and a ZIP64 end record
    // and locator that name the overlapping one; the end record's disk numbers optionally 0xFFFF
    private static byte[] WithDecoyAndZip64(bool diskNumbers)
    {
        var zip = Overlapping();
        var eocd = LastIndexOf(zip, 0x06054b50u);
        var cd = (int)BitConverter.ToUInt32(zip, eocd + 16);
        var cdSize = (int)BitConverter.ToUInt32(zip, eocd + 12);
        var count = BitConverter.ToUInt16(zip, eocd + 10);
        var firstRecordLength = 46 + BitConverter.ToUInt16(zip, cd + 28) + BitConverter.ToUInt16(zip, cd + 30) + BitConverter.ToUInt16(zip, cd + 32);
        var decoy = zip[cd..(cd + firstRecordLength)];
        var output = new List<byte>(zip[..eocd]);
        var decoyAt = output.Count;
        output.AddRange(decoy);
        var zip64At = output.Count;
        var record = new byte[56];
        BitConverter.TryWriteBytes(record.AsSpan(0), 0x06064b50u);
        BitConverter.TryWriteBytes(record.AsSpan(4), 44ul);
        BitConverter.TryWriteBytes(record.AsSpan(12), (ushort)45);
        BitConverter.TryWriteBytes(record.AsSpan(14), (ushort)45);
        BitConverter.TryWriteBytes(record.AsSpan(24), (ulong)count);
        BitConverter.TryWriteBytes(record.AsSpan(32), (ulong)count);
        BitConverter.TryWriteBytes(record.AsSpan(40), (ulong)cdSize);
        BitConverter.TryWriteBytes(record.AsSpan(48), (ulong)cd);
        output.AddRange(record);
        var locator = new byte[20];
        BitConverter.TryWriteBytes(locator.AsSpan(0), 0x07064b50u);
        BitConverter.TryWriteBytes(locator.AsSpan(8), (ulong)zip64At);
        BitConverter.TryWriteBytes(locator.AsSpan(16), 1u);
        output.AddRange(locator);
        var end = zip[eocd..];
        BitConverter.TryWriteBytes(end.AsSpan(8, 2), (ushort)1);
        BitConverter.TryWriteBytes(end.AsSpan(10, 2), (ushort)1);
        BitConverter.TryWriteBytes(end.AsSpan(12, 4), (uint)decoy.Length);
        BitConverter.TryWriteBytes(end.AsSpan(16, 4), (uint)decoyAt);
        if (diskNumbers)
        {
            BitConverter.TryWriteBytes(end.AsSpan(4, 2), ushort.MaxValue);
            BitConverter.TryWriteBytes(end.AsSpan(6, 2), ushort.MaxValue);
        }
        output.AddRange(end);
        return [.. output];
    }

    // the end record declares a directory larger than the file holds
    private static byte[] WithDirectorySizePastTheEnd(byte[] zip)
    {
        var bytes = (byte[])zip.Clone();
        var eocd = LastIndexOf(bytes, 0x06054b50u);
        BitConverter.TryWriteBytes(bytes.AsSpan(eocd + 12, 4), BitConverter.ToUInt32(bytes, eocd + 12) + 1024u);
        return bytes;
    }

    private static IEnumerable<TestCaseData> Misplaced()
    {
        yield return new TestCaseData(WithGap(Overlapping(), 16)).SetName("{m}(16 bytes before the end record)");
        yield return new TestCaseData(WithGap(Overlapping(), 64 * 1024)).SetName("{m}(64 KiB before the end record)");
        yield return new TestCaseData(WithDecoyAndZip64(false)).SetName("{m}(a decoy end record and a ZIP64 record)");
        yield return new TestCaseData(WithDecoyAndZip64(true)).SetName("{m}(a decoy end record with disk numbers 0xFFFF)");
        yield return new TestCaseData(WithDirectorySizePastTheEnd(Overlapping())).SetName("{m}(a directory size past the end)");
    }

    [TestCaseSource(nameof(Misplaced))]
    public void ZipUtility_Refuses_Overlapping_Entries_Wherever_The_Directory_Is_Read(byte[] zip)
    {
        var ex = Assert.Throws<InvalidDataException>(() => ZipUtility.Unzip(zip.ToBinaryFile(), new ArchiveLimits { MaxCompressionRatio = 100_000 }));
        Assert.That(ex!.Message, Does.Contain("share"));
    }

    [TestCaseSource(nameof(Misplaced))]
    public async Task ZipFileService_Refuses_Overlapping_Entries_Wherever_The_Directory_Is_Read(byte[] zip)
    {
        using var service = new ZipFileServiceFactory().Create(zip.ToMemoryFile());
        var ex = await AssertThrowsAsync(() => service.Exists("e000"));
        Assert.That(ex.Message, Does.Contain("share"));
    }

    [TestCaseSource(nameof(Misplaced))]
    public async Task ZipManager_Refuses_Overlapping_Entries_Wherever_The_Directory_Is_Read(byte[] zip)
    {
        var ex = await AssertThrowsAsync(() => new ZipManager().Unzip(new MemoryStream(zip)));
        Assert.That(ex.Message, Does.Contain("share"));
    }

    // what the readers write: a ZIP64 archive, and one with a gap the check reads twice, still open
    [Test]
    public async Task Archives_Of_Every_Writer_Still_Open()
    {
        var a = new byte[3000];
        new Random(5).NextBytes(a);
        var ms = new MemoryStream();
        using (var output = new ICSharpCode.SharpZipLib.Zip.ZipOutputStream(ms) { IsStreamOwner = false })
        {
            output.UseZip64 = ICSharpCode.SharpZipLib.Zip.UseZip64.On;
            foreach (var name in new[] { "a.bin", "b.bin" })
            {
                output.PutNextEntry(new ICSharpCode.SharpZipLib.Zip.ZipEntry(name));
                output.Write(a);
            }
        }
        var zip64 = ms.ToArray();
        var plain = ZipUtility.Zip(new[] { "a", "b", "c" }.Select(n => new BinaryFileItem { FileName = n, Bytes = a }).ToArray()).GetBytes()!;

        Assert.That(ZipUtility.Unzip(zip64.ToBinaryFile()).Count(), Is.EqualTo(2), "ZIP64, ZipUtility");
        Assert.That((await new ZipManager().Unzip(new MemoryStream(zip64))).Count(), Is.EqualTo(2), "ZIP64, ZipManager");
        Assert.That(ZipUtility.Unzip(WithGap(plain, 16).ToBinaryFile()).Count(), Is.EqualTo(3), "a gap, ZipUtility");
        Assert.That((await new ZipManager().Unzip(new MemoryStream(Prefixed(plain)))).Count(), Is.EqualTo(3), "a prefix, ZipManager");
    }

    // the overlapping directory named by the end record, and a ZIP64 record and locator naming a decoy of one entry;
    // the end record's fields named in `saturate` are 0xFFFF(FFFF): .NET still takes the end record's own offset for a
    // saturated size, or disk number without a count, and the check reads it whatever the combination
    private static byte[] WithZip64Decoy(string saturate)
    {
        var zip = Overlapping();
        var eocd = LastIndexOf(zip, 0x06054b50u);
        var cd = (int)BitConverter.ToUInt32(zip, eocd + 16);
        var firstRecordLength = 46 + BitConverter.ToUInt16(zip, cd + 28) + BitConverter.ToUInt16(zip, cd + 30) + BitConverter.ToUInt16(zip, cd + 32);
        var decoy = zip[cd..(cd + firstRecordLength)];
        var output = new List<byte>(zip[..eocd]);
        var decoyAt = output.Count;
        output.AddRange(decoy);
        var zip64At = output.Count;
        output.AddRange(Zip64Record(1, decoy.Length, decoyAt));
        output.AddRange(Locator(zip64At, 1));
        var end = zip[eocd..];
        // the end record keeps naming the overlapping directory, before the decoy and the ZIP64 records
        if (saturate.Contains('C'))
        {
            BitConverter.TryWriteBytes(end.AsSpan(8, 2), ushort.MaxValue);
            BitConverter.TryWriteBytes(end.AsSpan(10, 2), ushort.MaxValue);
        }
        if (saturate.Contains('S'))
        {
            BitConverter.TryWriteBytes(end.AsSpan(12, 4), uint.MaxValue);
        }
        if (saturate.Contains('D'))
        {
            BitConverter.TryWriteBytes(end.AsSpan(4, 2), ushort.MaxValue);
            BitConverter.TryWriteBytes(end.AsSpan(6, 2), ushort.MaxValue);
        }
        output.AddRange(end);
        return [.. output];
    }

    private static byte[] Zip64Record(long count, long size, long offset)
    {
        var record = new byte[56];
        BitConverter.TryWriteBytes(record.AsSpan(0), 0x06064b50u);
        BitConverter.TryWriteBytes(record.AsSpan(4), 44ul);
        BitConverter.TryWriteBytes(record.AsSpan(12), (ushort)45);
        BitConverter.TryWriteBytes(record.AsSpan(14), (ushort)45);
        BitConverter.TryWriteBytes(record.AsSpan(24), (ulong)count);
        BitConverter.TryWriteBytes(record.AsSpan(32), (ulong)count);
        BitConverter.TryWriteBytes(record.AsSpan(40), (ulong)size);
        BitConverter.TryWriteBytes(record.AsSpan(48), (ulong)offset);
        return record;
    }

    private static byte[] Locator(long zip64At, uint disks)
    {
        var locator = new byte[20];
        BitConverter.TryWriteBytes(locator.AsSpan(0), 0x07064b50u);
        BitConverter.TryWriteBytes(locator.AsSpan(8), (ulong)zip64At);
        BitConverter.TryWriteBytes(locator.AsSpan(16), disks);
        return locator;
    }

    private static IEnumerable<TestCaseData> SaturatedBesideADecoy()
    {
        foreach (var saturate in new[] { "S", "D", "C", "CS", "DS", "CD", "CDS" })
        {
            yield return new TestCaseData(WithZip64Decoy(saturate)).SetName($"{{m}}({saturate})");
        }
    }

    [TestCaseSource(nameof(SaturatedBesideADecoy))]
    public void ZipUtility_Reads_The_End_Records_Own_Directory_Beside_A_ZIP64_Decoy(byte[] zip)
    {
        var ex = Assert.Throws<InvalidDataException>(() => ZipUtility.Unzip(zip.ToBinaryFile(), new ArchiveLimits { MaxCompressionRatio = 100_000 }));
        Assert.That(ex!.Message, Does.Contain("share"));
    }

    [TestCaseSource(nameof(SaturatedBesideADecoy))]
    public async Task ZipFileService_Reads_The_End_Records_Own_Directory_Beside_A_ZIP64_Decoy(byte[] zip)
    {
        using var service = new ZipFileServiceFactory().Create(zip.ToMemoryFile());
        var ex = await AssertThrowsAsync(() => service.Exists("e000"));
        Assert.That(ex.Message, Does.Contain("share"));
    }

    [TestCaseSource(nameof(SaturatedBesideADecoy))]
    public async Task ZipManager_Reads_The_End_Records_Own_Directory_Beside_A_ZIP64_Decoy(byte[] zip)
    {
        var ex = await AssertThrowsAsync(() => new ZipManager().Unzip(new MemoryStream(zip)));
        Assert.That(ex.Message, Does.Contain("share"));
    }

    // `entries` empty entries, one ZIP64 record naming their directory, `locators` locators 16 bytes apart that all
    // name it (each one's disk-count field is the next one's signature), the last directly before a saturated end record
    private static byte[] ManyLocators(int entries, int locators)
    {
        var ms = new MemoryStream();
        using (var archive = new ZipArchive(ms, ZipArchiveMode.Create, true))
        {
            for (var i = 0; i < entries; i++)
            {
                archive.CreateEntry($"e{i:D5}");
            }
        }
        var zip = ms.ToArray();
        var eocd = LastIndexOf(zip, 0x06054b50u);
        var cd = BitConverter.ToUInt32(zip, eocd + 16);
        var cdSize = BitConverter.ToUInt32(zip, eocd + 12);
        var output = new List<byte>(zip[..eocd]);
        var zip64At = output.Count;
        output.AddRange(Zip64Record(entries, cdSize, cd));
        for (var i = 0; i < locators; i++)
        {
            var locator = Locator(zip64At, 1);
            output.AddRange(i == locators - 1 ? locator : locator[..16]);
        }
        var end = zip[eocd..];
        BitConverter.TryWriteBytes(end.AsSpan(8, 2), ushort.MaxValue);
        BitConverter.TryWriteBytes(end.AsSpan(10, 2), ushort.MaxValue);
        BitConverter.TryWriteBytes(end.AsSpan(12, 4), uint.MaxValue);
        BitConverter.TryWriteBytes(end.AsSpan(16, 4), uint.MaxValue);
        output.AddRange(end);
        return [.. output];
    }

    // a seekable stream that counts the bytes read from it
    private sealed class CountingStream(byte[] bytes) : MemoryStream(bytes, false)
    {
        public long BytesRead { get; private set; }
        public override int Read(byte[] buffer, int offset, int count) => Counted(base.Read(buffer, offset, count));
        public override int Read(Span<byte> buffer) => Counted(base.Read(buffer));
        public override int ReadByte()
        {
            var value = base.ReadByte();
            Counted(value >= 0 ? 1 : 0);
            return value;
        }
        private int Counted(int read)
        {
            BytesRead += read;
            return read;
        }
    }

    // the work done: bytes read where the reader checks the stream it is given, and bytes allocated where it checks a
    // copy (ZipUtility and ZipFileService), since the check allocates a buffer for each record it walks
    private static readonly Func<byte[], long>[] ReadThrough =
    [
        zip => Allocated(() => ZipUtility.Unzip(zip.ToBinaryFile())),
        zip => Allocated(() =>
        {
            using var service = new ZipFileServiceFactory().Create(zip.ToMemoryFile());
            service.Exists("e00000").GetAwaiter().GetResult();
        }),
        zip =>
        {
            using var stream = new CountingStream(zip);
            new ZipManager().Unzip(stream).GetAwaiter().GetResult();
            return stream.BytesRead;
        },
    ];

    // many locators naming one ZIP64 record cost what one does: the directory is walked once per place a reader takes it
    [TestCase(0, TestName = "{m}(ZipUtility)")]
    [TestCase(1, TestName = "{m}(ZipFileService)")]
    [TestCase(2, TestName = "{m}(ZipManager)")]
    public void Many_ZIP64_Locators_Cost_What_One_Does(int reader)
    {
        var one = ReadThrough[reader](ManyLocators(2000, 1));
        var many = ReadThrough[reader](ManyLocators(2000, 257));

        Assert.That(many, Is.LessThan(one * 2), $"one locator: {one:N0}; 257: {many:N0}");
    }

    // the layout check itself: no more than four directories' worth of records, whatever the locators
    [Test]
    public void The_Layout_Check_Walks_A_Directory_Once_However_Many_Locators_Name_It()
    {
        using var one = new CountingStream(ManyLocators(2000, 1));
        using var many = new CountingStream(ManyLocators(2000, 257));
        new ArchiveReadBudget(ArchiveLimits.InMemory).CheckZipLayout(one);
        new ArchiveReadBudget(ArchiveLimits.InMemory).CheckZipLayout(many);

        Assert.That(many.BytesRead, Is.LessThan(one.BytesRead * 2), $"one locator: {one.BytesRead:N0} bytes read; 257: {many.BytesRead:N0}");
    }

    private static async Task<InvalidDataException> AssertThrowsAsync(Func<Task> action)
        => (await Assert.ThrowsAsync<InvalidDataException>(async () => await action()))!;

    // --- replacing an entry keeps its Unix mode and comment ---------------------------------------------------------

    [Test]
    public void Replacing_An_Entry_Keeps_Its_Unix_Mode_And_Comment()
    {
        var ms = new MemoryStream();
        using (var archive = new ZipArchive(ms, ZipArchiveMode.Create, true))
        {
            var entry = archive.CreateEntry("run.sh");
            entry.ExternalAttributes = unchecked((int)0x81ED0000);
            entry.Comment = "kept";
            using var stream = entry.Open();
            stream.Write("old"u8);
        }

        ZipUtility.AddFiles(ms, [new BinaryFileItem { FileName = "run.sh", Bytes = "new content"u8.ToArray() }]);

        ms.Position = 0;
        using var read = new ZipArchive(ms, ZipArchiveMode.Read);
        var replaced = read.GetEntry("run.sh")!;
        Assert.That(replaced.ExternalAttributes, Is.EqualTo(unchecked((int)0x81ED0000)));
        Assert.That(replaced.Comment, Is.EqualTo("kept"));
        using var reader = new StreamReader(replaced.Open());
        Assert.That(reader.ReadToEnd(), Is.EqualTo("new content"));
    }

    // --- ZipManager.MaxUnzippedSize --------------------------------------------------------------------------------

    [Test]
    public async Task ZipManager_MaxUnzippedSize_Holds_Whatever_The_Initializer_Order()
    {
        var first = new ZipManager { MaxUnzippedSize = 1000, Limits = new ArchiveLimits() };
        var second = new ZipManager { Limits = new ArchiveLimits(), MaxUnzippedSize = 1000 };
        Assert.That(first.MaxUnzippedSize, Is.EqualTo(1000));
        Assert.That(second.MaxUnzippedSize, Is.EqualTo(1000));
        var bytes = new byte[2000];
        new Random(1).NextBytes(bytes);
        var zip = ZipUtility.Zip([new BinaryFileItem { FileName = "a.bin", Bytes = bytes }]).GetBytes()!;
        await Assert.ThrowsAsync<InvalidDataException>(() => first.Unzip(new MemoryStream(zip)));
        await Assert.ThrowsAsync<InvalidDataException>(() => second.Unzip(new MemoryStream(zip)));
    }

    [Test]
    public void ZipManager_MaxUnzippedSize_Leaves_Shared_Limits_Alone()
    {
        var shared = new ArchiveLimits();
        _ = new ZipManager { Limits = shared, MaxUnzippedSize = 5000 };
        Assert.That(shared.MaxTotalLength, Is.EqualTo(ArchiveLimits.DefaultMaxTotalLength));
    }
}
