# Regira IO.Storage AI Agent Instructions

> **Exact `using` directives: [`io.storage.namespaces.md`](./io.storage.namespaces.md)** — including which
> types come from `Regira.Common` rather than a storage package.

---

## IO Abstractions (from `Regira.Common`)

The IO abstraction hierarchy provides the common file contract used throughout IO.Storage, Drawing, and Office.

### Interface hierarchy

```
┌───────────────────┐    ┌───────────────────┐
│ IMemoryBytesFile  │    │ IMemoryStreamFile │
└─────────┬─────────┘    └─────────┬─────────┘
          └────────────┬───────────┘
                       │
                  IMemoryFile
                ┌──────────────┐
                │ INamedFile   │──▶ FileName
                └──────────────┘
                       │
                ┌──────────────┐
                │ IStorageFile │──▶ Identifier, Path, Prefix
                └──────────────┘
                       │
                ┌──────────────┐
                │ IBinaryFile  │
                └──────────────┘
                       │
                ┌──────────────┐
                │  ITextFile   │──▶ Contents
                └──────────────┘
```

### `BinaryFileItem`

The standard concrete implementation of `IBinaryFile`.

<!-- no-compile -->
```csharp
var file = new BinaryFileItem
{
    FileName    = "invoice.pdf",
    Bytes       = pdfBytes,
    ContentType = "application/pdf"
};
```

Implicit conversions from `byte[]` and `Stream`:

<!-- no-compile -->
```csharp
BinaryFileItem f1 = pdfBytes;
BinaryFileItem f2 = someStream;
```

### Extension methods — `MemoryFileExtensions` / `BinaryFileExtensions`

Both live in `Regira.IO.Extensions` in **`Regira.Common`**. `GetBytes()`/`GetStream()`/`GetLength()`/
`HasContent()` come from `MemoryFileExtensions` and work on any `IMemoryFile`; the `ToBinaryFile(...)`
factories come from `BinaryFileExtensions`.

<!-- no-compile -->
```csharp
byte[]? bytes  = file.GetBytes();
Stream? stream = file.GetStream();
long    length = file.GetLength();
bool    hasIt  = file.HasContent();

IBinaryFile f1 = bytes.ToBinaryFile("application/pdf");   // byte[] / Stream overloads take a content type
IBinaryFile f2 = stream.ToBinaryFile("text/csv");
IBinaryFile f3 = memoryFile.ToBinaryFile("copy.pdf");      // the IMemoryFile overload takes a file name
```

⚠️ **`GetBytes()` is the accessor, not `.Bytes`.** `IMemoryFile` extends both `IMemoryBytesFile` (`Bytes`)
and `IMemoryStreamFile` (`Stream`), and a producer fills only one of them — anything built from a stream
(`stream.ToMemoryFile(...)`) leaves `Bytes` null, and `HasBytes()` reports `false` for it. Which half a
given result carries is a property of the **method**, not of the implementation you registered: across the
Office backends one PDF manager returns bytes from `Split` and a stream from `Merge`, and two HTML→PDF
implementations return a stream where a third returns bytes. So there is nothing to check at the call site.
Reading `.Bytes` yields an empty response body with no error. `GetBytes()` reads whichever half is
populated.

### `ContentTypeUtility`

```csharp
using Regira.IO.Utilities;   // ContentTypeUtility, FileUtility — package Regira.Common

string mime = ContentTypeUtility.GetContentType("report.pdf");  // "application/pdf"
string? ext = ContentTypeUtility.GetExtension("image/webp");    // "webp" (no leading dot)

// once at startup: the map is shared, so every later lookup reads the addition
ContentTypeUtility.Extend(new Dictionary<string, string[]> { { "abc", ["application/x-abc"] } });
```

For an extension the map knows, `Extend` appends the types and `GetContentType` keeps answering the first one. `js`
answers `text/javascript`. `GetExtension` answers one fixed extension per type: one whose first type it is, then the
usual one (`jpg`, `html`, `txt`), then the first in alphabetical order (`xml`, `js`, `tif`).

The map ignores case and knows the common web types (`webp`, `avif`, `heic`, `json`, `md`, `webm`, `woff2`, `mjs`,
…); an extension it does not know answers `application/octet-stream`.

### `FileUtility`

<!-- no-compile -->
```csharp
byte[]  bytes  = FileUtility.GetBytes(stream);
Stream  stream = FileUtility.GetStream(bytes);
string  text   = FileUtility.GetString(bytes, Encoding.UTF8);
string  b64    = FileUtility.GetBase64String(bytes);
byte[]  back   = FileUtility.GetBytes(b64);             // Base64 → bytes
byte[]  encoded = FileUtility.GetBytesFromString(text); // text → bytes (encoding)
```

---

## Installation

```bash
# Local file system (also ships the shared abstractions)
dotnet add package Regira.IO.Storage

# Azure Blob Storage
dotnet add package Regira.IO.Storage.Azure

# SSH / SFTP
dotnet add package Regira.IO.Storage.SSH

# GitHub
dotnet add package Regira.IO.Storage.GitHub

# Raw TCP port, write-only (a label printer on 9100)
dotnet add package Regira.IO.Storage.SimpleTCP
```

---

## Key Concept: Identifier vs. Path vs. URI

All `IFileService` methods use **identifiers** — paths relative to the storage root.

```
Root        →  /var/app/storage/
Prefix      →                   invoices/2024/
FileName    →                                 inv-001.pdf
Identifier  →                   invoices/2024/inv-001.pdf   ← use this in all API calls
Path        →  /var/app/storage/invoices/2024/inv-001.pdf
```

*The Path is intended for internal use only. When working with `IFileService`, always use the Identifier — it abstracts away backend differences and ensures portability.*

| Concept | Description |
|---|---|
| `Root` | Backend-specific base address (local path, Azure container URL, SFTP base dir) |
| `Identifier` | Relative key — `Prefix + FileName` — portable across backend swaps |
| `Path` | `Root + Identifier` — full absolute address |

> **Path containment.** The local, SFTP, blob and GitHub backends resolve every identifier against `Root` and throw `UnauthorizedAccessException` when it escapes the root (e.g. via `../`). The blob and GitHub backends check the address as a URL reads it (`%2e` is a dot) and as a server that decodes `%2f` into a `/` would; they and the SFTP backend also refuse a null character, where a server may end the path. The GitHub backend refuses an identifier holding a `?` the same way, whatever `Contained` says, unless `AllowRefInIdentifier` lets a read name its ref. Zip extraction to a folder (the `targetDirectory` overloads of `ZipUtility.Unzip`) enforces the same containment, while `ZipUtility.Unzip(IBinaryFile)` returns each entry name as stored, `../x` included — pass one through `SafeFileNames.ToRelativePath` before using it as a path. Folder names compare as the file system does: regardless of case on Windows and macOS, exactly elsewhere. This is on by default (`Contained = true` in `FileSystemOptions`/`SftpConfig`/`AzureOptions`/`GitHubOptions`) — only disable it for trusted, non-user input.

---

## IFileService

All backends implement this single interface.

### Read

<!-- no-compile -->
```csharp
Task<bool>                Exists(string identifier)
Task<byte[]?>             GetBytes(string identifier)
Task<Stream?>             GetStream(string identifier)
Task<StoredFileInfo?>     GetInfo(string identifier)               // size and last-modified time, without the content
Task<IEnumerable<string>> List(FileSearchObject? so = null)
IAsyncEnumerable<string>  ListAsync(FileSearchObject? so = null)  // NET10+; what List returns, once List has read it all
```

> `GetInfo` reads the store's own metadata into a `StoredFileInfo(long Length, DateTime? LastModified)`
> (`Regira.IO.Storage`, `LastModified` in UTC), and answers `null` for a missing file or a folder. `List` answers
> identifiers only, so a listing that shows sizes or dates calls `GetInfo` per identifier. GitHub leaves
> `LastModified` `null`: its contents API carries no time. A zip entry's `Length` is the size the archive records,
> and its `LastModified` its DOS time, kept to two seconds and read in the server's time zone, so it is exact only for
> an archive written in that zone. An `IFileService` of your own that does not implement `GetInfo` opens the content
> with `GetStream` to measure it, reading it through unless the stream knows its length, leaves `LastModified` `null`,
> and answers `null` when `GetStream` does: a store whose `GetStream` throws for a missing file or a folder implements
> `GetInfo` itself.

### Write

<!-- no-compile -->
```csharp
Task<string> Save(string identifier, byte[] bytes,  string? contentType = null)
Task<string> Save(string identifier, Stream stream, string? contentType = null)
Task         Move(string sourceIdentifier, string targetIdentifier)
Task         Delete(string identifier)
```

> `Save` returns the **identifier** of the stored file — portable across backends, safe to feed straight back into `GetBytes`/`Exists`/`Delete`. It may differ from your input (normalized separators/prefix). Use `GetAbsoluteUri(identifier)` when you need the full address.

### URI Helpers

<!-- no-compile -->
```csharp
string  Root { get; }
string  GetAbsoluteUri(string identifier)   // relative → absolute
string  GetIdentifier(string uri)           // absolute → relative
string? GetRelativeFolder(string identifier) // extract parent folder
```

---

## FileSearchObject

Filter parameter for `List()`.

| Property | Type | Default | Description |
|---|---|---|---|
| `FolderUri` | `string?` | `null` | Restrict to this folder |
| `Extensions` | `ICollection<string>?` | `null` | Filter by extension — e.g. `[".jpg", ".png"]` |
| `Recursive` | `bool` | `false` | Include subdirectories |
| `Type` | `FileEntryTypes` | `All` | `Files`, `Directories`, or `All` |

<!-- no-compile -->
```csharp
var images = await storage.List(new FileSearchObject
{
    FolderUri  = "products/",
    Extensions = [".jpg", ".webp"],
    Recursive  = true,
    Type       = FileEntryTypes.Files
});

// The same identifiers as List, in its order, after the whole listing is read (NET10+)
await foreach (var image in storage.ListAsync(new FileSearchObject
{
    FolderUri  = "products/",
    Extensions = [".jpg", ".webp"],
    Recursive  = true,
    Type       = FileEntryTypes.Files
}))
{
    // process image identifier as it arrives
}
```

---

## Implementations

### Local File System — `BinaryFileService`

**Package:** `Regira.IO.Storage`

```csharp
var service = new BinaryFileService(new FileSystemOptions { RootFolder = "/var/app/storage" });
```

| Option | Type | Default | Description |
|---|---|---|---|
| `RootFolder` | `string` | `""` | Base directory; all identifiers resolve inside it. Empty while `Contained` is `true` (a missing configuration key): the first call throws `InvalidOperationException`. Empty with `Contained = false`: identifiers are paths, relative to the working directory or absolute |
| `Contained` | `bool` | `true` | Reject identifiers that escape `RootFolder` (path traversal) |

`List` answers identifiers with `/` between folders on every platform, as `Save` does, so they compare and split
the same everywhere; either separator is accepted back.

**Serving a stored file from a controller.** Return it through Regira.Web's `this.File(file, inline)`
(`Regira.Web.Extensions`; `web.instructions` → *ControllerExtensions*), not ASP.NET's `File(stream, contentType,
name)`: it answers 404 for a missing file and sends `X-Content-Type-Options: nosniff` and, for every file but a PDF,
`Content-Security-Policy: sandbox`, so an upload named `.html` or `.svg` runs no script on the API's origin. The
content type follows the name:
`return this.File(new BinaryFileItem { FileName = name, Stream = await files.GetStream(identifier) }, inline: false);`

**Credential-protected network share (UNC)** — use `NetworkFileService` with a `NetworkShareCommunicator`; it authenticates lazily on the first file operation. Windows only (WNet API) — on other platforms mount the share at OS level and use plain `FileSystemOptions`. Dispose the communicator on shutdown; connections are ref-counted per share + user process-wide, so only disposing the last communicator on a share releases it. Use `Reconnect()` — not `Close()` + `Open()` — to recover a connection cancelled outside the process.

```csharp
services.AddSingleton(new NetworkFileSystemOptions
{
    RootFolder = @"\\fileserver\share\uploads",           // must be a UNC path
    UserName   = configuration["Storage:Share:UserName"]!,
    Password   = configuration["Storage:Share:Password"],
    Domain     = configuration["Storage:Share:Domain"]    // optional — or "DOMAIN\user" as UserName
});
services.AddSingleton<NetworkShareCommunicator>();
services.AddSingleton<IFileService, NetworkFileService>();
```

`NetworkFileSystemOptions` extends `FileSystemOptions` with `UserName` *(required)*, `Password` and `Domain`.

**Text files** — wrap any `IFileService` with `DefaultTextFileService`:

<!-- no-compile -->
```csharp
var text = new DefaultTextFileService(anyFileService, Encoding.UTF8);
string? content = await text.GetContents("config/app.json");
await text.Save("config/app.json", jsonString);
```

---

### Azure Blob Storage — `BinaryBlobService`

**Package:** `Regira.IO.Storage.Azure`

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
|---|---|---|---|
| `ConnectionString` | `string` | *(required)* | Azure Storage connection string |
| `ContainerName` | `string` | *(required)* | Blob container name |
| `CreateContainerIfNotExists` | `bool` | `true` | Auto-create the container on `Open()`; set `false` to fail fast on a misconfigured name |
| `Contained` | `bool` | `true` | Reject identifiers that escape the container (path traversal) — without it, `../other/x` names a blob in container `other` |

`Save` stores its `contentType` as the blob's `Content-Type`, which decides whether a browser following a SAS or CDN
link shows the file or downloads it. Without one — `null`, empty or blank — the type comes from the identifier's
extension. Never pass an upload's `IFormFile.ContentType`: the client chose it, so an `avatar.png` declared `text/html`
would be served as a web page. Leave the argument out, or derive it from the name with
`ContentTypeUtility.GetContentType(fileName)`. `Save` sets no `Content-Encoding`; a blob that already carries one keeps
it until it is saved again.

---

### SSH / SFTP — `SftpService`

**Package:** `Regira.IO.Storage.SSH`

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
|---|---|---|---|
| `Host` | `string` | *(required)* | SSH server hostname |
| `Port` | `int` | `22` | SSH port |
| `UserName` | `string` | *(required)* | Login username |
| `Password` | `string?` | `null` | Login password |
| `HostKeyFingerprint` | `string?` | `null` | The server's SHA-256 host key fingerprint, as `ssh-keygen -lf` prints it (`SHA256:` and 43 characters), or several separated by commas: one per key type, or the old and the new key while it is replaced. Checked on every key exchange before the password is sent: a server presenting another key is refused with an `SshConnectionException` naming the key it presented. **Left empty or blank, the communicator does not connect** (`InvalidOperationException`) unless `AllowAnyHostKey` is set; a value that is not a SHA-256 fingerprint throws `ArgumentException` when the communicator is created. Read when the communicator is created |
| `AllowAnyHostKey` | `bool` | `false` | Connect without checking the host key when no fingerprint is set: any server answering at the address receives the password. Logs a warning once per communicator created with an `ILogger<SftpCommunicator>`, and says nothing without one. A configured fingerprint is checked whatever this is. Read when the communicator is created |
| `ContainerName` | `string` | `"/"` | Remote base directory |
| `Contained` | `bool` | `true` | Reject identifiers that escape `ContainerName` (path traversal) |

> `SftpCommunicator` holds a persistent connection. Dispose it on application shutdown.

> **The host key fingerprint.** Get it from the server itself, or from its administrator over a channel you already trust: `ssh-keygen -lf /etc/ssh/ssh_host_ed25519_key.pub` on the server prints it. The server has one key file per key type and SSH.NET picks the type: the Ed25519 key if the server has one, else ECDSA, else RSA, so configure that key's fingerprint, or the fingerprints of all of them separated by commas. `ssh-keyscan sftp.example.com | ssh-keygen -lf -` reads it over the network, which only helps when that network can be trusted. When a connection is refused for another key, confirm the new fingerprint the same way rather than copying it from the error: a replaced key and an impersonating server look the same from the client.

---

### GitHub — `GitHubService`

**Package:** `Regira.IO.Storage.GitHub`

```csharp
ISerializer jsonSerializer = new Regira.Serializing.Newtonsoft.Json.JsonSerializer();   // package Regira.Serializing.Newtonsoft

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

| Option | Type | Default | Description |
|---|---|---|---|
| `Uri` | `string` | *(required)* | GitHub API repository endpoint (`https://api.github.com/repos/{owner}/{repo}`) |
| `Key` | `string?` | `null` | Personal Access Token (sent as `Authorization: Bearer` header); unauthenticated requests hit stricter rate limits |
| `UserAgent` | `string?` | assembly name | `User-Agent` header — GitHub requires a non-empty value |
| `Branch` | `string` | `"main"` | Branch `Save`/`Move`/`Delete` commit to; reads take the repository's default branch |
| `CommitMessage` | `string?` | auto | Commit message for `Save`/`Delete` |
| `ContentPath` | `string?` | repo root | Sub-path within the repository used as `Root` |
| `Contained` | `bool` | `true` | Reject identifiers that escape `Root` (path traversal) |
| `AllowRefInIdentifier` | `bool` | `false` | Let a read name its branch, tag or commit as `?ref={ref}` at the end of the identifier; writes never take one |

Fully implements `IFileService`: reads via the contents API, whose answer carries no time, so `GetInfo` leaves `LastModified` `null`; `Save`/`Move`/`Delete` create commits on `Branch`. A file over 1 MB, whose content that API leaves out, is read from its git blob in a second request (GitHub stores files up to 100 MB); such a read is held in memory whole, more than once over while it reads, and throws `TaskCanceledException` when it takes longer than `HttpClient`'s 100-second timeout, as every request does: a 100 MB file needs about 8 Mbit/s. Not suited for high-frequency writes (every write is a commit). An identifier is a path below `Root` and nothing else: one holding a `?` is refused with `UnauthorizedAccessException` before any request, as one leaving `Root` is, and `List` hands out paths. Reads take the repository's default branch, and a write reads the sha it replaces from `Branch`, the branch it commits to. `WithRef(gitRef)` returns a service on the same repository that reads the given branch, tag or commit and commits to it (GitHub accepts a write to a branch only); a second communicator with another `Branch` does the same for writes. `AllowRefInIdentifier = true` lets a read name its ref as `?ref={ref}` at the end of the identifier, once and with a valid ref name, any other query refused; every ref the token can read, history included, is then open to whoever chooses the identifier, so leave it off where an identifier comes from a request. A write naming a ref is refused either way; `WithRef` and `AllowRefInIdentifier` take a ref of letters, digits, `.`, `_`, `-` and `/`, and identifiers `List` hands out under such a ref carry it escaped (`sub/b.txt?ref=feature%2Fx`), folders included. An entry is addressed by the name the repository stores, as one path segment: `List` writes a `?`, `#`, `%` or `\` in a name as `%3F`, `%23`, `%25` or `%5C`, and an identifier written by hand does the same (a `#` written as it is is part of the name too), so every identifier `List` hands out reads, lists and deletes that entry and no other. Whitespace at the end of an identifier is not part of it: `"a.txt "` addresses `a.txt`, on every call.

---

### Raw TCP port (a ZPL label printer) — `TCPService`

**Package:** `Regira.IO.Storage.SimpleTCP`

A write-only `ITextFileService` that sends bytes to a host and port as they are, such as a ZPL label to a network
label printer on port 9100:

<!-- no-compile -->
```csharp
using System.Text;
using Regira.IO.Storage.SimpleTCP;   // TCPService, TCPCommunicator, TCPConfig

string zpl = "^XA^FO50,50^ADN,36,20^FDHello^FS^XZ";
using var communicator = new TCPCommunicator(new TCPConfig { Host = "printer01", Port = 9100 });
await new TCPService(communicator).Save("", Encoding.UTF8.GetBytes(zpl));   // the identifier is ignored
```

- The communicator connects on the first `Save` and keeps that connection until it is disposed: use one per job when
  the device closes idle connections.
- The connect has no timeout of its own and runs synchronously: an unreachable host blocks the call until the
  operating system gives up (about 21 seconds on Windows), then throws `SocketException`. Bound it yourself when that
  matters.
- The `string` overload sends the text and waits up to 20 seconds for a reply, which it returns; it throws when none
  arrives. Every other member throws `NotSupportedException` or `NotImplementedException`.
- Plain TCP: nothing is encrypted or authenticated, so keep it to a trusted network.

---

## ZIP / Compression

### `ZipFileService` — browse an archive via IFileService

<!-- no-compile -->
```csharp
// Open an existing zip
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
|---|---|---|
| `SourceFile` | `IMemoryFile?` | Existing zip to open — omit to start empty |
| `Password` | `string?` | Not read by `ZipFileService` — a password-protected zip needs `ZipManager` (below) |

### `ZipBuilder` — create archives

<!-- no-compile -->
```csharp
IMemoryFile zip = await new ZipBuilder()
    .For([new BinaryFileItem { FileName = "report.pdf", Bytes = pdfBytes },
          new BinaryFileItem { FileName = "data.csv",   Bytes = csvBytes }])
    .Build();
```

### `ZipUtility` — zip/unzip helpers

`Zip` is an extension method; `Unzip` is static.

<!-- no-compile -->
```csharp
IMemoryFile archive        = files.Zip();
IMemoryFile folderArchive  = paths.Zip(baseFolder: "/var/exports");
BinaryFileCollection items = ZipUtility.Unzip(existingZip);
string[] extracted         = ZipUtility.Unzip(existingZip, targetDirectory: "/tmp/out");
```

Entries are named after each file's `Identifier` (else `FileName`) with `/` separators, as the ZIP format
requires — an archive made on Windows unzips into the same folders on Linux. `Unzip` also reads `\` as a separator.
`Zip` refuses (`ArgumentException`) a name with a `..` segment, a drive letter or `:`, or a control character, and
drops a leading `/`: no archive it makes unzips outside its folder.

`SafeFileNames` (`Regira.IO.Utilities`, in `Regira.Common`) does the same for names of your own:
`ToRelativePath(name)` normalises or refuses a relative path as above, and `ToFileName(name, fallback)` keeps only a
name's last segment, without characters a file name cannot hold or marks that turn the text direction around, with a
`_` before a Windows device name (`CON`, `NUL`, `COM1`). Billit's embedded documents and the mail readers
(`Regira.Office.Mail.MSGReader`, `MailInput` in `Regira.Office.Mail.Web`) pass attachment names through `ToFileName`.

Every archive the library reads is held to `ArchiveLimits` (`Regira.IO.Compression`, in `Regira.Common`):

| Limit | Default | Past it |
|---|---|---|
| `MaxEntryCount` | 10,000 entries | refused before an entry is read |
| `MaxEntryLength` | 1 GiB an entry | `InvalidDataException` |
| `MaxTotalLength` | 512 MiB read into memory (`ArchiveLimits.InMemory`), 2 GiB extracted to disk (`ArchiveLimits.Default`) | `InvalidDataException` |
| `MaxCompressionRatio` | 100 ×: an entry past 1 MiB against its compressed size, and all entries together past 1 MiB against the archive's own length | `InvalidDataException` |

The bytes are counted as they are inflated, and the message names the limit; an archive open for update
(`ZipFileService`) is also held to an entry's declared size before the entry is opened. Entries that share their
compressed bytes (several directory records pointing at one entry's data, which no ZIP writer produces) are refused
whatever the limits. `ZipUtility.Unzip`, `ZipManager`, `ZipFileService` and MiniPdf's `PdfService` know the
archive's length and check all of this; `ZipUtility.ExtractFiles`, given a `ZipArchive` or its entries, holds the
entries together against their declared compressed sizes and cannot see shared bytes, so prefer `Unzip` for an
upload. Reading into memory (`Unzip` to a collection, `ExtractFiles` of a `ZipArchive`, `ZipFileService`,
`ZipManager`) defaults to `ArchiveLimits.InMemory`; extracting to a folder to `ArchiveLimits.Default`. Each takes an
`ArchiveLimits` for a source that needs more (`ZipFileServiceFactory.Create(file, password, limits)`, or
`ZipFileCommunicator.Limits`); `ZipManager` takes one as `Limits`. Writing over an existing entry (`Save`, `Move`,
`AddFiles`, `ZipBuilder`) replaces it without reading it, keeping its Unix mode and comment; its time becomes now and it moves to the end of the archive. Every member names an entry as `Zip` writes it (`/` separators, no leading `/`,
no empty or `.` segments): `Save("./a.txt")` writes and returns `a.txt`, which `GetBytes("./a.txt")` finds. An archive
from elsewhere may hold two spellings of one name (`a/b.txt` and `a//b.txt`): a lookup takes the entry named exactly
as given, or else the first that normalises to it; a write (`Save`, `Move`, `AddFile(s)`) replaces every spelling of the name it writes, while `Delete`, and `Move` for its source, take the one entry a lookup finds;
`Unzip` into memory returns both, under the same identifier, in archive order, and into a folder writes the later one
over the earlier. A refused extraction to a folder removes the file it was
writing; the files extracted before it stay. A nested archive comes back as an entry, unopened. Answer
`InvalidDataException` with a 400 where an archive comes from outside.

The ratio refuses some legitimate archives: an uncompressed scan (a 300 dpi A4 page as BMP or TIFF packs about 870
times) and a sparse database or disk file (100 times and more). Text, logs, CSV and Office XML stay under 30 times.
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

A damaged entry, whose data no longer matches the CRC-32 the archive records, reads differently per runtime:

| Target | `ZipUtility.Unzip` / `ExtractFiles` / `ZipFileService.GetBytes` |
|---|---|
| `net11.0` | throws `InvalidDataException` once the entry is read to its end |
| `net8.0`, `net10.0` | returns the damaged bytes without an error |

Catch `InvalidDataException` where an archive comes from outside, as you would for a file that is not a zip at all.

### `ZipManager` — password-protected archives

**Package:** `Regira.IO.Compression.SharpZipLib`

```csharp
using Regira.IO.Compression.SharpZipLib;   // ZipManager

IEnumerable<IBinaryFile> files = [new BinaryFileItem { FileName = "report.pdf", Bytes = [] }];
var password = configuration["Exports:ZipPassword"];

var zipManager = new ZipManager { MaxUnzippedSize = 100 * 1024 * 1024 };   // Unzip throws past 100 MB in all
var archive = zipManager.Zip(files, password);                // a Stream, rewound, ready to save or send
var items   = await zipManager.Unzip(archive, password);      // a BinaryFileCollection; a wrong password throws ZipException
```

- A password encrypts every entry with AES-256. 7-Zip and WinZip open the archive; the ZIP folders built into
  Windows Explorer do not.
- `Unzip` decrypts AES and ZipCrypto entries, and copies a stream that cannot seek into memory first. Each entry comes
  back as a `BinaryFileItem` whose `FileName` is its path, with `/` separators (`Identifier` stays empty); one that would leave the folder it is extracted into (a `..` segment, a leading separator
  or a drive) throws `UnauthorizedAccessException` before anything of it is read. `Zip` drops a leading separator
  or drive from a file name and refuses a `..` segment the same way, so it never writes an archive `Unzip` refuses.
- `Unzip` returns file entries only. A directory entry — an empty folder such as `docs/`, which `Zip` writes for a
  file named with a trailing `/` — is skipped, so empty folders do not survive a round trip. `ZipUtility.Unzip(IBinaryFile)`
  returns one as an empty item whose `Identifier` ends in `/`, for an archive without a password; it neither refuses a
  `..` name (*Key Concept: Identifier vs. Path vs. URI* → *Path containment*, above), so check each `Identifier` before using it as a path.
- `Unzip` is held to `Limits`, the `ArchiveLimits` above (`ArchiveLimits.InMemory` unless set), the archive as a
  whole too. `MaxUnzippedSize` is `Limits.MaxTotalLength` (512 MiB by default) until set; set, it replaces that one
  limit for this manager, whatever the initializer's order, and never changes `Limits`. `null` lifts it and keeps the
  others. Past a limit, `InvalidDataException`.
- An input that is not a ZIP, or whose central directory is damaged, throws SharpZipLib's `ZipException`
  (`ICSharpCode.SharpZipLib.Zip`), as a wrong password does. For an upload, catch it beside `InvalidDataException` and
  `UnauthorizedAccessException` and answer a 400.

---

## Helpers

### `FileProcessor` — recursive processing

<!-- no-compile -->
```csharp
await new FileProcessor(fileService).ProcessFiles(
    new FileSearchObject { FolderUri = "exports/", Recursive = true },
    async (uri, svc) => { /* process each file */ }
);
```

The handler runs for one file at a time and receives the file's absolute URI. `Recursive = true` lists the files of every subfolder in one listing; `processRecursively: true` lists folder by folder instead. A handler that wants parallel work adds it itself, with a bound.

### `FileNameHelper` — unique filenames

<!-- no-compile -->
```csharp
var helper = new FileNameHelper(fileService);
string safe = await helper.NextAvailableFileName("invoices/report.pdf");
// → "invoices/report-(1).pdf" when original already exists
```

Customise: `new FileNameHelper.Options { NumberPattern = " ({0})" }`

### `ExportHelper` — copy between services

<!-- no-compile -->
```csharp
await new ExportHelper(source, target)
    .Export(new FileSearchObject { FolderUri = "backups/", Recursive = true });
```

### `FileNameUtility` (`Regira.IO.Storage.FileSystem`) — path helpers

<!-- no-compile -->
```csharp
FileNameUtility.GetAbsoluteUri("folder/file.txt", root)
FileNameUtility.GetRelativeUri(absolutePath, root)
FileNameUtility.GetCleanFileName("folder/sub/file.txt")  // → "file.txt"
FileNameUtility.Combine("folder", "sub", "file.txt")
FileNameUtility.SanitizeFilename(@"CON\report:v2.txt")   // → "_XXX_/report_v2.txt" ('\' on Windows): Windows-invalid characters and reserved segment names are replaced on every platform
FileNameUtility.GetUncShareRoot(@"\\server\share\sub")   // → @"\\server\share" (null for non-UNC)
```

> ⚠️ `SanitizeFilename` is not a traversal guard: `..` segments and a leading separator pass through. Contain an
> untrusted path with `Contained = true` on the service (the default) or with
> `FileNameUtility.EnsureContained(Path.Combine(root, path), root)`, which returns the full path or throws
> `UnauthorizedAccessException`.

---

## DI Registration

Register one backend as `IFileService`; the two below are alternatives. A second `IFileService` registration
replaces the first wherever `IFileService` is injected, so an app that uses both stores registers the second one
by its own type, as the *DI Registration* in [`io.storage.examples.md`](./io.storage.examples.md) does.

```csharp
// Either: local file system
services.AddSingleton<IFileService>(_ =>
    new BinaryFileService(new FileSystemOptions { RootFolder = "/var/app/uploads" }));
```

```csharp
// Or: Azure Blob — register options and communicator separately; the service calls Open() lazily
services.AddSingleton(new AzureOptions
{
    ConnectionString = configuration["Azure:Storage"],
    ContainerName    = "uploads"
});
services.AddSingleton<AzureCommunicator>();
services.AddSingleton<IFileService, BinaryBlobService>();
```

---

## Backend Comparison

| Backend | Package | Write | Listing | Notes |
|---|---|---|---|---|
| `BinaryFileService` | `Regira.IO.Storage` | ✓ | ✓ | Local disk |
| `NetworkFileService` | `Regira.IO.Storage` | ✓ | ✓ | Windows network share (UNC + credentials) |
| `BinaryBlobService` | `Regira.IO.Storage.Azure` | ✓ | ✓ | Azure Blob |
| `SftpService` | `Regira.IO.Storage.SSH` | ✓ | ✓ | Remote SSH/SFTP |
| `GitHubService` | `Regira.IO.Storage.GitHub` | ✓ | ✓ | Writes commit to a branch |
| `TCPService` | `Regira.IO.Storage.SimpleTCP` | ✓ | — | Sends bytes to a TCP port (a ZPL label printer); write-only |
| `ZipFileService` | `Regira.IO.Storage` | ✓ | ✓ | In-memory ZIP archive |
