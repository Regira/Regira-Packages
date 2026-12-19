using Regira.IO.Abstractions;
using Regira.IO.Compression;

namespace Regira.IO.Storage.Compression;

public class ZipFileCommunicator
{
    public IMemoryFile? SourceFile { get; set; }
    public string? Password { get; set; }
    /// <summary>
    /// What reading the archive may unpack (<see cref="ArchiveLimits"/>; <see cref="ArchiveLimits.InMemory"/> when null).
    /// An entry is inflated into memory as it is first read: past a limit, reading throws
    /// <see cref="InvalidDataException"/>.
    /// </summary>
    public ArchiveLimits? Limits { get; set; }
}
