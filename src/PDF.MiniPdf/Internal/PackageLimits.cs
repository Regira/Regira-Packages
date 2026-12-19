using System.IO.Compression;
using Regira.IO.Compression;

namespace Regira.Office.PDF.MiniPdf.Internal;

/// <summary>
/// Holds an Office package to <see cref="ArchiveLimits"/> before MiniPdf reads it: every entry is inflated once, counted
/// and discarded. MiniPdf reads the package through <c>System.IO.Compression</c>, which never inflates an entry past
/// the size it declares, so what it unpacks afterwards is no more than what was counted here.
/// </summary>
internal static class PackageLimits
{
    /// <exception cref="InvalidDataException">The package passes one of the limits</exception>
    public static void Ensure(byte[] package, ArchiveLimits limits)
    {
        var budget = new ArchiveReadBudget(limits, package.Length);
        var source = new MemoryStream(package, false);
        // entries that share their bytes, and too many entries, refused before the central directory is parsed
        budget.CheckZipLayout(source);
        ZipArchive archive;
        try
        {
            archive = new ZipArchive(source, ZipArchiveMode.Read);
        }
        catch (InvalidDataException)
        {
            // not a package: the format check reports it
            return;
        }
        using (archive)
        {
            budget.CheckEntryCount(archive.Entries.Count);
            foreach (var entry in archive.Entries)
            {
                budget.CountEntry();
                using var stream = budget.Wrap(entry.Open(), entry.CompressedLength);
                stream.CopyTo(Stream.Null);
            }
        }
    }
}
