using System.IO.Compression;
using Regira.IO.Compression;
using Regira.IO.Compression.SharpZipLib;
using Regira.IO.Extensions;
using Regira.IO.Storage.Compression;

namespace IO.Testing.Compression;

/// <summary>
/// What reading an archive may unpack, through every reader of the library, at a safe scale: a bomb of 8 MiB of zeros
/// packs into about 8 KB (about 1,000 to 1), which no limit lets through, and each limit is shown on archives of a few
/// megabytes.
/// </summary>
[TestFixture]
[Parallelizable(ParallelScope.All)]
public class ArchiveLimitsTests
{
    private const int MiB = 1 << 20;

    private static byte[] Zip(params (string Name, byte[] Content)[] entries)
    {
        var ms = new MemoryStream();
        using (var archive = new ZipArchive(ms, ZipArchiveMode.Create, true))
        {
            foreach (var (name, content) in entries)
            {
                using var stream = archive.CreateEntry(name, CompressionLevel.SmallestSize).Open();
                stream.Write(content);
            }
        }
        return ms.ToArray();
    }

    private static byte[] Random(int length)
    {
        var bytes = new byte[length];
        new Random(length).NextBytes(bytes);
        return bytes;
    }

    private static byte[] Bomb() => Zip(("zeros.bin", new byte[8 * MiB]));

    // an entry of 1,000 bytes whose headers declare 64 MiB
    private static byte[] DeclaringMore()
    {
        var bytes = Zip(("small.bin", new byte[1000]));
        foreach (var (signature, offset) in new[] { (0x04034b50u, 22), (0x02014b50u, 24) })
        {
            for (var i = 0; i + 4 < bytes.Length; i++)
            {
                if (BitConverter.ToUInt32(bytes, i) == signature)
                {
                    BitConverter.TryWriteBytes(bytes.AsSpan(i + offset, 4), 64u * MiB);
                    break;
                }
            }
        }
        return bytes;
    }

    [Test]
    public void A_Bomb_Packs_About_A_Thousand_To_One()
    {
        var bomb = Bomb();
        Assert.That(8.0 * MiB / bomb.Length, Is.GreaterThan(900));
    }

    [Test]
    public void ZipUtility_Refuses_A_Bomb_By_Its_Ratio()
    {
        var ex = Assert.Throws<InvalidDataException>(() => ZipUtility.Unzip(Bomb().ToBinaryFile()));
        Assert.That(ex!.Message, Does.Contain("ArchiveLimits.MaxCompressionRatio"));
    }

    [Test]
    public void ZipUtility_Takes_A_Bomb_Under_Raised_Limits()
    {
        using var files = ZipUtility.Unzip(Bomb().ToBinaryFile(), new ArchiveLimits { MaxCompressionRatio = 2000 });
        Assert.That(files.Single().Length, Is.EqualTo(8 * MiB));
    }

    [Test]
    public void ZipUtility_Refuses_An_Entry_Past_MaxEntryLength()
    {
        var zip = Zip(("a.bin", Random(2 * MiB)));
        var ex = Assert.Throws<InvalidDataException>(() => ZipUtility.Unzip(zip.ToBinaryFile(), new ArchiveLimits { MaxEntryLength = MiB }));
        Assert.That(ex!.Message, Does.Contain("ArchiveLimits.MaxEntryLength"));
    }

    [Test]
    public void ZipUtility_Refuses_Entries_Past_MaxTotalLength()
    {
        var zip = Zip(("a.bin", Random(MiB)), ("b.bin", Random(MiB + 1)));
        var ex = Assert.Throws<InvalidDataException>(() => ZipUtility.Unzip(zip.ToBinaryFile(), new ArchiveLimits { MaxTotalLength = 3 * MiB / 2 }));
        Assert.That(ex!.Message, Does.Contain("ArchiveLimits.MaxTotalLength"));
    }

    [Test]
    public void ZipUtility_Refuses_More_Entries_Than_The_Default_Before_Reading_One()
    {
        var zip = Zip(Enumerable.Range(0, ArchiveLimits.DefaultMaxEntryCount + 1).Select(i => ($"{i}.txt", Array.Empty<byte>())).ToArray());
        var ex = Assert.Throws<InvalidDataException>(() => ZipUtility.Unzip(zip.ToBinaryFile()));
        Assert.That(ex!.Message, Does.Contain("ArchiveLimits.MaxEntryCount"));
    }

    [Test]
    public void ZipUtility_Extracting_To_Disk_Stops_At_The_Limit()
    {
        var target = Path.Combine(Path.GetTempPath(), $"archive-limits-{Guid.NewGuid():N}");
        try
        {
            Assert.Throws<InvalidDataException>(() => ZipUtility.Unzip(Bomb().ToBinaryFile(), target));
            var written = Directory.EnumerateFiles(target, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length);
            Assert.That(written, Is.LessThanOrEqualTo(2 * MiB));
        }
        finally
        {
            if (Directory.Exists(target)) Directory.Delete(target, true);
        }
    }

    [Test]
    public void ZipUtility_Reads_Ordinary_Archives_As_Before()
    {
        var zip = Zip(("docs/readme.txt", "hello"u8.ToArray()), ("data.bin", Random(MiB)));
        using var files = ZipUtility.Unzip(zip.ToBinaryFile());
        Assert.That(files.Select(f => f.Length), Is.EquivalentTo(new long[] { 5, MiB }));
    }

    // an archive open for update inflates an entry into a buffer of its declared size: that size is refused first
    [Test]
    public async Task ZipFileService_Refuses_A_Declared_Length_Past_The_Limit_Before_Opening_The_Entry()
    {
        using var service = new ZipFileServiceFactory().Create(DeclaringMore().ToMemoryFile(), null, new ArchiveLimits { MaxEntryLength = MiB });
        var ex = await Assert.ThrowsAsync<InvalidDataException>(() => service.GetBytes("small.bin"));
        Assert.That(ex!.Message, Does.Contain("ArchiveLimits.MaxEntryLength"));
    }

    [Test]
    public async Task ZipFileService_Refuses_A_Bomb()
    {
        using var service = new ZipFileServiceFactory().Create(Bomb().ToMemoryFile());
        await Assert.ThrowsAsync<InvalidDataException>(() => service.GetBytes("zeros.bin"));
    }

    [Test]
    public async Task ZipFileService_Counts_An_Entry_Once_However_Often_It_Is_Read()
    {
        using var service = new ZipFileServiceFactory().Create(Zip(("a.bin", Random(MiB))).ToMemoryFile(), null, new ArchiveLimits { MaxTotalLength = 3 * MiB / 2 });
        for (var i = 0; i < 3; i++)
        {
            Assert.That((await service.GetBytes("a.bin"))!.Length, Is.EqualTo(MiB));
        }
    }

    [Test]
    public async Task ZipManager_Refuses_A_Bomb_By_Default()
    {
        var ex = await Assert.ThrowsAsync<InvalidDataException>(() => new ZipManager().Unzip(new MemoryStream(Bomb())));
        Assert.That(ex!.Message, Does.Contain("ArchiveLimits.MaxCompressionRatio"));
    }

    [Test]
    public void ZipManager_MaxUnzippedSize_Defaults_To_The_Total_Limit_And_Null_Lifts_It()
    {
        Assert.Multiple(() =>
        {
            Assert.That(new ZipManager().MaxUnzippedSize, Is.EqualTo(ArchiveLimits.DefaultMaxInMemoryTotalLength));
            Assert.That(new ZipManager { MaxUnzippedSize = null }.MaxUnzippedSize, Is.Null);
            Assert.That(new ZipManager { MaxUnzippedSize = null }.Limits.MaxEntryLength, Is.EqualTo(ArchiveLimits.DefaultMaxEntryLength));
        });
    }

    [Test]
    public void A_Limit_That_Is_Not_Positive_Is_Refused()
    {
        Assert.Multiple(() =>
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => _ = new ArchiveLimits { MaxEntryCount = 0 });
            Assert.Throws<ArgumentOutOfRangeException>(() => _ = new ArchiveLimits { MaxEntryLength = -1 });
            Assert.Throws<ArgumentOutOfRangeException>(() => _ = new ArchiveLimits { MaxTotalLength = 0 });
            Assert.Throws<ArgumentOutOfRangeException>(() => _ = new ArchiveLimits { MaxCompressionRatio = 0 });
        });
    }
}
