using Regira.IO.Utilities;
using Regira.IO.Abstractions;
using Regira.IO.Compression;
using Regira.IO.Extensions;
using Regira.IO.Models;
using Regira.IO.Storage.FileSystem;
using Regira.IO.Storage.Helpers;
using System.Diagnostics.CodeAnalysis;
using System.IO.Compression;

namespace Regira.IO.Storage.Compression;

public static class ZipUtility
{
    /// <summary>
    /// The file as an archive open for update, for adding, replacing and removing entries. Not for reading: an entry
    /// opened in update mode is inflated whole into memory at the size it declares, unchecked; read through
    /// <see cref="Unzip(IBinaryFile)"/> or <see cref="ZipFileService"/>, which hold the archive to <see cref="ArchiveLimits"/>.
    /// </summary>
    public static ZipArchive ToZipArchive(this IBinaryFile file)
        => new(file.GetStream() ?? throw new Exception("Could not retrieve stream"), ZipArchiveMode.Update, true);

    public static IMemoryFile Zip(this IEnumerable<IBinaryFile> files)
    {
        var zipStream = new MemoryStream();

        using (var archive = new ZipArchive(zipStream, ZipArchiveMode.Update, true))
        {
            AddFiles(archive, files);
        }
        zipStream.Position = 0;

        return zipStream.ToMemoryFile();
    }
    public static IMemoryFile Zip(this IEnumerable<string> paths, string? baseFolder = null)
    {
        var zipFiles = GetFiles(paths, baseFolder);
        return Zip(zipFiles);
    }


    // Every method that reads an archive holds it to ArchiveLimits (the defaults, or the limits passed), counting the
    // bytes as they inflate, and throws InvalidDataException naming the limit an archive passes. Reading into memory
    // defaults to ArchiveLimits.InMemory, extracting to disk to ArchiveLimits.Default. Given the archive itself, a
    // method also holds it as a whole to the ratio, and refuses entries that share their bytes and too many entries
    // before the central directory is parsed.

    /// <summary>Reads every entry into memory, held to <see cref="ArchiveLimits.InMemory"/>.</summary>
    /// <exception cref="InvalidDataException">The archive passes one of the limits</exception>
    public static BinaryFileCollection Unzip(IBinaryFile zip) => Unzip(zip, ArchiveLimits.InMemory);
    /// <summary>Reads every entry into memory, held to <paramref name="limits"/>.</summary>
    /// <exception cref="InvalidDataException">The archive passes one of the limits</exception>
    public static BinaryFileCollection Unzip(IBinaryFile zip, ArchiveLimits limits)
    {
        using var zipStream = zip.GetStream() ?? throw new Exception("Could not retrieve stream");
        return new BinaryFileCollection(ReadAll(zipStream, limits));
    }
    /// <summary>Reads every entry of the archive at the path into memory, held to <see cref="ArchiveLimits.InMemory"/>.</summary>
    /// <exception cref="InvalidDataException">The archive passes one of the limits</exception>
    public static BinaryFileCollection Unzip(string sourceDirectory) => Unzip(sourceDirectory, ArchiveLimits.InMemory);
    /// <summary>Reads every entry of the archive at the path into memory, held to <paramref name="limits"/>.</summary>
    /// <exception cref="InvalidDataException">The archive passes one of the limits</exception>
    public static BinaryFileCollection Unzip(string sourceDirectory, ArchiveLimits limits)
    {
        using var zipStream = File.OpenRead(sourceDirectory);
        return new BinaryFileCollection(ReadAll(zipStream, limits));
    }

    /// <summary>Extracts every entry into the folder, held to the default <see cref="ArchiveLimits"/>.</summary>
    /// <exception cref="InvalidDataException">The archive passes one of the limits; the entries extracted before stay, the one being written is removed</exception>
    public static string[] Unzip(IBinaryFile zip, string targetDirectory) => Unzip(zip, targetDirectory, ArchiveLimits.Default);
    /// <summary>Extracts every entry into the folder, held to <paramref name="limits"/>.</summary>
    /// <exception cref="InvalidDataException">The archive passes one of the limits; the entries extracted before stay, the one being written is removed</exception>
    public static string[] Unzip(IBinaryFile zip, string targetDirectory, ArchiveLimits limits)
    {
        using var zipStream = zip.GetStream() ?? throw new Exception("Could not retrieve stream");
        return ExtractAll(zipStream, targetDirectory, limits);
    }
    /// <summary>Extracts every entry of the archive at the path into the folder, held to the default <see cref="ArchiveLimits"/>.</summary>
    /// <exception cref="InvalidDataException">The archive passes one of the limits; the entries extracted before stay, the one being written is removed</exception>
    public static string[] Unzip(string sourceDirectory, string targetDirectory) => Unzip(sourceDirectory, targetDirectory, ArchiveLimits.Default);
    /// <summary>Extracts every entry of the archive at the path into the folder, held to <paramref name="limits"/>.</summary>
    /// <exception cref="InvalidDataException">The archive passes one of the limits; the entries extracted before stay, the one being written is removed</exception>
    public static string[] Unzip(string sourceDirectory, string targetDirectory, ArchiveLimits limits)
    {
        using var zipStream = File.OpenRead(sourceDirectory);
        return ExtractAll(zipStream, targetDirectory, limits);
    }

    // a seekable source is checked for its layout and held to the ratio as a whole; another is copied first, as
    // ZipArchive itself does to read the central directory
    private static IBinaryFile[] ReadAll(Stream zipStream, ArchiveLimits limits)
    {
        using var source = Seekable(zipStream);
        var budget = new ArchiveReadBudget(limits, source.Length);
        budget.CheckZipLayout(source);
        using var archive = new ZipArchive(source, ZipArchiveMode.Read, true);
        return ExtractFiles(archive, budget);
    }
    private static string[] ExtractAll(Stream zipStream, string targetDirectory, ArchiveLimits limits)
    {
        using var source = Seekable(zipStream);
        var budget = new ArchiveReadBudget(limits, source.Length);
        budget.CheckZipLayout(source);
        using var archive = new ZipArchive(source, ZipArchiveMode.Read, true);
        return ExtractFiles(targetDirectory, archive.Entries, budget);
    }
    private static Stream Seekable(Stream stream)
    {
        if (stream.CanSeek)
        {
            return stream;
        }
        var copy = new MemoryStream();
        stream.CopyTo(copy);
        copy.Position = 0;
        return copy;
    }


    public static void AddFiles(Stream zipArchive, IEnumerable<IBinaryFile> files)
    {
        using var archive = new ZipArchive(zipArchive, ZipArchiveMode.Update, true);
        AddFiles(archive, files);
    }
    public static void AddFiles(this ZipArchive archive, IEnumerable<IBinaryFile> files)
    {
        foreach (var zipFile in files)
        {
            AddFile(archive, zipFile);
        }
    }
    public static void AddFile(this ZipArchive archive, IBinaryFile file)
    {
        using var fileStream = file.GetStream();
        if (fileStream != null)
        {
            var filename = file.Identifier
                ?? file.FileName
                ?? throw new Exception($"{nameof(file.Identifier)} and {nameof(file.FileName)} of file should not be empty");
            // the ZIP format separates folders with '/' only: an entry named "dir\file.txt" unzips on
            // Linux and macOS as one file with a backslash in its name. A name that would climb out of the folder
            // it is unzipped into, or names a drive, is refused
            var entryName = SafeFileNames.ToRelativePath(filename);
            // an existing entry is replaced, never opened: an archive open for update would inflate its old content
            // whole, at the size it declares, before anything is written
            // its Unix mode (the executable bit) and its comment are carried over; its time becomes now. Every entry
            // whose name normalises to this one goes: an archive from elsewhere may hold both "a/b.txt" and "a//b.txt"
            var replaced = archive.Find(entryName);
            var (attributes, comment) = (replaced?.ExternalAttributes, replaced?.Comment);
            foreach (var same in archive.Entries.Where(e => NormalizePath(e.FullName) == entryName).ToArray())
            {
                same.Delete();
            }
            var entry = archive.CreateEntry(entryName);
            if (replaced != null)
            {
                entry.ExternalAttributes = attributes!.Value;
                entry.Comment = comment!;
            }
            using var entryStream = entry.Open();
            fileStream.Seek(0, SeekOrigin.Begin);
            fileStream.CopyTo(entryStream);
        }
        else
        {
            throw new Exception("Could not add file to zip archive. File has no stream, no bytes and no path defined.");
        }
    }

    public static void RemoveFile(Stream zipArchive, IBinaryFile file)
    {
        RemoveFiles(zipArchive, [file]);
    }
    public static void RemoveFiles(Stream zipArchive, IEnumerable<IBinaryFile> files)
    {
        using var archive = new ZipArchive(zipArchive, ZipArchiveMode.Update, true);
        RemoveFiles(archive, files);
    }
    public static void RemoveFiles(this ZipArchive zipArchive, IEnumerable<IBinaryFile> files)
    {
        var entries = zipArchive.Entries.Where(e => files.Any(f =>
        {
            var identifier = NormalizePath(f.Identifier ?? f.FileName);
            return identifier == NormalizePath(e.FullName);
        })).ToArray();
        foreach (var entry in entries)
        {
            entry.Delete();
        }
    }
    /// <summary>
    /// The entry named <paramref name="identifier"/> exactly, or else the first whose name normalises to the same
    /// (<c>\</c> for <c>/</c>, no empty or <c>.</c> segments): an archive from elsewhere may hold two spellings of one name.
    /// </summary>
    public static ZipArchiveEntry? Find(this ZipArchive zipArchive, string identifier)
    {
        var normalized = NormalizePath(identifier);
        return zipArchive.Entries.FirstOrDefault(e => e.FullName == identifier)
            ?? zipArchive.Entries.FirstOrDefault(e => NormalizePath(e.FullName) == normalized);
    }


    /// <summary>Extracts the entries into the folder, held to the default <see cref="ArchiveLimits"/>.</summary>
    /// <exception cref="InvalidDataException">The entries pass one of the limits; the entries extracted before stay, the one being written is removed</exception>
    public static string[] ExtractFiles(string targetDirectory, IEnumerable<ZipArchiveEntry> entries)
        => ExtractFiles(targetDirectory, entries, ArchiveLimits.Default);
    /// <summary>
    /// Extracts the entries into the folder, held to <paramref name="limits"/>. The archive's own length is not known
    /// here: the entries together are held to the ratio against their declared compressed sizes, and entries that share
    /// their bytes are not detected; the <c>Unzip</c> methods, given the archive itself, check both.
    /// </summary>
    /// <exception cref="InvalidDataException">The entries pass one of the limits; the entries extracted before stay, the one being written is removed</exception>
    public static string[] ExtractFiles(string targetDirectory, IEnumerable<ZipArchiveEntry> entries, ArchiveLimits limits)
    {
        var list = entries as IReadOnlyCollection<ZipArchiveEntry> ?? entries.ToArray();
        return ExtractFiles(targetDirectory, list, new ArchiveReadBudget(limits, DeclaredCompressedLength(list)));
    }
    private static string[] ExtractFiles(string targetDirectory, IEnumerable<ZipArchiveEntry> entries, ArchiveReadBudget budget)
    {
        var files = new List<string>();
        if (entries is IReadOnlyCollection<ZipArchiveEntry> all)
        {
            budget.CheckEntryCount(all.Count);
        }

        foreach (var entry in entries)
        {
            budget.CountEntry();
            // read '\' as a separator too, so an entry some Windows tool wrote with backslashes still
            // extracts into its folders, and a "..\" in it is caught by the containment check — which runs before
            // anything of the entry is read
            var entryPath = FileNameUtility.ConvertForwardSlashes(entry.FullName).TrimEnd(Path.DirectorySeparatorChar);
            var fullPath = FileNameUtility.EnsureContained(Path.Combine(targetDirectory, entryPath), targetDirectory);
            if (IsDirectory(entry))
            {
                Directory.CreateDirectory(fullPath);
            }
            else
            {
                var directory = Path.GetDirectoryName(fullPath);
                Directory.CreateDirectory(directory!);
                using (var zipStream = OpenCounted(entry, budget))
                {
                    var fileStream = File.Create(fullPath);
                    try
                    {
                        using (fileStream)
                        {
                            zipStream.CopyTo(fileStream);
                        }
                    }
                    catch
                    {
                        // never leave a truncated file under the entry's name
                        File.Delete(fullPath);
                        throw;
                    }
                }

                files.Add(fullPath);
            }
        }

        return files.ToArray();
    }
    /// <summary>The entry, read into memory, held to <see cref="ArchiveLimits.InMemory"/>.</summary>
    /// <exception cref="InvalidDataException">The entry passes one of the limits</exception>
    public static IBinaryFile ToBinaryFile(this ZipArchiveEntry entry) => entry.ToBinaryFile(new ArchiveReadBudget(ArchiveLimits.InMemory));
    /// <summary>The entry, read into memory and counted against <paramref name="budget"/>.</summary>
    /// <exception cref="InvalidDataException">The entry passes one of the budget's limits</exception>
    public static IBinaryFile ToBinaryFile(this ZipArchiveEntry entry, ArchiveReadBudget budget)
    {
        var ms = new MemoryStream();
        using var entryStream = OpenCounted(entry, budget);
        entryStream.CopyTo(ms);
        ms.Position = 0;
        var identifier = NormalizePath(entry.FullName);
        var item = new BinaryFileItem
        {
            Identifier = identifier,
            FileName = Path.GetFileName(identifier),
            // the copy's: an entry of an archive open for update has no Length once opened
            Length = ms.Length,
            Stream = ms
        };
        return item;
    }
    /// <summary>Every entry, read into memory, held to <see cref="ArchiveLimits.InMemory"/>.</summary>
    /// <exception cref="InvalidDataException">The archive passes one of the limits</exception>
    public static IBinaryFile[] ExtractFiles(this ZipArchive archive) => archive.ExtractFiles(ArchiveLimits.InMemory);
    /// <summary>
    /// Every entry, read into memory, held to <paramref name="limits"/>. The archive's own length is not known here:
    /// the entries together are held to the ratio against their declared compressed sizes, and entries that share
    /// their bytes are not detected; the <c>Unzip</c> methods, given the archive itself, check both.
    /// </summary>
    /// <exception cref="InvalidDataException">The archive passes one of the limits</exception>
    public static IBinaryFile[] ExtractFiles(this ZipArchive archive, ArchiveLimits limits)
        => ExtractFiles(archive, new ArchiveReadBudget(limits, DeclaredCompressedLength(archive.Entries)));
    private static IBinaryFile[] ExtractFiles(ZipArchive archive, ArchiveReadBudget budget)
    {
        budget.CheckEntryCount(archive.Entries.Count);
        return archive.Entries
            .Select(entry =>
            {
                budget.CountEntry();
                return entry.ToBinaryFile(budget);
            })
            .ToArray();
    }

    /// <summary>
    /// The entry's stream, counted against the budget. An archive open for update inflates the whole entry into a buffer
    /// of its declared size as it opens it, and never past that size: that size is checked first.
    /// </summary>
    internal static Stream OpenCounted(ZipArchiveEntry entry, ArchiveReadBudget budget)
    {
        var (length, compressedLength) = DeclaredLengths(entry);
        if (entry.Archive.Mode == ZipArchiveMode.Update)
        {
            budget.ReserveDeclared(length, compressedLength);
        }
        return budget.Wrap(entry.Open(), compressedLength);
    }

    private static long DeclaredCompressedLength(IEnumerable<ZipArchiveEntry> entries)
        => entries.Sum(e => Math.Max(DeclaredLengths(e).CompressedLength, 0));

    // an entry of an archive open for update has no lengths once it was opened, or written
    internal static (long Length, long CompressedLength) DeclaredLengths(ZipArchiveEntry entry)
    {
        try
        {
            return (entry.Length, entry.CompressedLength);
        }
        catch (InvalidOperationException)
        {
            return (0, 0);
        }
    }

    public static IEnumerable<IBinaryFile> GetFiles(IEnumerable<string> paths, string? baseFolder = null)
    {
        var fileCollection = paths.ToArray();
        baseFolder ??= FileNameHelper.GetBaseFolder(fileCollection);

        return fileCollection
            .Select(p => new BinaryFileItem
            {
                // ReSharper disable once PossibleNullReferenceException
                Identifier = p.Substring(baseFolder?.Length ?? 0).TrimStart('\\', '/'),
                FileName = Path.GetFileName(p),
                Path = p
            });
    }

    public static bool IsDirectory(this ZipArchiveEntry entry)
    {
        return entry.FullName.EndsWith("/") || entry.FullName.EndsWith("\\");
    }

    /// <summary>
    /// An entry name as <see cref="AddFile"/> writes it (<see cref="SafeFileNames.ToRelativePath"/>): '/' separators, no
    /// empty or '.' segments, so no leading '/' or './'; a folder keeps its trailing '/'. Never throws: an entry
    /// another tool wrote keeps a '..' or a ':' and is found by it.
    /// </summary>
    [return: NotNullIfNotNull(nameof(path))]
    internal static string? NormalizePath(string? path)
    {
        if (path == null)
        {
            return null;
        }
        var unified = path.Replace('\\', '/');
        var segments = unified.Split('/').Where(segment => segment.Length > 0 && segment != ".");
        var joined = string.Join("/", segments);
        return joined.Length > 0 && unified.EndsWith("/") ? joined + "/" : joined;
    }
}