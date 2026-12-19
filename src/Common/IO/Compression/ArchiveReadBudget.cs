namespace Regira.IO.Compression;

/// <summary>
/// Holds the reading of one archive to its <see cref="ArchiveLimits"/>: count the entries with <see cref="CountEntry"/>
/// (or all at once with <see cref="CheckEntryCount"/>), and read each entry through <see cref="Wrap"/>, which counts the
/// bytes as they inflate and throws <see cref="InvalidDataException"/> the moment one passes a limit. Given the
/// archive's own length, it also holds the archive as a whole to <see cref="ArchiveLimits.MaxCompressionRatio"/>, so
/// many small entries cannot unpack to more than one large one may. For a ZIP, <see cref="CheckZipLayout"/> refuses
/// entries that share their bytes and too many entries before a reader parses the central directory. For a reader of
/// its own over any archive format.
/// </summary>
public sealed class ArchiveReadBudget
{
    private int _entries;
    private long _total;
    private long _reserved;
    private readonly long _archiveLength;

    /// <summary>A budget for an archive of unknown length: the ratio is held per entry only.</summary>
    public ArchiveReadBudget(ArchiveLimits? limits = null)
        : this(limits, 0)
    {
    }

    /// <summary>
    /// A budget for an archive of <paramref name="archiveLength"/> bytes: past
    /// <see cref="ArchiveLimits.CompressionRatioThreshold"/>, all entries together may unpack to no more than
    /// <see cref="ArchiveLimits.MaxCompressionRatio"/> times that length. A length of 0 or less is unknown.
    /// </summary>
    public ArchiveReadBudget(ArchiveLimits? limits, long archiveLength)
    {
        Limits = limits ?? ArchiveLimits.Default;
        _archiveLength = archiveLength;
    }

    /// <summary>The limits this budget holds the archive to.</summary>
    public ArchiveLimits Limits { get; }

    /// <summary>
    /// Reads the end record and central directory of the ZIP in <paramref name="zip"/> (seekable; its position is
    /// restored) and throws <see cref="InvalidDataException"/> when it declares more than
    /// <see cref="ArchiveLimits.MaxEntryCount"/> entries, or when two entries share compressed bytes (several entries
    /// pointing at one local header, or one entry's data running into the next). No writer produces either, and an
    /// archive of overlapping entries unpacks the same bytes once per entry. The central directory is read at every place
    /// a reader may take it from (the end record's offset, that offset shifted for bytes before the end record, and a
    /// ZIP64 end record), each walked as far as its records go, bounded by the stream. A stream without an end record is
    /// left to the reader, which refuses what is not a ZIP; a stream that cannot seek is not checked.
    /// </summary>
    public void CheckZipLayout(Stream zip)
    {
        if (!zip.CanSeek)
        {
            return;
        }
        var position = zip.Position;
        try
        {
            if (ZipLayout.Read(zip, Limits.MaxEntryCount) is not { } layout)
            {
                return;
            }
            if (layout.EntryCount > Limits.MaxEntryCount)
            {
                throw TooMany();
            }
            if (layout.Overlaps)
            {
                throw new InvalidDataException("Two entries of the archive share their compressed bytes, which no ZIP writer produces.");
            }
        }
        finally
        {
            zip.Position = position;
        }
    }

    /// <summary>Throws when an archive holds more than <see cref="ArchiveLimits.MaxEntryCount"/> entries.</summary>
    public void CheckEntryCount(int count)
    {
        if (count > Limits.MaxEntryCount)
        {
            throw TooMany();
        }
    }

    /// <summary>Counts one more entry, and throws past <see cref="ArchiveLimits.MaxEntryCount"/>.</summary>
    public void CountEntry()
    {
        if (++_entries > Limits.MaxEntryCount)
        {
            throw TooMany();
        }
    }

    /// <summary>
    /// For a reader that inflates a whole entry into a buffer of its declared size before anything reads it, and never
    /// past that size (<c>ZipArchive</c> open for update): holds the declared length to
    /// <see cref="ArchiveLimits.MaxEntryLength"/> and <see cref="ArchiveLimits.MaxCompressionRatio"/>, and adds it to the
    /// archive's total, held to <see cref="ArchiveLimits.MaxTotalLength"/>. Call it once per entry, before it is opened.
    /// </summary>
    public void ReserveDeclared(long declaredLength, long compressedLength)
    {
        if (declaredLength > Limits.MaxEntryLength)
        {
            throw EntryTooLarge();
        }
        if (OverRatio(declaredLength, compressedLength))
        {
            throw RatioTooHigh();
        }
        _reserved += Math.Max(declaredLength, 0);
        if (_reserved > Limits.MaxTotalLength)
        {
            throw TotalTooLarge();
        }
        if (ArchiveOverRatio())
        {
            throw ArchiveRatioTooHigh();
        }
    }

    /// <summary>
    /// The entry's inflating stream, counted: reading past <see cref="ArchiveLimits.MaxEntryLength"/>, past
    /// <see cref="ArchiveLimits.MaxTotalLength"/> for the archive, or past <see cref="ArchiveLimits.MaxCompressionRatio"/>
    /// times <paramref name="compressedLength"/> throws. A compressed length that is unknown (0 or less) is not checked
    /// for the ratio.
    /// </summary>
    public Stream Wrap(Stream inflating, long compressedLength) => new CountingStream(inflating, this, compressedLength);

    private void Count(long entryBytes, int read, long compressedLength)
    {
        _total += read;
        if (entryBytes > Limits.MaxEntryLength)
        {
            throw EntryTooLarge();
        }
        if (_total > Limits.MaxTotalLength)
        {
            throw TotalTooLarge();
        }
        if (OverRatio(entryBytes, compressedLength))
        {
            throw RatioTooHigh();
        }
        if (ArchiveOverRatio())
        {
            throw ArchiveRatioTooHigh();
        }
    }

    private bool OverRatio(long entryBytes, long compressedLength)
        => compressedLength > 0 && entryBytes > ArchiveLimits.CompressionRatioThreshold && entryBytes / Limits.MaxCompressionRatio > compressedLength;

    // an entry read through Wrap after ReserveDeclared is counted twice: the larger of the two is what is held
    private bool ArchiveOverRatio()
        => OverRatio(Math.Max(_total, _reserved), _archiveLength);

    private InvalidDataException ArchiveRatioTooHigh()
        => new($"The archive unpacks to more than {Limits.MaxCompressionRatio:N0} times its own size ({nameof(ArchiveLimits)}.{nameof(ArchiveLimits.MaxCompressionRatio)}).");

    private InvalidDataException TotalTooLarge()
        => new($"The archive unpacks to more than {Limits.MaxTotalLength:N0} bytes ({nameof(ArchiveLimits)}.{nameof(ArchiveLimits.MaxTotalLength)}).");

    private InvalidDataException RatioTooHigh()
        => new($"An archive entry inflates to more than {Limits.MaxCompressionRatio:N0} times its compressed size ({nameof(ArchiveLimits)}.{nameof(ArchiveLimits.MaxCompressionRatio)}).");

    private InvalidDataException TooMany()
        => new($"The archive holds more than {Limits.MaxEntryCount:N0} entries ({nameof(ArchiveLimits)}.{nameof(ArchiveLimits.MaxEntryCount)}).");

    private InvalidDataException EntryTooLarge()
        => new($"An archive entry unpacks to more than {Limits.MaxEntryLength:N0} bytes ({nameof(ArchiveLimits)}.{nameof(ArchiveLimits.MaxEntryLength)}).");

    private sealed class CountingStream(Stream inner, ArchiveReadBudget budget, long compressedLength) : Stream
    {
        private long _read;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => _read;
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) => Counted(inner.Read(buffer, offset, count));
        public override int Read(Span<byte> buffer) => Counted(inner.Read(buffer));
        public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
            => Counted(await inner.ReadAsync(buffer.AsMemory(offset, count), cancellationToken).ConfigureAwait(false));
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
            => Counted(await inner.ReadAsync(buffer, cancellationToken).ConfigureAwait(false));

        private int Counted(int read)
        {
            if (read > 0)
            {
                _read += read;
                budget.Count(_read, read, compressedLength);
            }
            return read;
        }

        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                inner.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
