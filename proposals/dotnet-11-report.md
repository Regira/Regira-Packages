# .NET 11 upgrade — verification report

As of 2026-12-02, on branch `net11`, after commits `f3b1573` ("make it build") and `5ad9373` ("Packages upgrade").
It covers what was checked, what was fixed or upgraded, what was deliberately left alone, and what is still open.
The plan this follows is [dotnet-11.md](dotnet-11.md).

## Result

- The solution builds on `net8.0`, `net10.0` and `net11.0`, with 0 errors.
- All tests pass except `DAL.MongoDB.Testing`, whose 14 failures are environmental (see *Tests*).
- GuideVerifier compiles every guide snippet: 20 groups, 340 snippets.
- Every package is at **6.7.0**, and `CHANGELOG.md` → *Unreleased* has one bullet per change.

## Fixed

| Problem | Fix |
|---|---|
| `net8.0` did not build: CS0411 in `PDF.Spire` (`PrinterManager`) and `Printing.GDI` (`PrintService`). `System.Drawing.Common` 11 ships no `net8.0` asset, so `net8.0` fell back to its `netstandard2.0` build. The same fallback warned every `net8.0` consumer that the package does not support `net8.0`. | New `$(DotNetPackagesVersion)` in `Directory.Build.props`: 11.0.0 on `net11.0`, 10.0.15 everywhere else. 22 projects reference `Microsoft.Extensions.*` and `System.*` through it. This departs from the proposal, which kept 10.0.15 on every target: 11.x on `net11.0` keeps those packages in step with EF Core 11 and ASP.NET Core 11, which require them. |
| `Microsoft.Data.SqlClient` 8 has no `net8.0` asset, and on `net10.0`/`net11.0` it moves the SqlClient under EF Core's SQL Server provider (built on 6.x for EF Core 10, 7.x for EF Core 11) to a major neither was built on, which the final review flagged against the reasoning that kept Npgsql on 10.x. On `net10.0`, 7.x is already a major above EF Core 10's 6.x, as it was before this upgrade. | 7.1.2 on every target, with `System.Security.Cryptography.Pkcs` pinned to the target's patched line. |
| Syncfusion 35.2.15 depends on `System.Security.Cryptography.Xml` 11, and through it `.Pkcs` and `System.Formats.Asn1` 11, on every target. `net8.0` gets no asset from those, and the final review reproduced NU1605 in a `net10.0` app that pins `System.Security.Cryptography.Pkcs` 10.0.15, as `entities.setup.md` shows. | `net11.0` alone takes 35.2.15; `net8.0` and `net10.0` stay on 35.1.46. |
| Npgsql 11 on `net10.0` would run the EF Core 10 provider on a major it was not built against. | Npgsql 10.0.4 on `net8.0`/`net10.0`, 11.0.0 on `net11.0`. |
| `Web.Swagger` on `net10.0` failed with CS0200: Swashbuckle 11 needs `Microsoft.OpenApi` 3.x, but `Microsoft.AspNetCore.OpenApi` 10 accepts only `[2.13.0, 3.0.0)`. | Swashbuckle 10.3.1 with `Microsoft.OpenApi` 2.13.1 on `net10.0`; 11.0.1 on `net11.0`. |
| `PDF.PockyBum522` had no .NET 11 target. | `net11.0-windows` added. |
| SkiaSharp 4.158's CS0618 obsolete warnings in `Drawing.SkiaSharp`: seven `DrawBitmap` calls without sampling options and one `DrawText` without alignment. | The calls pass `SKSamplingOptions.Default` and `SKTextAlign.Left`. A scratch comparison showed these draw the same pixels as the old overloads, rotated, scaled and cropped; every other sampling option differs. `Drawing.SkiaSharp` builds with 0 warnings, and `Drawing.Testing` passes (158). |
| NU1510 warnings on the `System.Text.RegularExpressions` 4.3.1 security pin in `Excel.EPPlus` and `Web.HTML.RazorLight`. | `NoWarn="NU1510"` on that reference, with the reason. The pin still matters for consumers on an SDK that does not prune. |
| GuideVerifier's `security` group failed with NU1605. Its generated project targeted `net11.0` while the group pins `Microsoft.AspNetCore.OpenApi` 10.0.15. | The snippet project targets `net10.0`, the framework the guides teach; the tool itself stays on `net11.0`. |

## Major upgrades that needed code

### CsvHelper 33.1.0 → 34.1.0 (`Regira.Office.Csv.CsvHelper`)

CsvHelper 34 is a rewrite: source-generated mappers, `CsvReaderOptions`/`CsvWriterOptions`, and no `CsvConfiguration`, `ClassMap` or reflection mapping. Its licence is unchanged (MS-PL or Apache-2.0).

- **`CsvManager<T>`**: a type with a generated mapper (`[CsvRecord] partial`) uses it.
  - Any other class falls back to a new internal `ReflectionRecordMapper<T>`. It maps public simple-typed properties and honours `[CsvColumn]` (name, alternate names, `Optional`), `[CsvIgnore]` and `[CsvFormat]`.
  - Parsing follows the culture; booleans accept true/1/yes/y.
  - Header matching is exact first, then case-insensitive with whitespace trimmed.
- **Dictionaries and `dynamic`**: these rows go through the new reader and writer APIs directly. `System.Interactive.Async` is no longer needed.
- **Breaking changes for consumers** (marked ⚠️ in the CHANGELOG):
  - `[Name]`/`[Ignore]`/`[Format]`/`[Optional]` → `[CsvColumn]`/`[CsvIgnore]`/`[CsvFormat]`.
  - A type without a parameterless constructor, such as a positional record, needs `[CsvRecord] partial`.
  - Exceptions are now `KeyNotFoundException` (missing column) and `CsvFormatException` (bad value or bad row).
  - The delimiter must be a single character.
  - The protected `GetConfiguration` is replaced by `GetReaderOptions`/`GetWriterOptions`.
- **Gotcha**: the generator is an analyzer and does not flow through a package reference. A consumer must reference CsvHelper directly to get generated mappers. The guides say so, and `ai/learnings.md` has the detection pitfall.
- **Tests**: 11 new tests in `tests/Office.Csv.Testing/CsvMappingTests.cs`. They cover the generated round trip, the plain-class attributes, alternate and optional columns, both exception types, nl-BE with `;`, bad data, whitespace, and typed dictionaries.
- **Docs**: `office.csv.instructions.md`, `office.csv.examples.md` and `docs/csv/README.md` (a new *Typed rows* section).

### FFMpegCore 5.5.0 → 6.0.0 (`Regira.Media.FFMpeg`)

- `FrameRate` → `RealFrameRate` (ffprobe's `r_frame_rate`).
- `WithFramerate` → `WithFrameRate`.
- `Width`/`Height` are now `int?`. A new `VideoManager.GetDimensions` throws `InvalidOperationException` when a dimension is missing.

## Other upgrades

- **Already done in `5ad9373`** and checked here:
  - Majors: MiniExcel 2.0.1, MailKit 5.0.0, MySqlConnector 3.0.0.
  - Minors and patches: QRCoder, MongoDB.Driver, Dapper, SkiaSharp, libphonenumber, Azure.Storage.Blobs, SSH.NET, OpenCvSharp, PuppeteerSharp, SelectPdf, Quartz, GeoIP2, EF Core / JwtBearer / OpenIdConnect 11.0.0 on `net11.0`.
- **Added in this pass**: BCrypt.Net-Next 4.2.1, Microsoft.Playwright 1.65.2, and `Microsoft.OpenApi` 2.13.1 on `net10.0` (`Security.Authentication.Web`, `Web.Swagger`).

## Deliberately not upgraded

| Package | Stays on | Why |
|---|---|---|
| AutoMapper | `[14.0.0, 17.0.0)` | 15+ is RPL / commercial. The NU1903 advisory is accepted and documented in the csproj. |
| EPPlus | 4.5.3.3 | 5+ is commercial. |
| NPOI | 2.7.2 | 2.8+ comes with a maintenance-fee EULA. |
| SixLabors.ImageSharp | 3.1.12 | 3.2+ and 4 require a licence key. |
| `Microsoft.OpenApi` 3.x on `net10.0` | 2.13.1 | `Microsoft.AspNetCore.OpenApi` 10 caps it below 3.0. |
| FreeSpire.Doc | 14.4.0 | 14.11 breaks the API (`ChildObjects`, ambiguous overloads, CS1061/CS0121). Upgrading needs a `Word.Spire` port. |
| FreeSpire.PDF | 8.6.0 | 12.x clashes with SkiaSharp 3, and the free-edition page caps would need to be measured again. |

## EF Core 11 reactor tests (proposal step 3)

`tests/Entities.Testing/ComplexReactorTests.cs` covers an optional complex property, a complex property mapped to JSON and a JSON complex collection on `net10.0` and `net11.0`, plus complex properties on a TPT hierarchy on `net11.0`. Each shape is tested with single and batch reactors, through tracked and detached updates and deletes.

The tests found a bug in `Regira.Entities.EFcore`; the first two parts were already present on `net10.0`:

- **Complex collections:** `GetDatabaseValues()` returns `null` for a complex collection, so `Original`, and `Entity` on an update, had no items. A new `StoredCollectionReader` reads them in one keyed query per entity type. The final review found that its first version wrote the keys into the query as constants, so EF compiled a new query on every save; the keys are now parameters, and a composite key's batch is padded to a power of two, so a few query shapes serve every save. Tests count EF's query compilations (`CoreEventId.QueryCompilationStarting`) for a single and a composite key; both counted 2 against the first version and count 0 now.
- **JSON complex properties:** `PropertyValues.ToObject()` leaves the members empty. `ComplexSnapshot` writes them onto the snapshot.
- **Optional complex properties (`net11.0` only):** one set from `null` stayed `null` in `Entity`. A written optional complex property, or a written collection, is now taken whole from the current values and reported by its own name in `ChangedProperties`.

The TPT test with a table-split complex property confirms that 10 detached updates read their stored rows in one query across both tables. The Entities, DI, Web, Mediator, Mapster and Providers suites pass (the Providers suite's Docker tests skipped); `Entities.Testing` passes on all three targets.

## C# 15 internal pilot (proposal step 6)

`TemplateBlocks.Node` in `Common.Office` is a `private closed class`, and `Place` dispatches over it with a switch expression that has no discard arm. Turning `closed` back into `abstract` makes the same switch warn CS8509 (not exhaustive), so the compiler really does use the closed set of node types. `net8.0` and `net10.0` build through an internal `IsClosedTypeAttribute` polyfill (`src/Common.Office/Polyfills`). This is the first `net8.0` build of a C# 15 feature that needs a framework type, which the spike never tried. The whole solution builds with no CS0436 from the assemblies `Common.Office` grants `InternalsVisibleTo`, and `Office.Word.testing` passes (605 passed, 26 skipped; `net11.0` only).

`closed` was chosen over `union Node(Child, Block)`: it keeps the classes as they are, and it needs one polyfilled type instead of three. No union and no other C# 15 feature reaches a public API, as the proposal decided.

## `ZipArchive` CRC test (proposal step 5)

`tests/IO.Testing/Compression/ZipCrcTests.cs` damages one byte of an uncompressed entry. On `net11.0`, `ZipUtility.Unzip`, `ExtractFiles` and `ZipFileService.GetBytes` all throw `InvalidDataException`. The `#else` branch, which expects the damaged bytes back, passed in a one-off `net10.0` run; `IO.Testing` itself targets `net11.0` only. The IO guide and README describe the per-target behaviour.

## Final review

A separate review session checked the whole PR. Its two blocking findings and eight further points are all addressed:

| Finding | Resolution |
|---|---|
| B1: `Word.Syncfusion` 35.2.15 on `net10.0` pulled `System.Security.Cryptography.*` 11 into .NET 10 apps (NU1605 beside a Pkcs 10.x pin) | `net11.0` alone takes 35.2.15 (see *Fixed*) |
| B2: `StoredCollectionReader` compiled a new EF query on every save | Keys as parameters (see *EF Core 11 reactor tests*) |
| `entities.setup.md`'s Pkcs row was stale: MailKit 5 brings no Pkcs | Rewritten: EF Core SqlServer 10.0.15 and 11.x bring Pkcs 10.0.13 themselves, so a pin is needed only on 10.0.14 and earlier; beside `Regira.DAL.SqlServer` add none |
| SqlClient 8 moved the SqlClient under EF Core's SQL Server provider to a major it was not built on | `DAL.SqlServer` stays on SqlClient 7.1.2 on every target (see *Fixed*) |
| `Entity` and `Original` shared a complex collection's list | Each snapshot copies every complex collection, items included, and takes each member's value-comparer snapshot, which copies a primitive collection, so neither shares a list with the other or with the tracked entity |
| A collection inside a JSON complex property, and a struct mapped to JSON, arrived incomplete | `StoredCollectionReader` reads collections inside complex properties of a class type, and the snapshot fills a struct as a boxed copy and writes it back. Five new tests cover the shapes and the copies |
| The CSV guide said a missing column throws before the first row, but a header-only file returned `[]` | The header is now checked without rows too; tests pin it |
| A short CSV row and a nested class property changed behaviour without a ⚠️ | ⚠️ notes in the CHANGELOG and both CSV guides, with tests for each |
| No `global.json` asked for the .NET 11 SDK | `global.json` asks for 11.0.100 (latest feature band), and `CONTRIBUTING.md` says why |
| The collection reader ran on SQLite only | `ProviderReactorTests` reads stored complex collections, nested ones and a composite key on SQLite, PostgreSQL (Npgsql 11) and SQL Server, in Testcontainers |

## Still open

- **Before publishing (proposal step 9):** check `MySql.EntityFrameworkCore` and Pomelo again for an 11.x release, and update the provider row in `entities.setup.md` if one is out.

## Tests

| Suite | Result |
|---|---|
| All suites except those below | Pass |
| `Entities.Testing`, `Web.Security.Testing` | Pass on `net8.0`, `net10.0` and `net11.0` |
| `Office.Csv.Testing` | Pass, including the 15 new mapping tests |
| `Entities.Providers.Testing` | Pass on SQLite, PostgreSQL and SQL Server (Docker), 48 tests |
| `DAL.MongoDB.Testing` | 14 failures, all environmental: no MongoDB on `localhost:27017` |
| `Media.Testing` | Pass, 19 of 19, with ffmpeg 9.0.2 (Gyan essentials build) on PATH. The 5 end-to-end tests compress and snapshot a real video; the compress tests read the result back through `GetInfo`, so `RealFrameRate` (30 fps) and the nullable `Width`/`Height` (160×120) ran against real ffprobe output. Without ffmpeg on PATH, these 5 skip. |
| Docker, API-key and service tests | Skipped as usual |
| GuideVerifier | 20 groups, 340 snippets, all compile |

## Housekeeping

- `5ad9373` moved `Entities.Mediator.Testing` from MediatR 14.3.0 to 15.0.0. MediatR has been commercially licensed since 13, so the licence position is the same as before, and only a test project is affected. The `Regira.Entities.Mediator` package itself references no MediatR.
- The csproj edits in `5ad9373` include whitespace and BOM changes (tabs and spaces mixed in some `ItemGroup`s). This is harmless, but the diff is noisier than it needs to be.
- The proposal's *Status* line still reads "proposal, not scheduled".
