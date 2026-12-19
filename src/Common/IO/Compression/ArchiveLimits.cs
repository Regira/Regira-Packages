namespace Regira.IO.Compression;

/// <summary>
/// How much reading one archive may unpack. Each limit holds against the bytes counted while an entry inflates (an
/// archive open for update is also held to an entry's declared size before the entry is opened), and an archive over a
/// limit throws <see cref="InvalidDataException"/> naming it. The ratio holds per entry and, where the reader knows the
/// archive's length, for the archive as a whole. The defaults are far above an ordinary upload or Office document:
/// raise one for an archive you trust that needs it. <see cref="InMemory"/> is the default of the readers that hold
/// what they unpack in memory. Nested archives are not opened, so nesting needs no limit of its own.
/// </summary>
public class ArchiveLimits
{
    /// <summary>The default of <see cref="MaxEntryCount"/>: 10,000 entries.</summary>
    public const int DefaultMaxEntryCount = 10_000;
    /// <summary>The default of <see cref="MaxEntryLength"/>: 1 GiB.</summary>
    public const long DefaultMaxEntryLength = 1L << 30;
    /// <summary>The default of <see cref="MaxTotalLength"/>: 2 GiB, for extraction to disk.</summary>
    public const long DefaultMaxTotalLength = 2L << 30;
    /// <summary>
    /// The <see cref="MaxTotalLength"/> of <see cref="InMemory"/>: 512 MiB. A reader that holds what it unpacks in
    /// memory keeps all of it at once, and a copy or two on the way.
    /// </summary>
    public const long DefaultMaxInMemoryTotalLength = 512L << 20;
    /// <summary>The default of <see cref="MaxCompressionRatio"/>: 100.</summary>
    public const int DefaultMaxCompressionRatio = 100;
    /// <summary>
    /// An entry, or an archive, inflating to no more than this (1 MiB) is not held to <see cref="MaxCompressionRatio"/>.
    /// </summary>
    public const long CompressionRatioThreshold = 1L << 20;

    /// <summary>A new instance with the defaults, those of extraction to disk.</summary>
    public static ArchiveLimits Default => new();

    /// <summary>
    /// A new instance with the defaults of a reader that holds what it unpacks in memory: <see cref="MaxTotalLength"/>
    /// at <see cref="DefaultMaxInMemoryTotalLength"/> (512 MiB), the others as <see cref="Default"/>.
    /// </summary>
    public static ArchiveLimits InMemory => new() { MaxTotalLength = DefaultMaxInMemoryTotalLength };

    /// <summary>
    /// The most entries one archive may hold, folders included (default 10,000). An Office document holds tens, a folder
    /// of photos hundreds.
    /// </summary>
    public int MaxEntryCount
    {
        get;
        set => field = Positive(value);
    } = DefaultMaxEntryCount;

    /// <summary>The most bytes one entry may inflate to (default 1 GiB).</summary>
    public long MaxEntryLength
    {
        get;
        set => field = Positive(value);
    } = DefaultMaxEntryLength;

    /// <summary>
    /// The most bytes all entries together may inflate to (default 2 GiB; 512 MiB in <see cref="InMemory"/>).
    /// </summary>
    public long MaxTotalLength
    {
        get;
        set => field = Positive(value);
    } = DefaultMaxTotalLength;

    /// <summary>
    /// The most times an entry may inflate past its compressed size, and all entries together past the archive's own
    /// length, once over <see cref="CompressionRatioThreshold"/> (default 100). Text, logs, CSV and Office XML compress 5
    /// to 30 times; a ZIP bomb's entries inflate about 1,000 times, the most deflate allows. Uncompressed scans (a BMP or
    /// TIFF page, about 870 times) and sparse database or disk files (about 100 times and up) pass 100: raise it for
    /// archives that hold them.
    /// </summary>
    public int MaxCompressionRatio
    {
        get;
        set => field = Positive(value);
    } = DefaultMaxCompressionRatio;

    private static T Positive<T>(T value) where T : System.Numerics.INumber<T>
    {
        if (value <= T.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(value), value, "An archive limit must be positive.");
        }
        return value;
    }
}
