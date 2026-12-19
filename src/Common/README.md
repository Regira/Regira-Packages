# Regira Common

`Regira.Common` is the shared foundation library used by every other Regira project. It provides file abstractions, general-purpose utilities, normalising, caching, serialising, and lightweight DAL contracts — no external dependencies.

## Projects

| Project | Package | Description |
|---------|---------|-------------|
| `Common` | `Regira.Common` | Core abstractions and utilities |

## Installation

```xml
<PackageReference Include="Regira.Common" Version="6.*" />
```

Most Regira packages pull this in as a transitive dependency, so you rarely need to reference it explicitly.

---

## IO Abstractions

The IO abstraction hierarchy is the most widely referenced part of this library. It is used as the common file contract throughout IO.Storage, Drawing, and Office projects.

### Interface hierarchy

```
┌───────────────────┐    ┌───────────────────┐
│ IMemoryBytesFile  │    │ IMemoryStreamFile │
└─────────┬─────────┘    └─────────┬─────────┘
          └────────────┬───────────┘
                Input Interfaces
                       │
                ▼──────────────▼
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

### BinaryFileItem

The standard concrete implementation of `IBinaryFile`. Its `Path`, a file on this machine, is left out of JSON
(System.Text.Json) both ways: a `BinaryFileItem` bound from a request body never points at a file on the server, and
a response does not show where a file is kept. A body that names only a path binds to an item without contents.

```csharp
byte[] pdfBytes = File.ReadAllBytes("invoice.pdf");

var file = new BinaryFileItem
{
    FileName    = "invoice.pdf",
    Bytes       = pdfBytes,
    ContentType = "application/pdf"
};
```

Implicit conversions are available from `byte[]` and `Stream`:

```csharp
byte[] pdfBytes = File.ReadAllBytes("invoice.pdf");
using var someStream = File.OpenRead("invoice.pdf");

BinaryFileItem f1 = pdfBytes;
BinaryFileItem f2 = someStream;
```

### Extension methods

**`MemoryFileExtensions`** — work with any `IMemoryFile`:

```csharp
IMemoryFile file = new BinaryFileItem { FileName = "invoice.pdf" };

byte[]? bytes  = file.GetBytes();
Stream? stream = file.GetStream();
long    length = file.GetLength();
bool    hasIt  = file.HasContent();
```

**`BinaryFileExtensions`** — factory helpers (`byte[]`/`Stream` overloads take a content type; the `IMemoryFile` overload takes a filename):

```csharp
byte[] bytes = File.ReadAllBytes("invoice.pdf");
using var stream = File.OpenRead("data.csv");
IMemoryFile memoryFile = new BinaryFileItem { Bytes = bytes };

IBinaryFile f1 = bytes.ToBinaryFile("application/pdf");
IBinaryFile f2 = stream.ToBinaryFile("text/csv");
IBinaryFile f3 = memoryFile.ToBinaryFile("copy.pdf");
```

---

## ContentTypeUtility

Auto-detect MIME types from file extensions or byte sequences.

```csharp
string mime = ContentTypeUtility.GetContentType("report.pdf");  // "application/pdf"
string? ext = ContentTypeUtility.GetExtension("image/webp");    // "webp" (no leading dot)
```

Register additional mappings (extensions without leading dot, each mapped to one or more MIME types):

```csharp
ContentTypeUtility.Extend(new Dictionary<string, string[]>
{
    { "abc", ["application/x-abc"] }
});
```

The map is one shared instance, read without regard to case: what `Extend` adds reaches every later lookup, so call
it once at startup. A new extension answers its first type; for one the map knows, `Extend` appends the types, and
`GetContentType` keeps answering the type it had — only `GetExtension` reads the addition. The map knows the common
web types — `webp`, `avif`, `heic`, `json`, `md`, `webm`, `woff2`, `mjs` among them — answers `text/javascript` for
`js` (RFC 9239), and `application/octet-stream` for an extension it does not know.

`GetExtension` answers one fixed extension for a type several extensions share: one whose first type it is, then the
usual one (`jpg`, `html`, `txt`, `mp3`, `mpg`), then the first in alphabetical order — `xml` for `application/xml`,
`js` for `text/javascript`, `tif` for `image/tiff`.

---

## FileUtility

Conversions between bytes, streams, strings, and Base64.

```csharp
using var stream = File.OpenRead("data.bin");

byte[]? bytes   = FileUtility.GetBytes(stream);
Stream? stream2 = FileUtility.GetStream(bytes);
string? text    = FileUtility.GetString(bytes, Encoding.UTF8);
string  b64     = FileUtility.GetBase64String(bytes!);
byte[]  back    = FileUtility.GetBytes(b64);                     // Base64 → bytes
byte[]  encoded = FileUtility.GetBytesFromString(text!);         // text → bytes (encoding)
```

---

## Utilities

### StringUtility / RegexUtility

```csharp
// Validation
bool okEmail = RegexUtility.IsValidEmail("alice@example.com");
bool okUrl   = RegexUtility.IsValidUrl("https://example.com");
bool okPhone = RegexUtility.IsValidPhoneNumber("+32 123 456 789");

// Placeholders {key} and {key:format}, found in the format string only: a value is written as it is and never
// read for placeholders; a placeholder without a value stays as written. A standard format's precision is at most 50
// (FormatPrecisionUtility.DefaultMaxPrecision): {Amount:N2} formats, {Amount:N80} throws a FormatException; a string or
// null value is written as it is, whatever its format. Inject never HTML-encodes: build HTML with HtmlTemplateParser
// (Regira.Web), which does
string line = "{Name} owes {Amount:0.00}".Inject(new { Name = "Ann", Amount = 12.5m }, System.Globalization.CultureInfo.InvariantCulture)!;
```

### CollectionUtility

<!-- no-compile -->
```csharp
List<T>           list     = source.AsList<T>();
IEnumerable<T>    distinct = source.DistinctBy(x => x.Id);
```

### TypeUtility

```csharp
bool isSimple     = TypeUtility.IsSimpleType(typeof(int));
bool isNullable   = TypeUtility.IsNullableType(typeof(int?));
bool isCollection = TypeUtility.IsTypeACollection(typeof(List<string>));
Type underlying   = TypeUtility.GetSimpleType(typeof(int?));   // int
```

### ObjectUtility

<!-- no-compile -->
```csharp
// Merge non-null properties from one or more sources onto target
ObjectUtility.Merge(target, source);

// Populate from an anonymous object or dictionary
ObjectUtility.Fill(target, new { Name = "Alice", Age = 30 });
```

### UriUtility

```csharp
byte[] bytes = File.ReadAllBytes("logo.png");

string slug    = UriUtility.Slugify("Héllo Wörld!");           // "Hello-World" (case is preserved)
string dataUrl = UriUtility.ToBase64ImageUrl(bytes, "image/png");
string abs     = UriUtility.ToAbsoluteUri("../images/logo.png");
```

### DimensionsUtility

```csharp
float inches = DimensionsUtility.MmToIn(25.4f);   // 1.0f
float mm     = DimensionsUtility.InToMm(1.0f);    // 25.4f
float pt72   = DimensionsUtility.ModifyDpi(96f, 96, 72);   // 72f — the same length at another DPI; a Size2D overload converts both sides
```

---

## Dimensions

Shared geometric primitives used by Drawing and PDF projects.

### Size2D

```csharp
var size = new Size2D(800, 600);
var half = size / 2;          // (400, 300)
```

Implicit conversions: from `int` (square), `int[]`, `float[]`.

### Position2D

CSS-style distance from each edge (nullable floats).

```csharp
var pos = new Position2D { Top = 10, Left = 20 };
```

### LengthUnit

```csharp
public enum LengthUnit { Points, Inches, Millimeters, Percent }
```

Used by Drawing DTOs and PDF layout engines when specifying measurements. See [Drawing → DTOs & API Integration](https://regira.github.io/Regira-Packages/src/Common.Media#dtos--api-integration).

---

## Normalizing

Attribute-driven string and object normalisation.

### INormalizer

```csharp
public interface INormalizer
{
    string? Normalize(string? input);
}
```

`DefaultNormalizer` removes diacritics, normalises whitespace, and optionally transforms case:

```csharp
var normalizer = new DefaultNormalizer(new NormalizeOptions
{
    RemoveDiacritics = true,
    Transform        = TextTransform.ToLowerCase
});

string? result = normalizer.Normalize("Héllo Wörld");  // "hello world"
```

### NormalizedAttribute

Decorate properties so `ObjectNormalizer` knows which ones to normalise.

```csharp
public class Article
{
    public string? Title { get; set; }

    [Normalized]
    public string? Name { get; set; }

    [Normalized(SourceProperty = nameof(Title))]
    public string? NormalizedTitle { get; set; }
}
```

<!-- no-compile -->
```csharp
var normalizer = new ObjectNormalizer();
normalizer.HandleNormalize(myEntity, recursive: true);
```

---

## Caching

### ICacheProvider

```csharp
public interface ICacheProvider
{
    IList<string> Keys { get; }
    object?       this[string key] { get; set; }
    T?    Get<T>(string key);
    void  Set<T>(string key, T? value, int? duration = null);
    void  Remove(string key);
    void  RemoveAll();
}
```

`Set`'s `duration` is in seconds; `null` takes the provider's default, and a provider without expiry, such as `DictionaryCacheProvider`, ignores it.

A provider's `Keys`, and enumerating it, return the entries under its key prefix, with the prefix left off; `RemoveAll` removes those entries. A provider without a prefix covers every entry in its store. End a prefix with a separator, such as `"users:"`: a prefix matches by its start, so `user` would also cover the entries of a `users` provider.

### DictionaryCacheProvider

Thread-safe in-memory cache backed by a **static** `ConcurrentDictionary` — entries are shared process-wide across all instances; the optional key prefix is the only isolation between them.

```csharp
var products = new List<string> { "chair", "table" };

var cache = new DictionaryCacheProvider("products:");
cache.Set("list", products);
var list = cache.Get<List<string>>("list");
```

---

## Serializing

### ISerializer

```csharp
public interface ISerializer
{
    string  Serialize<T>(T obj);
    T?      Deserialize<T>(string? content);
    object? Deserialize(string? content, Type type);
}
```

`XmlSerializer` ships in `Common`. JSON serialiser implementations live in separate packages. Inject `ISerializer` in consuming code to stay agnostic.

---

## Security

Thin contracts for pluggable encryption and hashing.

```csharp
public interface IEncrypter
{
    string Encrypt(string plainText, string? key = null);
    string Decrypt(string encryptedText, string? key = null);
}

public interface IHasher
{
    string Hash(string plainText);
    bool   Verify(string plainText, string hashedValue);
}
```

---

## DAL Abstractions

Lightweight database connectivity contracts. Implementations live in the `DAL.*` projects.

### IDbSettings

<!-- no-compile -->
```csharp
string BuildConnectionString(params KeyValuePair<string, string>[] extraOptions);
```

Extend `DbSettingsBase` to implement a provider-specific connection string builder.

### IDbCommunicator

<!-- no-compile -->
```csharp
IDbConnection Open();
IDbConnection Close();
```

`DbCommunicator<TDbConnection>` is the generic implementation; provider-specific communicators (Postgres, MySQL, …) extend it.

### PagingInfo + QueryExtensions

```csharp
var query = Enumerable.Range(1, 100).AsQueryable();

var paging = new PagingInfo { PageSize = 20, Page = 2 };
var page   = query.PageQuery(paging).ToList();
```

### IDbBackupService / IDbRestoreService

Shared backup/restore contracts implemented by the database-specific packages.

```csharp
public interface IDbBackupService
{
    Task<IMemoryFile> Backup();
}

public interface IDbRestoreService
{
    Task Restore(IMemoryFile file);
}
```

See the individual DAL project docs for implementations:
- [MongoDB](https://regira.github.io/Regira-Packages/src/DAL.MongoDB)
- [MySQL](https://regira.github.io/Regira-Packages/src/DAL.MySQL)
- [PostgreSQL](https://regira.github.io/Regira-Packages/src/DAL.PostgreSQL)
- [SQL Server](https://regira.github.io/Regira-Packages/src/DAL.SqlServer)

---

## Collections

### DisposableCollection\<T\>

A `List<T>` that disposes every `IDisposable` element when itself is disposed. Useful for holding image files, streams, or other resources that need coordinated cleanup.

<!-- no-compile -->
```csharp
using var images = new DisposableCollection<IImageFile>();
images.Add((await imageService.Parse(bytes1))!);
images.Add((await imageService.Parse(bytes2))!);
// all entries disposed here
```

---

## Related documentation

| Library | Doc |
|---------|-----|
| Entities & EF Core | [Common.Entities](https://regira.github.io/Regira-Packages/src/Common.Entities) |
| Drawing (images) | [Common.Media](https://regira.github.io/Regira-Packages/src/Common.Media) — uses `IMemoryFile`, `BinaryFileItem`, `Size2D`, `LengthUnit` |
| IO.Storage | [Common.IO.Storage](https://regira.github.io/Regira-Packages/src/Common.IO.Storage) — uses `INamedFile`, `BinaryFileItem`, `ContentTypeUtility` |
| Office.Mail | [Mail docs](https://regira.github.io/Regira-Packages/src/Common.Office/docs/mail) — uses `INamedFile` for attachments |
| TreeList | [TreeList](https://regira.github.io/Regira-Packages/src/TreeList) |

## License

Apache License 2.0 — this package contains no license validation and no runtime limits. See [LICENSE](https://github.com/Regira/Regira-Packages/blob/main/LICENSE). Regira Entities is commercially licensed, free under the Community terms; see the [licensing overview](https://regira.github.io/Regira-Packages/licensing.html).
