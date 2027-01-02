# Regira Office.Csv

Regira Office.Csv provides async CSV read and write via CsvHelper, with both generic (typed) and non-generic (dictionary) modes.

## Projects

| Project | Package | Backend |
|---------|---------|---------|
| `Common.Office` | *(transitive)* | Shared abstractions |
| `Csv.CsvHelper` | `Regira.Office.Csv.CsvHelper` | CsvHelper v33 |

## Installation

```xml
<PackageReference Include="Regira.Office.Csv.CsvHelper" Version="6.*" />
```

## Quick Start

<!-- no-compile -->
```csharp
// Non-generic — rows as Dictionary<string, object>
ICsvService csv = new CsvManager();
var rows = await csv.Read(csvString);

// Generic — rows mapped to a POCO
ICsvService<Product> csv = new CsvManager<Product>();
var products = await csv.Read(csvString);
```

## ICsvService / ICsvService\<T\>

<!-- no-compile -->
```csharp
// Read
Task<List<T>>    Read(string input,       CsvOptions? options = null, CancellationToken cancellationToken = default);
Task<List<T>>    Read(IBinaryFile input,  CsvOptions? options = null, CancellationToken cancellationToken = default);

// Write
Task<string>     Write(IEnumerable<T> items,     CsvOptions? options = null, CancellationToken cancellationToken = default);
Task<IMemoryFile> WriteFile(IEnumerable<T> items, CsvOptions? options = null, CancellationToken cancellationToken = default);
```

`ICsvService` is `ICsvService<IDictionary<string, object>>`.

## CsvOptions

| Property | Type | Default | Description |
|----------|------|---------|-------------|
| `Delimiter` | `string` | `","` | Column separator |
| `Culture` | `CultureInfo` | `en-US` | Number / date formatting |

### CsvHelperOptions (extends CsvOptions)

| Member | Type | Default | Description |
|--------|------|---------|-------------|
| `IgnoreBadData` | `bool` (public field) | `false` | Read a field with a stray quote instead of throwing `BadDataException`. A quote inside a field stays (`tw"o`); a field that opens with a quote and never closes it takes in the lines after it, without an error |
| `PreserveWhitespace` | `bool` (public field) | `false` | Keep leading/trailing whitespace in cell values |
| `EscapeFormulas` | `bool` (public field) | `true` | Write a text cell starting with `=`, `+`, `-`, `@`, a tab or a CR as `'=…`, so a spreadsheet shows it as text instead of running it as a formula. A cell that reads as a number in the file's culture (`-5`, `+3`), and a field of a numeric type, `bool`, a date or time type (`DateTime`, `DateTimeOffset`, `DateOnly`, `TimeOnly`, `TimeSpan`), `Guid` or an enum, nullable or not, is written as it is (any other type, a struct holding text among them, is escaped like text), so `CsvManager<T>` reads its own export back. The header row is escaped like any text cell. The `'` stays in the text when the file is read back; turn it off for a file only another program reads |

> `IgnoreBadData`, `PreserveWhitespace` and `EscapeFormulas` are only honored when the `CsvHelperOptions` instance is
> passed to the **`CsvManager` constructor**. On the per-call `options` parameter only `Delimiter`
> and `Culture` are read — the flags are silently ignored there.

<!-- no-compile -->
```csharp
// Flags must go through the constructor:
var csv = new CsvManager<Product>(new CsvHelperOptions { IgnoreBadData = true });
```

## Notes

- First row is always treated as the header.
- The non-generic `CsvManager` reads each row into a `Dictionary<string, object>`.
- For typed `CsvManager<T>`, column names must match property names (or use CsvHelper `[Name]` attributes on the POCO).
- `WriteFile` returns an `IMemoryFile` with `ContentType = "text/csv"`.
- 7.0 moves to CsvHelper 34, which replaces CsvHelper's mapping attributes (`[Name]`, `[Ignore]`, `[Format]`,
  `[Optional]`) and its exception types, and takes a delimiter of one character only. Keep code that uses them in one
  place.

## Examples

<!-- no-compile -->
```csharp
// Read from uploaded file
var csvFile = formFile.ToNamedFile().ToBinaryFile();
var rows    = await new CsvManager().Read(csvFile);

// Read typed with semicolon delimiter
var products = await new CsvManager<Product>()
    .Read(csvString, new CsvHelperOptions { Delimiter = ";" });

// Write typed
IMemoryFile file = await new CsvManager<Order>()
    .WriteFile(orders, new CsvOptions { Delimiter = "\t" });

// Write non-generic from a list of dictionaries
string csv = await new CsvManager().Write(rows);
```
