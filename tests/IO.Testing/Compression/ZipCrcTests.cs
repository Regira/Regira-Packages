using System.IO.Compression;
using System.Text;
using Regira.IO.Extensions;
using Regira.IO.Storage.Compression;

namespace IO.Testing.Compression;

/// <summary>
/// An entry whose data no longer matches the CRC-32 its archive records. From .NET 11, <see cref="ZipArchive"/> checks
/// that CRC when an entry is read to its end and throws <see cref="InvalidDataException"/>; earlier runtimes return the
/// damaged bytes as if they were the file. The archive itself stays valid: only one byte of the stored data changes.
/// </summary>
[TestFixture]
[Parallelizable(ParallelScope.All)]
public class ZipCrcTests
{
    private const string EntryName = "dir1/file1.txt";
    private const string Content = "CRC-checked content of the only entry in this archive.";
    // the first character's case flipped, which keeps the archive valid and breaks the CRC
    private const string DamagedContent = "cRC-checked content of the only entry in this archive.";

    [Test]
    public void Intact_Archive_Unzips_As_Written()
    {
        using var zipStream = CreateArchive(damage: false);

        var files = ZipUtility.Unzip(zipStream.ToBinaryFile());

        Assert.That(Encoding.ASCII.GetString(files.Single().GetBytes()!), Is.EqualTo(Content));
    }

    [Test]
    public void ZipUtility_Unzip_Of_A_Damaged_Entry()
    {
        using var zipStream = CreateArchive(damage: true);
        var zip = zipStream.ToBinaryFile();

#if NET11_0_OR_GREATER
        Assert.Throws<InvalidDataException>(() => ZipUtility.Unzip(zip));
#else
        var files = ZipUtility.Unzip(zip);
        Assert.That(Encoding.ASCII.GetString(files.Single().GetBytes()!), Is.EqualTo(DamagedContent));
#endif
    }

    [Test]
    public void ZipUtility_ExtractFiles_Of_A_Damaged_Entry()
    {
        using var zipStream = CreateArchive(damage: true);
        using var archive = new ZipArchive(zipStream, ZipArchiveMode.Read, true);

#if NET11_0_OR_GREATER
        Assert.Throws<InvalidDataException>(() => archive.ExtractFiles());
#else
        Assert.That(Encoding.ASCII.GetString(archive.ExtractFiles().Single().GetBytes()!), Is.EqualTo(DamagedContent));
#endif
    }

    [Test]
    public async Task ZipFileService_GetBytes_Of_A_Damaged_Entry()
    {
        // expandable: ZipFileService opens its archive for update
        using var zipStream = CreateArchive(damage: true);
        using var zipService = new ZipFileService(new ZipFileCommunicator { SourceFile = zipStream.ToMemoryFile() });

        Assert.That(await zipService.Exists(EntryName), Is.True, "the archive's directory still reads");
#if NET11_0_OR_GREATER
        await Assert.ThrowsAsync<InvalidDataException>(() => zipService.GetBytes(EntryName));
#else
        Assert.That(Encoding.ASCII.GetString((await zipService.GetBytes(EntryName))!), Is.EqualTo(DamagedContent));
#endif
    }

    /// <summary>
    /// One entry, stored without compression so its bytes appear as written; with <paramref name="damage"/>, the first
    /// byte of that data is changed after the archive is written, so its recorded CRC-32 no longer matches.
    /// </summary>
    private static MemoryStream CreateArchive(bool damage)
    {
        var content = Encoding.ASCII.GetBytes(Content);
        var written = new MemoryStream();
        using (var archive = new ZipArchive(written, ZipArchiveMode.Create, true))
        {
            using var entryStream = archive.CreateEntry(EntryName, CompressionLevel.NoCompression).Open();
            entryStream.Write(content);
        }

        var bytes = written.ToArray();
        if (damage)
        {
            var at = bytes.AsSpan().IndexOf(content);
            Assert.That(at, Is.GreaterThanOrEqualTo(0), "an entry stored without compression holds its bytes as written");
            bytes[at] ^= 0x20;
        }

        // expandable, as an archive opened for update needs
        var zipStream = new MemoryStream();
        zipStream.Write(bytes);
        zipStream.Position = 0;
        return zipStream;
    }
}
