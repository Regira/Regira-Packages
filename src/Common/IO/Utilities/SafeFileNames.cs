namespace Regira.IO.Utilities;

/// <summary>
/// Names that come from outside (an archive entry, a document's attachment, an upload) made safe to use as a path
/// below a folder of the application's own.
/// </summary>
public static class SafeFileNames
{
    // invalid in a file name on Windows, and so on some platform the file may travel to
    private static readonly char[] Invalid = ['<', '>', ':', '"', '/', '\\', '|', '?', '*'];
    // the marks that turn the direction of the text around them, so a name shows other than it is ("fdp.exe" read
    // backwards as ".pdf")
    private static readonly char[] Bidi = ['\u061C', '\u200E', '\u200F', '\u202A', '\u202B', '\u202C', '\u202D', '\u202E', '\u2066', '\u2067', '\u2068', '\u2069'];
    // names Windows gives to a device, with any extension: a file by that name opens the device instead
    private static readonly HashSet<string> Devices = new(
        new[] { "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$" }
            .Concat(Enumerable.Range(0, 10).SelectMany(i => new[] { $"COM{i}", $"LPT{i}" }))
            .Concat(new[] { "COM\u00B9", "COM\u00B2", "COM\u00B3", "LPT\u00B9", "LPT\u00B2", "LPT\u00B3" }),
        StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// A relative path with <c>/</c> separators, as a ZIP entry is named: <c>\</c> becomes <c>/</c>, and leading
    /// separators and empty or <c>.</c> segments are dropped. Refuses a name that would leave the folder it is placed
    /// in or name another root: a <c>..</c> segment, a drive letter (<c>C:</c>), a control character, or nothing left.
    /// A trailing <c>/</c> (a folder entry) is kept.
    /// </summary>
    /// <exception cref="ArgumentException">The name would leave its folder, names a drive, holds a control character, or is empty</exception>
    public static string ToRelativePath(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (name.Any(char.IsControl))
        {
            throw new ArgumentException($"The name '{Printable(name)}' holds a control character.", nameof(name));
        }
        var isFolder = name.EndsWith('/') || name.EndsWith('\\');
        var segments = name.Replace('\\', '/').Split('/').Where(segment => segment.Length > 0 && segment != ".").ToArray();
        if (segments.Length == 0)
        {
            throw new ArgumentException("The name is empty.", nameof(name));
        }
        if (segments.Contains(".."))
        {
            throw new ArgumentException($"The name '{name}' climbs out of its folder (a '..' segment).", nameof(name));
        }
        if (segments.Any(segment => segment.Contains(':')))
        {
            throw new ArgumentException($"The name '{name}' names a drive or a stream (':').", nameof(name));
        }
        var path = string.Join('/', segments);
        return isFolder ? path + "/" : path;
    }

    /// <summary>
    /// A single file name: the last segment of <paramref name="name"/> (after its last <c>/</c> or <c>\</c>), without
    /// control characters, marks that turn the text direction around, and characters a file name cannot hold on Windows
    /// (each becomes <c>_</c>), and without leading or trailing dots and spaces. A name Windows gives to a device
    /// (<c>CON</c>, <c>NUL</c>, <c>COM1</c>, <c>LPT1</c> and the like, with any extension) gets a leading <c>_</c>.
    /// <paramref name="fallback"/> when nothing is left, or the name is <c>.</c> or <c>..</c>.
    /// </summary>
    public static string ToFileName(string? name, string fallback = "file")
    {
        var last = (name ?? string.Empty).Replace('\\', '/').Split('/')[^1];
        var cleaned = new string(last.Select(c => char.IsControl(c) || Invalid.Contains(c) || Bidi.Contains(c) ? '_' : c).ToArray()).Trim(' ', '.');
        if (cleaned.Length == 0)
        {
            return fallback;
        }
        var stem = cleaned.Split('.')[0].TrimEnd(' ');
        return Devices.Contains(stem) ? "_" + cleaned : cleaned;
    }

    private static string Printable(string name) => new(name.Select(c => char.IsControl(c) ? '?' : c).ToArray());
}
