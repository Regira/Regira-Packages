# Regira IO.Compression

Regira IO.Compression provides ZIP archive creation and extraction with optional password protection, as an alternative to the ZIP support built into [IO.Storage](../README.md#zip--compression).

## Projects

| Project | Package | Backend |
|---------|---------|---------|
| `IO.Compression.SharpZipLib` | `Regira.IO.Compression.SharpZipLib` | SharpZipLib |

## Installation

```xml
<PackageReference Include="Regira.IO.Compression.SharpZipLib" Version="6.*" />
```

## ZipManager

```csharp
using Regira.IO.Compression.SharpZipLib;

var zip = new ZipManager();
```

### Create a ZIP archive

<!-- no-compile -->
```csharp
// Returns a Stream containing the ZIP data
Stream archive = zip.Zip(files);

// Password-protected
Stream archive = zip.Zip(files, password: configuration["Exports:ZipPassword"]);
```

`files` is `IEnumerable<IBinaryFile>` — the `FileName` property is used as the entry name inside the archive, with
`/` as the separator and without a leading separator or drive. A name with a `..` segment throws
`UnauthorizedAccessException`, since `Unzip` would refuse it. The returned stream is rewound and ready to read or save.

A password encrypts every entry with AES-256. 7-Zip and WinZip open such an archive; the ZIP folders built into
Windows Explorer do not, since they read only the older ZipCrypto encryption.

### Extract a ZIP archive

<!-- no-compile -->
```csharp
BinaryFileCollection contents = await zip.Unzip(archiveStream);

// Password-protected
BinaryFileCollection contents = await zip.Unzip(archiveStream, password: configuration["Exports:ZipPassword"]);
```

Returns a `BinaryFileCollection` (a disposable `List<IBinaryFile>`) — each entry has `FileName` and `Bytes` populated.
The password opens AES and ZipCrypto entries alike, and a wrong one throws `ZipException`. The archive's central
directory sits at its end, so a stream that cannot seek is copied into memory first. An input that is not a ZIP, or
whose central directory is damaged, throws SharpZipLib's `ZipException` (`ICSharpCode.SharpZipLib.Zip`) too: for an
upload, answer it with a 400.

Entry names come back with `/` as the separator. An entry whose name would leave the folder it is extracted into — a
`..` segment, a leading separator or a drive — throws `UnauthorizedAccessException` before anything of it is read.

`Unzip` returns file entries only. A directory entry — an empty folder such as `docs/`, which `Zip` writes for a file
named with a trailing `/` — is skipped, so empty folders do not survive a round trip. For an archive without a
password, `ZipUtility.Unzip(IBinaryFile)` returns one as an empty item whose `Identifier` ends in `/`; it neither
refuses a `..` name ([path containment](../README.md#ibinaryfileidentifier-and-ibinaryfileprefix)), so
check each `Identifier` before using it as a path.

`Unzip` is held to `Limits`, an `ArchiveLimits` (`Regira.IO.Compression`, `ArchiveLimits.InMemory` unless set): at
most 10,000 entries, 1 GiB an entry, 512 MiB in all, and at most 100 times the compressed size, for an entry past
1 MiB and for the archive as a whole past 1 MiB. Entries that share their compressed bytes are refused whatever the
limits. The bytes are counted while they are read, so an entry's declared size cannot hide a larger one; past a
limit, `Unzip` throws `InvalidDataException` naming it. `MaxUnzippedSize` is `Limits.MaxTotalLength` until set; set,
it replaces that one limit for this manager, in whatever order the initializer sets it, and never changes `Limits`,
so one `ArchiveLimits` may serve several readers. `null` lifts that one limit. `ZipUtility` and `ZipFileService` apply
the same limits. An archive of uncompressed scans (about 870 times) or sparse database files (100 times and more)
needs a higher `MaxCompressionRatio`.

```csharp
using Regira.IO.Compression;
using Regira.IO.Compression.SharpZipLib;

var small = new ZipManager { MaxUnzippedSize = 100 * 1024 * 1024 };   // 100 MB in all, the other limits as they are
var large = new ZipManager { Limits = new ArchiveLimits { MaxTotalLength = 8L << 30, MaxCompressionRatio = 1_000 } };
```

## When to use SharpZipLib vs ZipFileService

| Scenario | Recommendation |
|----------|---------------|
| Password protection | `IO.Compression.SharpZipLib` |
| Browse / modify archive entries via `IFileService` | `ZipFileService` from `IO.Storage` |
| Build archive from a list of files | Either — both work |
| Unzip an archive from an untrusted source, such as an upload | Either — both hold it to `ArchiveLimits` |

See [IO.Storage ZIP section](../README.md#zip--compression) for `ZipBuilder`, `ZipFileService`, and `ZipUtility`.
