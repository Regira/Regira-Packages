# Regira Office.CSV AI Agent Instructions

---

## Module Context

Part of **Regira Office**. For routing and full module overview, see [`office.instructions.md`](./office.instructions.md).

| Namespace | Covers |
|---|---|
| `Regira.Office.Csv` | CSV reading and writing (typed + dictionary) |

Exact usings: `office.namespaces.md`.

**Related:**
- **IO.Storage** — `IBinaryFile` / `IMemoryFile` used as input/output. `get_package(id: "Regira.IO.Storage", section: "io.storage.instructions")`, or `io.storage.instructions.md` locally.

---

## Installation

```bash
dotnet add package Regira.Office.Csv.CsvHelper
```

---

## `ICsvService` / `ICsvService<T>`

<!-- no-compile -->
```csharp
// Read
Task<List<T>>     Read(string input,      CsvOptions? options = null, CancellationToken cancellationToken = default);
Task<List<T>>     Read(IBinaryFile input, CsvOptions? options = null, CancellationToken cancellationToken = default);

// Write
Task<string>      Write(IEnumerable<T> items,      CsvOptions? options = null, CancellationToken cancellationToken = default);
Task<IMemoryFile> WriteFile(IEnumerable<T> items,  CsvOptions? options = null, CancellationToken cancellationToken = default);
```

`ICsvService` is shorthand for `ICsvService<IDictionary<string, object>>`.

---

## `CsvOptions`

| Property | Type | Default | Description |
|---|---|---|---|
| `Delimiter` | `string` | `","` | Column separator |
| `Culture` | `CultureInfo` | `en-US` | Number / date formatting |

### `CsvHelperOptions` (extends `CsvOptions`)

| Property | Type | Default | Description |
|---|---|---|---|
| `IgnoreBadData` | `bool` | `false` | Read a field with a stray quote instead of throwing `BadDataException`. A quote inside a field stays (`tw"o`); a field that opens with a quote and never closes it takes in the lines after it, without an error |
| `PreserveWhitespace` | `bool` | `false` | Keep leading/trailing whitespace in cell values |
| `EscapeFormulas` | `bool` | `true` | Write a text cell starting with `=`, `+`, `-`, `@`, a tab or a CR as `'=…`, so a spreadsheet shows it as text instead of running it; a cell that reads as a number in the file's culture (`-5`), and a field of a numeric type, `bool`, a date or time type (`DateTime`, `DateTimeOffset`, `DateOnly`, `TimeOnly`, `TimeSpan`), `Guid` or an enum, nullable or not, is written as it is (any other type, a struct holding text among them, is escaped like text). The header row is escaped like any text cell. The `'` stays when the file is read back |

All three are public fields, read only from the options passed to the `CsvManager` constructor
(`new CsvManager<Product>(new CsvHelperOptions { IgnoreBadData = true })`); per-call options apply only `Delimiter` and
`Culture`. A per-call object sets both, so its default `","` replaces the constructor's delimiter.

---

## Notes

- First row is always treated as the header.
- Non-generic `CsvManager` reads each row into `Dictionary<string, object>`.
- For typed `CsvManager<T>`, column names must match property names (or use CsvHelper `[Name]` attributes on the POCO).
- A typed read throws at the first field it cannot convert (CsvHelper's `TypeConverterException`) and returns no rows. To report bad lines one by one, read with the non-generic `CsvManager`, whose values are all strings, and convert and validate each row yourself. Construct it with `IgnoreBadData = true`: without it, one stray quote fails the whole read. A field that opens with a quote and never closes it still swallows the lines after it, so compare the row count with the file when that matters.
- `WriteFile` returns `IMemoryFile` with `ContentType = "text/csv"`.
- Both managers escape formulas by default (`EscapeFormulas`, above), so an export needs no prefix of its own; `EscapeFormulas = false` writes them raw.
- **7.0 moves to CsvHelper 34**, which replaces CsvHelper's mapping attributes (`[Name]`, `[Ignore]`, `[Format]`, `[Optional]`) and its exception types, and takes a delimiter of one character only. Keep code that uses them in one place.

---

## Usage

There is no `Add…` extension: register the classes yourself. A `CsvManager` keeps nothing but the options it was
constructed with, so a singleton is safe:

```csharp
using Regira.Office.Csv.Abstractions;
using Regira.Office.Csv.CsvHelper;

services.AddSingleton<ICsvService, CsvManager>();                     // rows as dictionaries
services.AddSingleton(typeof(ICsvService<>), typeof(CsvManager<>));   // typed rows: ICsvService<Product>
```

<!-- no-compile -->
```csharp
// Non-generic — rows as Dictionary<string, object>
ICsvService csv = new CsvManager();
var rows = await csv.Read(csvString);

// Generic — rows mapped to a POCO
ICsvService<Product> csv = new CsvManager<Product>();
var products = await csv.Read(csvString);

// Read from uploaded file
var csvFile  = formFile.ToNamedFile().ToBinaryFile();
var rows     = await new CsvManager().Read(csvFile);

// Read typed with semicolon delimiter
var products = await new CsvManager<Product>()
    .Read(csvString, new CsvHelperOptions { Delimiter = ";" });

// Write typed
IMemoryFile file = await new CsvManager<Order>()
    .WriteFile(orders, new CsvOptions { Delimiter = "\t" });

// ⚠️ Read the result with GetBytes() (Regira.IO.Extensions), never .Bytes — see office.instructions → Reading a result
byte[] bytes = file.GetBytes()!;

// Write non-generic from a list of dictionaries
string csv = await new CsvManager().Write(rows);
```

---
