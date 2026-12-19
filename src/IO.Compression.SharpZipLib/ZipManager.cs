using ICSharpCode.SharpZipLib.Core;
using ICSharpCode.SharpZipLib.Zip;
using Regira.IO.Abstractions;
using Regira.IO.Compression;
using Regira.IO.Extensions;
using Regira.IO.Models;

namespace Regira.IO.Compression.SharpZipLib;

public class ZipManager
{
    /// <summary>
    /// What <see cref="Unzip"/> may unpack from one archive: entries, bytes per entry and in all, and the compression
    /// ratio, per entry and for the archive as a whole (<see cref="ArchiveLimits"/>, <see cref="ArchiveLimits.InMemory"/>
    /// unless set). An archive past one throws <see cref="InvalidDataException"/> naming it, counted while reading, so an
    /// entry's declared size cannot hide it. <see cref="Unzip"/> reads these limits and never changes them.
    /// </summary>
    public ArchiveLimits Limits { get; init; } = ArchiveLimits.InMemory;

    private bool _maxUnzippedSizeSet;
    private readonly long? _maxUnzippedSize;

    /// <summary>
    /// The most bytes <see cref="Unzip"/> extracts from one archive, all entries together: unless set,
    /// <see cref="ArchiveLimits.MaxTotalLength"/> of <see cref="Limits"/> (512 MiB by default). Set, it takes the place of
    /// that limit for this manager, whatever the order of the initializer, and leaves <see cref="Limits"/> as it is.
    /// <c>null</c> lifts this one limit, for an archive you trust; the others stay.
    /// </summary>
    public long? MaxUnzippedSize
    {
        get => _maxUnzippedSizeSet ? _maxUnzippedSize : Limits.MaxTotalLength;
        init
        {
            if (value <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "An archive limit must be positive.");
            }
            _maxUnzippedSize = value;
            _maxUnzippedSizeSet = true;
        }
    }

    // the limits of one Unzip: a copy, so MaxUnzippedSize never writes into an instance the host may share
    private ArchiveLimits UnzipLimits()
        => new()
        {
            MaxEntryCount = Limits.MaxEntryCount,
            MaxEntryLength = Limits.MaxEntryLength,
            MaxCompressionRatio = Limits.MaxCompressionRatio,
            MaxTotalLength = _maxUnzippedSizeSet ? _maxUnzippedSize ?? long.MaxValue : Limits.MaxTotalLength
        };

    /// <summary>
    /// Writes the files to a new ZIP archive, each under its <see cref="INamedFile.FileName"/> with <c>/</c> as the
    /// separator and no leading separator or drive. With a password, every entry is encrypted with AES-256.
    /// </summary>
    /// <returns>The archive, rewound and ready to read</returns>
    /// <exception cref="UnauthorizedAccessException">A file name has a <c>..</c> segment, which <see cref="Unzip"/> would refuse</exception>
    public Stream Zip(IEnumerable<IBinaryFile> files, string? password = null)
    {
        var ms = new MemoryStream();
        // Finish() writes the central directory, without which no reader opens the archive;
        // disposing the stream calls it, and IsStreamOwner = false keeps the archive's own stream open
        using (var zs = new ZipOutputStream(ms) { IsStreamOwner = false })
        {
            var encrypt = !string.IsNullOrEmpty(password);
            zs.Password = encrypt ? password : null;

            foreach (var file in files)
            {
                var name = file.FileName ?? throw new ArgumentException("Every file needs a FileName to name its entry.", nameof(files));
                // the root goes, on every platform; a '..' stays, which Unzip refuses: refuse it here too
                var entry = new ZipEntry(GetContainedName(ZipEntry.CleanName(WithoutRoot(name))));
                if (encrypt)
                {
                    entry.AESKeySize = 256;
                }
                zs.PutNextEntry(entry);

                using var fileStream = file.GetStream();
                if (fileStream != null)
                {
                    StreamUtils.Copy(fileStream, zs, new byte[4096]);
                }
                zs.CloseEntry();
            }
        }

        ms.Position = 0;
        return ms;
    }

    /// <summary>
    /// Reads every file entry of a ZIP archive, decrypting AES and ZipCrypto entries with the password.
    /// Entries are named with <c>/</c> as the separator.
    /// </summary>
    /// <exception cref="UnauthorizedAccessException">An entry's name climbs out of the archive (a <c>..</c> segment) or is rooted</exception>
    /// <exception cref="InvalidDataException">The archive passes one of the <see cref="Limits"/></exception>
    public async Task<BinaryFileCollection> Unzip(Stream zipStream, string? password = null)
    {
        // ZipFile reads the central directory at the end of the archive, so it needs a seekable stream;
        // unlike ZipInputStream it also decrypts AES entries
        var source = zipStream;
        if (!zipStream.CanSeek)
        {
            source = new MemoryStream();
            await zipStream.CopyToAsync(source);
            source.Position = 0;
        }

        var files = new List<BinaryFileItem>();
        // the archive is read from the start of the stream, whatever its position, and so is held to its whole length
        var budget = new ArchiveReadBudget(UnzipLimits(), source.Length);
        // entries that share their bytes, and too many entries, are refused before ZipFile parses the central directory
        budget.CheckZipLayout(source);
        using (var zipFile = new ZipFile(source, leaveOpen: source == zipStream))
        {
            zipFile.Password = string.IsNullOrEmpty(password) ? null : password;
            budget.CheckEntryCount((int)Math.Min(zipFile.Count, int.MaxValue));

            foreach (ZipEntry entry in zipFile)
            {
                budget.CountEntry();
                if (!entry.IsFile)
                {
                    continue;
                }
                // checked before anything of the entry is read
                var name = GetContainedName(entry.Name);

                // copied to the end, counted as it inflates: a single Read may return fewer bytes than the entry holds
                await using var entryStream = budget.Wrap(zipFile.GetInputStream(entry), entry.CompressedSize);
                using var buffer = new MemoryStream();
                await entryStream.CopyToAsync(buffer);
                var bytes = buffer.ToArray();
                files.Add(new BinaryFileItem
                {
                    FileName = name,
                    Bytes = bytes,
                    Length = bytes.Length
                });
            }
        }

        return new BinaryFileCollection(files);
    }

    /// <summary>
    /// <paramref name="fileName"/> without its root — a drive (<c>C:</c>) and the separators leading it — the same on
    /// every platform: <c>ZipEntry.CleanName</c> drops a drive only where the host's own paths have one, so a Windows
    /// client's <c>C:\docs\note.txt</c> zipped on Linux was refused.
    /// </summary>
    private static string WithoutRoot(string fileName)
    {
        var start = fileName.Length > 1 && char.IsAsciiLetter(fileName[0]) && fileName[1] == ':' ? 2 : 0;
        return fileName[start..].TrimStart('/', '\\');
    }

    /// <summary>
    /// An entry name with <c>/</c> separators, refused when it would leave the folder it is extracted into, as
    /// extraction to disk refuses it: a <c>..</c> segment, a leading separator or a drive.
    /// </summary>
    private static string GetContainedName(string entryName)
    {
        var name = entryName.Replace('\\', '/');
        var escapes = name.StartsWith('/')
            || (name.Length > 1 && name[1] == ':')
            || name.Split('/').Contains("..");
        return escapes
            ? throw new UnauthorizedAccessException($"Zip entry '{entryName}' escapes the archive.")
            : name;
    }
}
