# Regira Office.Csv

Regira Office.Csv provides async CSV read and write via CsvHelper, with both generic (typed) and non-generic (dictionary) modes.

## Projects

| Project | Package | Backend |
|---------|---------|---------|
| `Common.Office` | *(transitive)* | Shared abstractions |
| `Csv.CsvHelper` | `Regira.Office.Csv.CsvHelper` | CsvHelper 34 |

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
| `IgnoreBadData` | `bool` (public field) | `false` | Read a field with a stray quote as well as it can instead of throwing `CsvFormatException` |
| `PreserveWhitespace` | `bool` (public field) | `false` | Keep leading/trailing whitespace in cell values |

> `IgnoreBadData` and `PreserveWhitespace` are only honored when the `CsvHelperOptions` instance is
> passed to the **`CsvManager` constructor**. On the per-call `options` parameter only `Delimiter`
> and `Culture` are read — the two flags are silently ignored there.

<!-- no-compile -->
```csharp
// Flags must go through the constructor:
var csv = new CsvManager<Product>(new CsvHelperOptions { IgnoreBadData = true });
```

## Notes

- First row is always treated as the header.
- `Delimiter` is one character; a longer one throws `NotSupportedException`.
- The non-generic `CsvManager` reads each row into a `Dictionary<string, object>` of strings; `CsvManager<dynamic>` reads each row as an `ExpandoObject`.
- A field with a stray quote throws `CsvFormatException` unless `IgnoreBadData` is set.
- `WriteFile` returns an `IMemoryFile` with `ContentType = "text/csv"`.

## Typed rows

`CsvManager<T>` maps `T` in one of two ways.

**A class with a parameterless constructor** is mapped by its public properties of a simple type: string, numbers,
`bool`, enums, dates and times, `Guid`, `Uri`, and their nullables. A header matches a property's name exactly, else
ignoring case and surrounding whitespace. Values are read and written with `Culture`, a date in the culture's general
pattern unless the property says otherwise. CsvHelper's attributes (`using CsvHelper;`) adjust the mapping:

| Attribute | Effect |
|-----------|--------|
| `[CsvColumn("Name", ["Other name"])]` | The column's name; the other names are tried when reading |
| `[CsvColumn(Optional = true)]` | The column may be missing; the property keeps its default |
| `[CsvIgnore]` | The property is neither read nor written |
| `[CsvFormat("yyyy-MM-dd")]` | The format a value is written in and read with |

**A `[CsvRecord] partial` type** is mapped by the code CsvHelper's source generator writes, with all of CsvHelper's
attributes and its own formatting (dates in ISO 8601). The generator runs only in a project that references the
`CsvHelper` package directly; through `Regira.Office.Csv.CsvHelper` alone, the type is mapped as a plain class.

A typed read throws when the header lacks a required column (`KeyNotFoundException`, naming every missing column), a
header without rows included, and at the first field it cannot convert (`CsvHelper.CsvFormatException`, with `Member`
and `FieldIndex`), and returns no rows. A short row reads its missing fields as empty: `""` for a string, `null` for a
nullable, and a required value throws `CsvFormatException`. A property of a class type is no column: it is neither read
nor written.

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
