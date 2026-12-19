# Regira IO.Storage

Regira IO.Storage provides a **unified abstraction** for file storage operations across multiple backends. All implementations share the same `IFileService` interface, making storage backends interchangeable in consuming code.

## Projects

| Project | Package | Backend | File services |
|---------|---------|---------|-------|
| `Common.IO.Storage` | `Regira.IO.Storage` | Local file system | `BinaryFileService` |
|  | | Windows network share (UNC) | `NetworkFileService` |
|  | | Zip file system | `ZipFileService` |
| `IO.Storage.Azure` | `Regira.IO.Storage.Azure` | Azure Blob Storage | `BinaryBlobService` |
| `IO.Storage.SSH` | `Regira.IO.Storage.SSH` | SFTP / SSH server | `SftpService` |
| `IO.Storage.GitHub` | `Regira.IO.Storage.GitHub` | GitHub repository | `GitHubService` (writes commit to a branch) |

## Installation

```xml
<!-- Local file system (also ships the shared abstractions) -->
<PackageReference Include="Regira.IO.Storage" Version="6.*" />

<!-- Azure Blob Storage -->
<PackageReference Include="Regira.IO.Storage.Azure" Version="6.*" />

<!-- SSH / SFTP -->
<PackageReference Include="Regira.IO.Storage.SSH" Version="6.*" />

<!-- GitHub -->
<PackageReference Include="Regira.IO.Storage.GitHub" Version="6.*" />
```

## Quick Start

<!-- no-compile -->
```csharp
services.AddSingleton<IFileService>(_ =>
    new BinaryFileService(new FileSystemOptions { RootFolder = "/var/app/uploads" }));

// In a service
var bytes = await storage.GetBytes("invoices/2024/inv-001.pdf");
await storage.Save("exports/report.pdf", pdfBytes);
```

## IFileService

All backends implement this interface. **Identifiers** are relative paths within the storage root (e.g. `"folder/file.pdf"`). **URIs** are the absolute addresses returned by `GetAbsoluteUri`.

### Read

<!-- no-compile -->
```csharp
Task<bool>                Exists(string identifier)
Task<byte[]?>             GetBytes(string identifier)
Task<Stream?>             GetStream(string identifier)
Task<StoredFileInfo?>     GetInfo(string identifier)
Task<IEnumerable<string>> List(FileSearchObject? so = null)
```

`GetInfo` answers a file's size and last-modified time (UTC) from the store's metadata, without reading the content,
and `null` for a missing file or a folder. GitHub leaves `LastModified` `null`. A zip entry's size is the one the
archive records, and its time is its DOS time, kept to two seconds and read in the server's time zone, so it is exact
only for an archive written in that zone. An `IFileService` of your own that does not implement `GetInfo` opens the
content with `GetStream` to measure it, leaves `LastModified` `null`, and answers `null` when `GetStream` does: a store
whose `GetStream` throws for a missing file or a folder implements `GetInfo` itself.

### Write

<!-- no-compile -->
```csharp
Task<string> Save(string identifier, byte[] bytes,  string? contentType = null)
Task<string> Save(string identifier, Stream stream, string? contentType = null)
Task         Move(string sourceIdentifier, string targetIdentifier)
Task         Delete(string identifier)
```

> `Save` returns the final identifier used — it may differ if the backend renames on conflict.

> **Passing an `IMemoryFile` to `Save`? Read it with `GetBytes()`, not `.Bytes`.** `IMemoryFile` extends
> both `IMemoryBytesFile` (`Bytes`) and `IMemoryStreamFile` (`Stream`), and a producer fills exactly one —
> which one varies per method, not per implementation. `.Bytes` is therefore `null` for anything built from
> a stream (an Excel export, a PDF merge, a database backup), and `Save(identifier, null!)` writes an empty
> file with no exception. `GetBytes()`/`GetStream()` (`MemoryFileExtensions`, `Regira.IO.Extensions` in
> `Regira.Common`) normalise both halves.

### URI helpers

<!-- no-compile -->
```csharp
string  Root { get; }                        // storage root URI / path
string  GetAbsoluteUri(string identifier)    // relative → absolute
string  GetIdentifier(string uri)            // absolute → relative
string? GetRelativeFolder(string identifier) // extract parent folder
```

## File Identification

Files are addressed uniformly across all backends using three coordinated concepts.

### `IFileService.Root`

Every `IFileService` implementation exposes a `Root` — the backend-specific base address for that storage scope:

| Implementation | `Root` example |
|----------------|----------------|
| `BinaryFileService` | `/var/app/storage` (local path) |
| `BinaryBlobService` | `https://account.blob.core.windows.net/my-container` |
| `SftpService` | `/home/deploy/files` (remote base directory) |
| `GitHubService` | `https://api.github.com/repos/owner/repo/contents/` |

All `IFileService` methods (`GetBytes`, `Save`, `List`, …) accept and return **identifiers** — paths relative to this root — keeping consuming code independent of the backend.

### `IBinaryFile.Identifier` and `IBinaryFile.Prefix`

`BinaryFileItem` (and anything implementing `IBinaryFile` / `IStorageFile`) carries two address parts:

| Property | Description | Example |
|----------|-------------|---------|
| `Prefix` | Sub-folder path below the root, excluding the filename | `"invoices/2024/"` |
| `Identifier` | `Prefix + FileName` — the relative key used in all `IFileService` calls | `"invoices/2024/inv-001.pdf"` |
| `Path` | Full absolute address — `Root + Identifier` | `/var/app/storage/invoices/2024/inv-001.pdf` |

```
Root        →  /var/app/storage/
Prefix      →                   invoices/2024/
FileName    →                                 inv-001.pdf
Identifier  →                   invoices/2024/inv-001.pdf
Path        →  /var/app/storage/invoices/2024/inv-001.pdf
```

The local, SFTP, blob and GitHub backends resolve every identifier against the root and throw
`UnauthorizedAccessException` when it escapes it (through `../`, say). The blob and GitHub backends check the address
as a URL reads it, `%2e` as a dot, and as a server that decodes `%2f` into a `/` would; they and the SFTP backend also
refuse a null character, where a server may end the path. The GitHub backend refuses an identifier holding a `?` the
same way, whatever `Contained` says, unless `AllowRefInIdentifier` lets a read name its ref. Zip extraction to a folder (the
`targetDirectory` overloads of `ZipUtility.Unzip`) checks every entry the same way, while
`ZipUtility.Unzip(IBinaryFile)` returns each entry name as stored, `../x` included — pass one through
`SafeFileNames.ToRelativePath` (`Regira.IO.Utilities`) before using it as a path; `SafeFileNames.ToFileName` keeps only
a name's last segment. `Zip`, `AddFile(s)`, `ZipBuilder` and `ZipFileService.Save`/`Move` refuse an entry name with a `..` segment, a drive letter or a control character, and every member names an entry the same way (`./a.txt` is `a.txt`). Of two entries spelled differently that normalise to one name (`a/b.txt`, `a//b.txt`), a lookup takes the exact spelling first, a write replaces both, and `Unzip` returns both under the same identifier (into a folder, the later one wins). Folder names compare as the file system does: regardless of case on Windows and macOS, exactly elsewhere. The
check is on by default (`Contained = true` on `FileSystemOptions`, `SftpConfig`, `AzureOptions` and `GitHubOptions`);
turn it off only for trusted input. A file-system service with `Contained = true` and an empty `RootFolder` (a
missing configuration key) throws `InvalidOperationException` on its first use; with `Contained = false` an empty
root makes every identifier a path, relative to the working directory or absolute.

### Converting between identifier and absolute URI

`IFileService` provides helpers to move between the two representations:

```csharp
IFileService service = new BinaryFileService(new FileSystemOptions { RootFolder = "/var/app/storage" });

string absolute = service.GetAbsoluteUri("invoices/2024/inv-001.pdf");
// → /var/app/storage/invoices/2024/inv-001.pdf  (or the equivalent Azure/SFTP URL)

string identifier = service.GetIdentifier("/var/app/storage/invoices/2024/inv-001.pdf");
// → invoices/2024/inv-001.pdf

string? folder = service.GetRelativeFolder("invoices/2024/inv-001.pdf");
// → invoices/2024
```

Use `Identifier` as the portable key that survives a backend swap; only resolve to `Path` when you need the actual physical/network address.

## FileSearchObject

Filter parameter for `List()`.

| Property | Type | Default | Description |
|----------|------|---------|-------------|
| `FolderUri` | `string?` | `null` | Restrict to this folder |
| `Extensions` | `ICollection<string>?` | `null` | Filter by extension — e.g. `[".jpg", ".png"]` |
| `Recursive` | `bool` | `false` | Include subdirectories |
| `Type` | `FileEntryTypes` | `All` | `Files`, `Directories`, or `All` |

```csharp
IFileService storage = new BinaryFileService(new FileSystemOptions { RootFolder = "/var/app/storage" });

var images = await storage.List(new FileSearchObject
{
    FolderUri  = "products/",
    Extensions = [".jpg", ".webp"],
    Recursive  = true,
    Type       = FileEntryTypes.Files
});
```

## Implementations

### File System (`BinaryFileService`)

Stores files on the local disk.

**Package:** `Regira.IO.Storage`

```csharp
var service = new BinaryFileService(new FileSystemOptions { RootFolder = "/var/app/storage" });
```

**Network shares** — for a UNC path protected by a username & password, use `NetworkFileService` with a `NetworkShareCommunicator`. The communicator authenticates against the share lazily on the first file operation (or eagerly via `await communicator.Open()`); dispose it on application shutdown to release the connection.

```csharp
services.AddSingleton(new NetworkFileSystemOptions
{
    RootFolder = @"\\fileserver\share\uploads",
    UserName   = configuration["Storage:Share:UserName"]!,
    Password   = configuration["Storage:Share:Password"],
    Domain     = configuration["Storage:Share:Domain"]   // optional — or "DOMAIN\user" as UserName
});
services.AddSingleton<NetworkShareCommunicator>();
services.AddSingleton<IFileService, NetworkFileService>();
```

| Option | Type | Default | Description |
|--------|------|---------|-------------|
| `RootFolder` | `string` | *(required)* | UNC path — `\\server\share[\folder]` |
| `UserName` | `string` | *(required)* | Login username |
| `Password` | `string?` | `null` | Login password |
| `Domain` | `string?` | `null` | Optional domain, prepended as `DOMAIN\user` |
| `Contained` | `bool` | `true` | Reject identifiers that escape `RootFolder` |

> Windows only (uses the WNet API). On Linux/macOS, mount the share at OS level (e.g. `mount.cifs`) and use plain `FileSystemOptions`. Connections are ref-counted per share + user across the process — the share connection is only released when the last communicator on it is disposed. If the connection is cancelled outside the process (e.g. `net use /delete`), call `await communicator.Reconnect()` to re-establish it; `Close()` only drops this communicator's reference.

**Text files** — use `TextFileService` directly, or wrap any `IFileService` with the `DefaultTextFileService` decorator:

<!-- no-compile -->
```csharp
var text = new DefaultTextFileService(anyFileService, Encoding.UTF8);
string? content = await text.GetContents("config/app.json");
await text.Save("config/app.json", jsonString);
```

---

### Azure Blob Storage (`BinaryBlobService`)

**Package:** `Regira.IO.Storage.Azure` — **NuGet dependency:** `Azure.Storage.Blobs`

```csharp
var communicator = new AzureCommunicator(new AzureOptions
{
    ConnectionString = "DefaultEndpointsProtocol=https;AccountName=…",
    ContainerName    = "my-container"
});
await communicator.Open();   // idempotent — safe to call multiple times

var service = new BinaryBlobService(communicator);
```

| Option | Type | Default | Description |
|--------|------|---------|-------------|
| `ConnectionString` | `string?` | `null` | Azure Storage connection string |
| `ContainerName` | `string?` | `null` | Blob container name |
| `CreateContainerIfNotExists` | `bool` | `true` | Create the container when missing — set `false` to fail fast on misconfigured names |
| `Contained` | `bool` | `true` | Reject identifiers that escape the container — without it, `../other/x` names a blob in container `other` |

`Save` stores its `contentType` as the blob's `Content-Type`, which decides whether a browser following a SAS or CDN
link shows the file or downloads it. Without one — `null`, empty or blank — the type comes from the identifier's
extension. Never pass an upload's `IFormFile.ContentType`: the client chose it, so an `avatar.png` declared `text/html`
would be served as a web page. Leave the argument out, or derive it from the name with
`ContentTypeUtility.GetContentType(fileName)`. `Save` sets no `Content-Encoding`; a blob that already carries one keeps
it until it is saved again.

---

### SSH / SFTP (`SftpService`)

**Package:** `Regira.IO.Storage.SSH` — **NuGet dependency:** `SSH.NET`

```csharp
var communicator = new SftpCommunicator(new SftpConfig
{
    Host               = "sftp.example.com",
    Port               = 22,
    UserName           = "deploy",
    Password           = configuration["Sftp:Password"],
    ContainerName      = "/home/deploy/files",
    HostKeyFingerprint = "SHA256:ohD8VZEXGWo6Ez8GSEJQ9WpafgLFsOfLOtGGQCQo6Og"   // required: from the server, ssh-keygen -lf /etc/ssh/ssh_host_ed25519_key.pub
});

var service = new SftpService(communicator);
```

| Option | Type | Default | Description |
|--------|------|---------|-------------|
| `Host` | `string` | *(required)* | SSH server hostname |
| `Port` | `int` | `22` | SSH port |
| `UserName` | `string` | *(required)* | Login username |
| `Password` | `string?` | `null` | Login password |
| `HostKeyFingerprint` | `string?` | `null` | The server's SHA-256 host key fingerprint, as `ssh-keygen -lf` prints it (`SHA256:` and 43 characters), or several separated by commas: one per key type, or the old and the new key while it is replaced. Checked on every key exchange before the password is sent: a server presenting another key is refused with an `SshConnectionException` naming the key it presented. **Left empty or blank, the communicator does not connect** (`InvalidOperationException`) unless `AllowAnyHostKey` is set; a value that is not a SHA-256 fingerprint throws `ArgumentException` when the communicator is created. Read when the communicator is created |
| `AllowAnyHostKey` | `bool` | `false` | Connect without checking the host key when no fingerprint is set: any server answering at the address receives the password. Logs a warning once per communicator created with an `ILogger<SftpCommunicator>`, and says nothing without one. A configured fingerprint is checked whatever this is. Read when the communicator is created |
| `ContainerName` | `string?` | `"/"` | Remote base directory |
| `Contained` | `bool` | `true` | Reject identifiers that escape `ContainerName` |

> `SftpCommunicator` holds a single persistent connection. Dispose it on application shutdown.

> **The host key fingerprint.** Get it from the server itself, or from its administrator over a channel you already trust: `ssh-keygen -lf /etc/ssh/ssh_host_ed25519_key.pub` on the server prints it. The server has one key file per key type and SSH.NET picks the type: the Ed25519 key if the server has one, else ECDSA, else RSA, so configure that key's fingerprint, or the fingerprints of all of them separated by commas. `ssh-keyscan sftp.example.com | ssh-keygen -lf -` reads it over the network, which only helps when that network can be trusted. When a connection is refused for another key, confirm the new fingerprint the same way rather than copying it from the error: a replaced key and an impersonating server look the same from the client.

---

### GitHub (`GitHubService`)

**Package:** `Regira.IO.Storage.GitHub` — **NuGet dependency:** none (uses `HttpClient`)

```csharp
ISerializer jsonSerializer = new JsonSerializer();   // e.g. Regira.Serializing.Newtonsoft

var service = new GitHubService(
    new GitHubCommunicator(new GitHubOptions
    {
        Uri       = "https://api.github.com/repos/owner/repo",
        Key       = configuration["GitHub:Token"],   // PAT — optional for public-repo reads; keep it out of source
        UserAgent = "MyApp/1.0"
    }),
    jsonSerializer
);

// another branch, tag or commit is named in code, never in an identifier: reads go to it and writes commit to it
GitHubService archive = service.WithRef("archive");
```

Every communicator sends through a connection pool the package shares, and every request carries its own headers, the token included.

| Option | Type | Description |
|--------|------|-------------|
| `Uri` | `string` | GitHub API repository endpoint (`https://api.github.com/repos/{owner}/{repo}`) |
| `Key` | `string?` | Personal Access Token (required for writes and private repos) |
| `UserAgent` | `string?` | `User-Agent` header — GitHub requires a non-empty value |
| `Branch` | `string` | Branch `Save`/`Move`/`Delete` commit to (default `"main"`); reads take the repository's default branch |
| `CommitMessage` | `string?` | Commit message for `Save`/`Delete` (default: auto-generated) |
| `ContentPath` | `string?` | Sub-path within the repository used as `Root` |
| `Contained` | `bool` | Reject identifiers that escape `Root` (default `true`) |
| `AllowRefInIdentifier` | `bool` | Let a read name its branch, tag or commit as `?ref={ref}` at the end of the identifier (default `false`); writes never take one |

Fully implements `IFileService` — `Save`/`Move`/`Delete` create commits on `Branch`, so it's not suited for high-frequency writes.
A file over 1 MB, whose content the contents API leaves out, is read from its git blob in a second request (GitHub stores
files up to 100 MB). Such a read is held in memory whole, more than once over while it reads, and
throws `TaskCanceledException` when it takes longer than `HttpClient`'s 100-second timeout, as every request does: a
100 MB file needs about 8 Mbit/s.

An identifier is a path below `Root` and nothing else: one holding a `?` is refused with `UnauthorizedAccessException` before any request, as one leaving `Root` is, and `List` hands out paths. Reads take the repository's default branch, and a write reads the sha it replaces from `Branch`, the branch it commits to. `WithRef(gitRef)` returns a service on the same repository that reads the given branch, tag or commit and commits to it (GitHub accepts a write to a branch only); a second communicator with another `Branch` does the same for writes. `AllowRefInIdentifier = true` lets a read name its ref as `?ref={ref}` at the end of the identifier, once and with a valid ref name, any other query refused; every ref the token can read, history included, is then open to whoever chooses the identifier, so leave it off where an identifier comes from a request. A write naming a ref is refused either way; `WithRef` and `AllowRefInIdentifier` take a ref of letters, digits, `.`, `_`, `-` and `/`, and identifiers `List` hands out under such a ref carry it escaped (`sub/b.txt?ref=feature%2Fx`), folders included. An entry is addressed by the name the repository stores, as one path segment: `List` writes a `?`, `#`, `%` or `\` in a name as `%3F`, `%23`, `%25` or `%5C`, and an identifier written by hand does the same (a `#` written as it is is part of the name too), so every identifier `List` hands out reads, lists and deletes that entry and no other. Whitespace at the end of an identifier is not part of it: `"a.txt "` addresses `a.txt`, on every call.

## ZIP / Compression

### ZipFileService — browse an archive via IFileService

`ZipFileService` implements `IFileService` and `IDisposable`. Construct it with a `ZipFileCommunicator` that points to an existing archive or starts a fresh one:

<!-- no-compile -->
```csharp
// Open an existing zip file
using var zipService = new ZipFileService(new ZipFileCommunicator { SourceFile = existingZip });
var entries = await zipService.List(new FileSearchObject { Recursive = true, Type = FileEntryTypes.Files }); // every file, not only the top level
var bytes   = await zipService.GetBytes("report.pdf");

// Start a new empty archive
using var newZip = new ZipFileService(new ZipFileCommunicator());
await newZip.Save("data.csv", csvBytes);
```

`List` and `Save` answer identifiers with `/` between folders, and a `FolderUri` — written with either separator —
matches that folder as a whole: `dir2/dir2.1` does not include `dir2/dir2.10`.
`List` reads a `FileSearchObject` as `BinaryFileService` does: the folder's own entries unless `Recursive`, and files,
folders or both as `Type` says. The folders are those the entries lie in, so an archive lists them whether or not it
holds an entry of their own.

| `ZipFileCommunicator` | Type | Description |
|-----------------------|------|-------------|
| `SourceFile` | `IMemoryFile?` | Existing zip to open — omit to start empty |
| `Password` | `string?` | Currently not consumed by `ZipFileService` — for password-protected ZIPs use `Regira.IO.Compression.SharpZipLib` (see [Compression](https://regira.github.io/Regira-Packages/src/Common.IO.Storage/docs/compression.html)) |

> `ZipFileServiceFactory` is a convenience wrapper: `new ZipFileServiceFactory().Create(sourceFile, password)` is equivalent to constructing `ZipFileService` directly.

### ZipBuilder — create archives

```csharp
byte[] pdfBytes = [/* … */], csvBytes = [/* … */];

IMemoryFile zip = await new ZipBuilder()
    .For([new BinaryFileItem { FileName = "report.pdf", Bytes = pdfBytes },
          new BinaryFileItem { FileName = "data.csv",   Bytes = csvBytes }])
    .Build();
```

### ZipUtility — zip/unzip helpers

`Zip` is an extension method; `Unzip` is a static method on `ZipUtility`.

<!-- no-compile -->
```csharp
IMemoryFile zipFromFiles    = files.Zip();                             // collection → zip
IMemoryFile zipFromPaths    = paths.Zip(baseFolder: "/var/exports");   // paths → zip
BinaryFileCollection items  = ZipUtility.Unzip(existingZip);           // zip → collection
string[] extracted          = ZipUtility.Unzip(existingZip, targetDirectory: "/tmp/out");
```

An entry is named after the file's `Identifier` (its `FileName` when there is none) with `/` between folders,
as the ZIP format requires, so an archive made on Windows unzips into the same folders on Linux and macOS.
`Unzip` reads a `\` in an entry name as a separator too.

Every archive the library reads is held to `ArchiveLimits` (`Regira.IO.Compression`): at most 10,000 entries,
1 GiB an entry, in all 512 MiB read into memory (`ArchiveLimits.InMemory`) or 2 GiB extracted to a folder
(`ArchiveLimits.Default`), and at most 100 times the compressed size, for an entry past 1 MiB and for the archive as
a whole past 1 MiB. The bytes are counted as they are inflated (an archive open for update is also held to an
entry's declared size before the entry is opened), and a read past a limit throws `InvalidDataException` naming the
limit (`ArchiveLimits.MaxTotalLength`, say): answer it with a 400, as for a file that is not a zip. Entries that share
their compressed bytes, which no ZIP writer produces, are refused whatever the limits. `ZipUtility.Unzip`,
`ZipFileService` and `ZipManager` check all of this; `ExtractFiles`, given a `ZipArchive` or its entries, does not
know the archive's length, so it holds the entries against their declared compressed sizes and cannot see shared
bytes: prefer `Unzip` for an upload. Each takes an `ArchiveLimits` for a source that needs more
(`ZipFileServiceFactory.Create`, or `ZipFileCommunicator.Limits`); `ZipManager` takes one as `Limits`. Writing over an
existing entry replaces it without reading it, keeping its Unix mode and comment; its time becomes now and it moves to the end of the archive. A refused extraction to a folder removes the file it was writing; the
files extracted before it stay. A nested archive comes back as an entry like any other, unopened.

The ratio refuses some legitimate archives: an uncompressed scan (a 300 dpi A4 page as BMP or TIFF packs about 870
times) and a sparse database or disk file (100 times and more); text, logs, CSV and Office XML stay under 30 times.
Raise the limit for a source that holds them:

```csharp
using Regira.IO.Compression;   // ArchiveLimits, in Regira.Common

var upload = new BinaryFileItem { Bytes = [] };
// an archive of uncompressed scans: a higher ratio, and more in memory; every other limit keeps its default
var limits = ArchiveLimits.InMemory;
limits.MaxCompressionRatio = 1_000;
limits.MaxTotalLength = 2L << 30;
using var items = ZipUtility.Unzip(upload, limits);
using var browsed = new ZipFileServiceFactory().Create(upload, null, limits);
```

On .NET 11, reading an entry to its end checks the entry against the CRC-32 its archive records. This applies to
`ZipUtility.Unzip`, `ExtractFiles` and `ZipFileService.GetBytes`, which throw `InvalidDataException` for a damaged
entry. On .NET 8 and .NET 10, the same read returns the damaged bytes without an error. Catch `InvalidDataException`
where an archive comes from outside, as you would for a file that is not a zip at all.

## Helpers

### FileProcessor — recursive processing

```csharp
IFileService fileService = new BinaryFileService(new FileSystemOptions { RootFolder = "/var/app/storage" });

await new FileProcessor(fileService).ProcessFiles(
    new FileSearchObject { FolderUri = "exports/", Recursive = true },
    async (uri, svc) => { /* process each file */ }
);
```

The handler runs for one file at a time and receives the file's absolute URI. `Recursive = true` lists the files of every subfolder in one listing; `processRecursively: true` lists folder by folder instead. A handler that wants parallel work adds it itself, with a bound.

### FileNameHelper — unique filenames

```csharp
IFileService fileService = new BinaryFileService(new FileSystemOptions { RootFolder = "/var/app/storage" });

var helper = new FileNameHelper(fileService);
string safe = await helper.NextAvailableFileName("invoices/report.pdf");
// → "invoices/report-(1).pdf" when "invoices/report.pdf" already exists
```

Customise the pattern: `new FileNameHelper.Options { NumberPattern = " ({0})" }`

### ExportHelper — copy between services

```csharp
IFileService source = new BinaryFileService(new FileSystemOptions { RootFolder = "/var/app/storage" });
IFileService target = new BinaryFileService(new FileSystemOptions { RootFolder = "/mnt/backup" });

await new ExportHelper(source, target)
    .Export(new FileSearchObject { FolderUri = "backups/", Recursive = true });
```

### FileNameUtility (`Regira.IO.Storage.FileSystem`) — path helpers

<!-- no-compile -->
```csharp
FileNameUtility.GetAbsoluteUri("folder/file.txt", root)
FileNameUtility.GetRelativeUri(absolutePath, root)
FileNameUtility.GetCleanFileName("folder/sub/file.txt")  // → "file.txt"
FileNameUtility.Combine("folder", "sub", "file.txt")
FileNameUtility.SanitizeFilename(@"CON\report:v2.txt")   // → "_XXX_/report_v2.txt" ('\' on Windows) — replaces the characters Windows rejects and any path segment that exactly matches a Windows reserved name ("con.txt" is left as-is), on every platform
FileNameUtility.GetUncShareRoot(@"\\server\share\sub")   // → @"\\server\share" (null for non-UNC)
```

`SanitizeFilename` makes a path valid, not safe: `..` segments and a leading separator pass through. The file
services refuse an identifier that leaves their root while `Contained` is on (the default); for a path you build
yourself from untrusted input, `FileNameUtility.EnsureContained(Path.Combine(root, path), root)` returns the full path
or throws `UnauthorizedAccessException`.

## Overview

1. **[Index](https://regira.github.io/Regira-Packages/src/Common.IO.Storage/)** — Overview, interface, and implementation reference
1. [Examples](https://regira.github.io/Regira-Packages/src/Common.IO.Storage/docs/examples.html) — Backend swap, transform & re-upload, GitHub→Azure mirror, ZIP export, safe upload
1. [Compression](https://regira.github.io/Regira-Packages/src/Common.IO.Storage/docs/compression.html) — SharpZipLib's `ZipManager`: password-protected ZIP, and a size cap for an untrusted archive

## License

Apache License 2.0 — this package contains no license validation and no runtime limits. See [LICENSE](https://github.com/Regira/Regira-Packages/blob/main/LICENSE). Regira Entities is commercially licensed, free under the Community terms; see the [licensing overview](https://regira.github.io/Regira-Packages/licensing.html).
