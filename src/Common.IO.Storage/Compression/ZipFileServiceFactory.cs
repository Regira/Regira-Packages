using Regira.IO.Abstractions;
using Regira.IO.Compression;

namespace Regira.IO.Storage.Compression;

public class ZipFileServiceFactory()
{
    public ZipFileService Create(IMemoryFile? sourceFile = null, string? password = null) 
        => new ZipFileService(new ZipFileCommunicator { SourceFile = sourceFile, Password = password });
    /// <summary>A service over the archive, its reads held to <paramref name="limits"/>.</summary>
    public ZipFileService Create(IMemoryFile? sourceFile, string? password, ArchiveLimits limits)
        => new ZipFileService(new ZipFileCommunicator { SourceFile = sourceFile, Password = password, Limits = limits });
}
