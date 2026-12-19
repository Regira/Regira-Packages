# Regira Office.Word AI Agent Instructions
<!-- {% raw %} -->

---

## Module Context

Part of **Regira Office**. For routing and full module overview, see [`office.instructions.md`](./office.instructions.md).

| Namespace | Covers |
|---|---|
| `Regira.Office.Word` | Word document creation, conversion, merge, and extraction |

Exact usings: `office.namespaces.md`.

**Related:**
- **Media / Drawing** — `IImageFile` returned by `ToImages()`. `get_package(id: "Regira.Media", section: "media.instructions")`, or `media.instructions.md` locally.
- **IO.Storage** — `IMemoryFile` used for document input/output. `get_package(id: "Regira.IO.Storage", section: "io.storage.instructions")`, or `io.storage.instructions.md` locally.

---

## Installation

```bash
# Full-featured: create, convert, merge, extract (recommended)
dotnet add package Regira.Office.Word.Spire

# Full-featured, commercial licence
dotnet add package Regira.Office.Word.Syncfusion

# Full-featured, loads ODT and writes EPUB, commercial licence
dotnet add package Regira.Office.Word.Aspose

# Lightweight: create and extract, no vendor licence
dotnet add package Regira.Office.Word.Mini

# PDF conversion and page images through a Gotenberg server, no vendor licence
dotnet add package Regira.Office.Word.Gotenberg
```

---

## Backend Comparison

| Package | Backend | Create | Convert | Merge | Extract | Licence / limits |
|---|---|---|---|---|---|---|
| `Word.Spire` | FreeSpire.Doc, or Spire.Doc | ✓ | ✓ | ✓ | ✓ | Free edition: 500 paragraphs or 25 tables per document; PDF output stops after 3 pages. The commercial Spire.Doc has no caps (licence key) |
| `Word.Syncfusion` | Syncfusion DocIO | ✓ | ✓ except EPub | ✓ | ✓ | Commercial licence key required; no size cap |
| `Word.Aspose` | Aspose.Words | ✓ | ✓ | ✓ | ✓ | Commercial licence required; unlicensed output is watermarked and truncated |
| `Word.Mini` | MiniWord | partial | — | — | text, images | Apache-2.0, no key, no size cap |
| `Word.Gotenberg` | Gotenberg server (LibreOffice) | — | PDF only | — | page images | MIT; needs a running Gotenberg server |

**Recommendation:** Use **Word.Spire** by default — the widest format coverage, and no vendor key. When documents exceed the FreeSpire caps — a PDF longer than three pages among them — run **Word.Spire on the commercial Spire.Doc** if a Spire.Doc licence is in place (see *Commercial Spire.Doc*), or use **Word.Syncfusion** if a Syncfusion licence is. Use **Word.Aspose** when an Aspose licence is in place, or when ODT templates must load and EPUB must be written — it is the only backend that does both. Use **Word.Mini** when conversion and merging are not needed, and pair it with **Word.Gotenberg** for PDF output and page images without a vendor licence — as long as the templates need only what Word.Mini renders (see its limits). For PDF output in-process, without a server, hand Word.Mini's `.docx` to `Regira.Office.PDF.MiniPdf` (`IDocumentToPdfService`, see `office.pdf.instructions.md`), whose own layout engine is less faithful to Word than LibreOffice.

> **FreeSpire.Doc limits:** Up to 500 paragraphs or 25 tables per document, and at most three pages of PDF. A document past either cap throws `SpireDocFreeException` when it is read or written — a template whose loop writes a table per row (see *Loop Blocks*) fails from its 26th row. `Convert` to `FileFormat.Pdf` of a longer document writes its first three pages and then a notice page — *"Spire Doc. Free version converting word documents to PDF files, you can only get the first 3 page of PDF file."* — in place of the rest, and raises no error, so check the page count if a document can run longer. `ToImages` and the other `Convert` formats (HTML, RTF, ODT, EPUB) carry every page. For longer PDFs run Word.Spire on the commercial Spire.Doc (below), use Word.Syncfusion or Word.Aspose (licensed), or Word.Gotenberg (no vendor licence).

> **Commercial Spire.Doc:** Word.Spire runs unchanged on the commercial `Spire.Doc` package, which has none of the caps above. Both packages ship the same assembly (`Spire.Doc`, same signing key), so the application chooses which one loads: reference `Spire.Doc`, and keep out the `FreeSpire.Doc` that Word.Spire depends on by referencing it directly with `ExcludeAssets="all"` — `<PackageReference Include="FreeSpire.Doc" Version="…" ExcludeAssets="all" />`, at the version listed in Word.Spire's dependencies on nuget.org (14.4.0 for Word.Spire 6.5). Call `Spire.Doc.License.LicenseProvider.SetLicenseKey(key)` once at startup; without a key every page carries *"Evaluation Warning: The document was created with Spire.Doc for .NET."* Three rules: `Spire.Doc` must be at least that `FreeSpire.Doc` version, or the first call throws `FileNotFoundException` for `Spire.Doc, Version=…`; without the `ExcludeAssets` line the build silently keeps whichever `Spire.Doc.dll` has the higher version, so an older `Spire.Doc` leaves the application on the free edition; and an `ExcludeAssets` version below Word.Spire's dependency fails restore with `NU1605`.

> **Word.Syncfusion limits:** ODT templates cannot be **loaded** (saving to ODT works), and EPUB export is unavailable on .NET Core. `Convert` throws `NotSupportedException` for both, and for `Png`/`Jpeg` (use `ToImages`). Without a valid licence key DocIO prepends *"Created with a trial version of Syncfusion Word library or registered the wrong key in your application"* to every document it produces — including conversions and rendered pages. It is ordinary body text, so a containment check on your own content still passes; assert the banner is **absent** if you need to know the key works. Document SDK is priced per developer per year with a minimum team size ([syncfusion.com/sales/products](https://www.syncfusion.com/sales/products)); their Community Licence page names Document Solution SDKs among the products it covers, but the Document Solutions pages do not corroborate that and mention only a 30-day evaluation — confirm eligibility with Syncfusion before relying on a free tier. PDF conversion and `ToImages` render through SkiaSharp 4.150.1 and HarfBuzzSharp 14.2.1.1; on Linux, add `SkiaSharp.NativeAssets.Linux` and `HarfBuzzSharp.NativeAssets.Linux` at the versions of `SkiaSharp` and `HarfBuzzSharp` the application resolves (those two, unless another package raises them).

> **Word.Mini limits:** `Create` renders `GlobalParameters`, `CollectionParameters` and `Images`, with MiniWord's template syntax rather than the other backends': every value fills a `{{tag}}` — a collection fills a table row whose cells hold `{{Items.Name}}` tags (the row repeats per item, and `{{ row_number }}` is not provided), and an image replaces a `{{logo}}` tag, not a picture named by its Alt Text. A template written for Word.Spire therefore renders its global parameters identically and its collection tables and images not at all. Spaces inside the braces are ignored, and a tag Word split over several runs still matches. A tag-like text typed in the template itself (`<b>`) is split onto lines of its own; values are written as given. MiniWord builds a regular expression from every key, so a key it would read as a pattern throws `ArgumentException` naming it: no key — a global key, an image name, a collection's key or its fields, a loop's too — may hold any of `. \ ^ $ | ? * + ( ) [ ] { }` (`{{ Total EUR }}` and `{{ Order Lines.Unit Price }}` work, `{{ Total (EUR) }}` does not). Conditional blocks and loops (`{{#if Key}}`, `{{#each Key}}`, see *Conditional Blocks* and *Loop Blocks*) work as on the other backends, `{{ row_number }}` included, because Word.Mini resolves them before MiniWord renders; use them rather than MiniWord's own `@if` paragraphs, which compare `true`/`false` as text (`@if Flag == true` never holds), throw on a bare `@if Flag`, and read only keys of letters, digits and `_`. It throws `NotSupportedException` for `DocumentParameters`, `Headers`, `Footers` and any non-default `InputOptions` — MiniWord has no API for them. A key may appear in only one of `GlobalParameters`, `Images` and `CollectionParameters`: they share one `{{tag}}` namespace, and a duplicate throws `ArgumentException`. `GetText` and `GetImages` run against the rendered document, and `ToImages` is unavailable (no layout engine).

> **Word.Aspose limits:** ODT templates load and EPUB is written; `Convert` writes every document format and throws `NotSupportedException` only for `Png`/`Jpeg` (use `ToImages`). Without a licence Aspose.Words runs in evaluation mode: every document gets *"Created with an evaluation copy of Aspose.Words…"* at the top and *"Evaluation Only. Created with Aspose.Words…"* in place of its own headers and footers, and documents beyond a few hundred paragraphs are cut short. So constructing `WordService` throws when no licence is configured anywhere — a configuration key that resolves to nothing fails the first time the service is built — unless `AsposeWordConfig.AllowEvaluation` accepts evaluation output, or the process already holds a licence. Both banners are ordinary text, so a containment check on your own content still passes — assert they are **absent**, and check the last paragraph of a long document survives, if you need to know the licence works. Aspose sells developer, site and metered licences, which differ in the number of developers and locations and in whether public-facing web apps and SaaS are covered ([purchase.aspose.com/pricing/words/net](https://purchase.aspose.com/pricing/words/net/)); a free 30-day temporary licence is available on request. On Linux, add `SkiaSharp.NativeAssets.Linux` at the version of `SkiaSharp` the application resolves (3.119 or later) and install `libfontconfig1` and `libharfbuzz-icu0`.

> **Word.Gotenberg limits:** Implements `IWordConverter` and `IWordToImagesService` only — Gotenberg has no document model. `Convert` produces PDF only; every other `FileFormat` throws `NotSupportedException`. It reads Word (`.doc`, `.dot`, `.docx`, `.dotx`, `.docm`, `.dotm`), OpenDocument (`.odt`, `.ott`), `.rtf`, `.txt`, `.html`/`.htm` and `.epub` sources. The format comes from the template's file name when it is an `INamedFile` with one of these extensions, otherwise from its content (OLE, ODF and EPUB packages, OOXML, RTF, HTML), so `bytes.ToMemoryFile()` is enough for all but `.txt`; a template the `IWordCreator` renders is always sent as `.docx`. `ConversionOptions.Settings` needs an OOXML source (`.docx`, `.dotx`, `.docm`, `.dotm`), because the page size, orientation and margins are written into the document before upload; any `PageSize` is honoured. An input carrying template substitutions needs an `IWordCreator` that renders it first, and throws `NotSupportedException` without one — and so does an OOXML template holding a conditional block or a loop, even without parameters, because a key the input does not give is false and gives no rows: `Word.Mini.WordService` covers `GlobalParameters`, `CollectionParameters` and `Images` (in its own template syntax), while `Headers`, `Footers`, `DocumentParameters` and non-default `InputOptions` need a creator with a document model — Word.Spire, Word.Syncfusion or Word.Aspose — because Word.Mini refuses them. An OOXML source converted without parameters is scanned for such a block in-process; one whose parts hold more than 32 MiB together, uncompressed and images included, or that has more than 1,000 parts, is not opened, and is uploaded as it is, its blocks unresolved — and so is one the scan cannot read. `ToImages` needs an `IPdfToImageService` such as `Regira.Office.PDF.PdfPig`, which rasterises the PDF. **LibreOffice lays documents out differently from Word:** a font missing from the Gotenberg image is substituted, which moves line and page breaks, so page images and page counts can differ from Word's — install the fonts your documents use in the image. The server enforces its own time limit (`--api-timeout`, 30 seconds by default; raise it with `gotenberg --api-timeout=120s`) and answers 503 when a conversion exceeds it.

> **Through the Office API (`Regira.Office.Clients`):** `WordClient` implements `IWordCreator`, `IWordConverter`, `IWordMerger` and `IWordTextExtractor` against a Regira Office API. `Create` sends the whole `WordTemplateInput` — parameters, nested documents, headers, footers, `Options`, and each image with its `Size` and `HorizontalAlignment`. `Convert` creates the document, then sends `OutputFormat`, `Settings.PageSize`, `AutoScaleTables` and `AutoScalePictures`. The API's conversion takes no orientation or margins: it lays every section out in portrait on that page size — A4 when `Settings` is null — and keeps the document's margins, so a landscape document comes back in portrait; `Settings` asking for `Landscape` or for `Margins` throws `NotSupportedException`. `Jpeg` and `Png` come back as one ZIP of page images. `Merge` creates each input on its own and merges the finished documents without their options, so `InheritFont` on a merge input has no document to inherit from, and `EnforceEvenAmountOfPages` on one of several inputs throws `NotSupportedException` — the API starts that input and the next one on a new page, where an in-process merge starts both on an odd page, and the padding page is lost. Where orientation, margins, font inheritance or page padding across merged documents matter, use an in-process backend — or Word.Gotenberg for PDF, beside `AddOfficeClients` (see *Registration*).

---

## Interfaces

### `IWordCreator`

<!-- no-compile -->
```csharp
Task<IMemoryFile> Create(WordTemplateInput input, CancellationToken cancellationToken = default);
```

### `IWordConverter`

<!-- no-compile -->
```csharp
Task<IMemoryFile> Convert(WordTemplateInput input, FileFormat format, CancellationToken cancellationToken = default);
Task<IMemoryFile> Convert(WordTemplateInput input, ConversionOptions options, CancellationToken cancellationToken = default);
```

The returned file's `ContentType` names the format produced — `application/pdf` for `FileFormat.Pdf`, `text/html` for `Html` — so a web action can serve it with that type.

### `IWordMerger`

<!-- no-compile -->
```csharp
Task<IMemoryFile> Merge(IEnumerable<WordTemplateInput> inputs, CancellationToken cancellationToken = default);
```

Each input is created, then joined to the previous one: it starts on a new page, and keeps its own section breaks. An input with `EnforceEvenAmountOfPages` starts on an odd page, and so does the one after it. A backend's `DocumentBuilder` joins the inputs it `Load`s the same way. To run one document on inside another, without a page break, insert it as a nested document (`DocumentParameters`).

### `IWordTextExtractor` / `IWordImageExtractor` / `IWordToImagesService`

<!-- no-compile -->
```csharp
Task<string>                    GetText(WordTemplateInput input, CancellationToken cancellationToken = default);
Task<IEnumerable<WordImage>>    GetImages(WordTemplateInput input, CancellationToken cancellationToken = default);
Task<IEnumerable<IImageFile>>   ToImages(WordTemplateInput input, CancellationToken cancellationToken = default);    // one image per page
```

### `IWordService`

Composite of all the above. `Word.Spire.WordService`, `Word.Syncfusion.WordService` and `Word.Aspose.WordService` implement this; `Word.Mini.WordService` implements `IWordCreator`, `IWordTextExtractor` and `IWordImageExtractor` only, and `Word.Gotenberg.WordService` implements `IWordConverter` and `IWordToImagesService` only — resolve the narrowest interface you need. `IWordManager` is an obsolete alias (`[Obsolete]`, inherits `IWordService`) — resolve `IWordService`.

---

## Models

### `WordTemplateInput`

| Property | Type | Description |
|---|---|---|
| `Template` | `IMemoryFile` | Source `.docx` template. No Word at hand? Build one in code with the Open XML SDK: `office.word.examples` → *No Word at hand* |
| `GlobalParameters` | `IDictionary<string, object>?` | Simple `{{Key}}` replacements; also decide `{{#if Key}}` conditional blocks |
| `CollectionParameters` | `IDictionary<string, ICollection<IDictionary<string, object>>>?` | Rows — the key is the Alt Text title of the table they fill (see *Collection Tables*) or the key a `{{#each Key}}` loop runs over (see *Loop Blocks*); `{{#if Key}}` holds when it has rows |
| `Images` | `ICollection<WordImage>?` | Image replacements (matched by name) |
| `DocumentParameters` | `IDictionary<string, WordTemplateInput>?` | Nested documents, each inserted in place of a `<{ key }>` placeholder paragraph |
| `Headers` | `ICollection<WordHeaderFooterInput>?` | Page headers |
| `Footers` | `ICollection<WordHeaderFooterInput>?` | Page footers |
| `Options` | `InputOptions?` | Processing behaviour flags |

### `InputOptions`

| Property | Type | Default | Description |
|---|---|---|---|
| `InheritFont` | `bool` | `false` | Apply template's Normal style font to inserted content |
| `HorizontalAlignment` | `HorizontalAlignment?` | `null` | Force text alignment |
| `RemoveEmptyParagraphs` | `bool` | `false` | Strip blank paragraphs after substitution |
| `EnforceEvenAmountOfPages` | `bool` | `false` | Insert page break if page count is odd, counted in the font `InheritFont` gives; merged, the input starts on an odd page and so does the next one |

### `ConversionOptions`

| Property | Type | Default | Description |
|---|---|---|---|
| `OutputFormat` | `FileFormat` | `Docx` | Target format |
| `AutoScaleTables` | `bool` | `true` | Resize tables to fit new page width |
| `AutoScalePictures` | `bool` | `true` | Scale pictures by as much as the text width changes, keeping their proportions, up to Word's 22-inch shape limit; a picture already past it is brought to it. A picture inside a text box keeps its size |
| `Settings` | `DocumentSettings?` | `null` | Override page size / orientation / margins — of **every** section: a document mixing portrait and landscape sections comes out in one orientation |

### `DocumentSettings`

| Property | Type | Default | Description |
|---|---|---|---|
| `PageSize` | `PageSize` | `A4` | Paper format; A0, A1 and A2 pass Word's 22-inch page limit, so a PDF or page images take them but Word misreads a `.docx` written at them |
| `PageOrientation` | `PageOrientation` | `Portrait` | Orientation |
| `Margins` | `Margins?` | `null` | Override margins (in points) |

### `FileFormat`

```
Docx  Doc  Dotx  Dot  Docm  Dotm  Pdf  Html  Rtf  Odt  EPub  Jpeg  Png
```

### `WordImage`

| Property | Type | Description |
|---|---|---|
| `Name` | `string` | Matches image placeholder name in the template |
| `File` | `IMemoryFile?` | Image bytes |
| `Size` | `ImageSize?` | Picture size: Word.Mini gives the picture it inserts this size (400 × 400 without one); Word.Spire, Word.Syncfusion and Word.Aspose keep the size of the template picture they replace |
| `HorizontalAlignment` | `HorizontalAlignment?` | Picture alignment; a replaced template picture keeps its own |

### `WordHeaderFooterInput`

| Property | Type | Description |
|---|---|---|
| `Template` | `WordTemplateInput` | The header/footer's own template input: its parameters fill it, and its blocks read them, not the main input's |
| `Type` | `HeaderFooterType` | `Default`, `FirstPage`, `Even`, `Odd` — `FirstPage` and `Even` give those pages stories of their own, headers and footers alike: the `Default` story then serves the other pages, and a story given no `FirstPage`/`Even` version repeats its default on those pages |

---

## Usage

<!-- no-compile -->
```csharp
IWordService word = new Regira.Office.Word.Spire.WordService();

// Create from template
IMemoryFile doc = await word.Create(new WordTemplateInput
{
    Template         = templateBytes.ToMemoryFile(),
    GlobalParameters = new Dictionary<string, object>
    {
        ["CustomerName"] = "Alice",
        ["InvoiceDate"]  = DateTime.Today.ToString("d")
    }
});

// Convert to PDF
IMemoryFile pdf = await word.Convert(new WordTemplateInput { Template = doc }, FileFormat.Pdf);

// Extract text
string text = await word.GetText(new WordTemplateInput { Template = doc });
```

### Collection Tables (Word.Spire, Word.Syncfusion and Word.Aspose)

A `CollectionParameters` entry fills the table whose Alt Text title (Table Properties → Alt Text → Title) is its
key. The table's second row is the template row: it is written once per row of the collection, in order, and the
rows around it stay where they are — a header above it, a totals row below it:

```text
Alt Text title: Lines
| Nr               | Description       | Price         |
| {{ row_number }} | {{ Description }} | € {{ Price }} |
| Total            |                   | {{ Total }}   |
```

<!-- no-compile -->
```csharp
CollectionParameters = new Dictionary<string, ICollection<IDictionary<string, object>>>
{
    ["Lines"] = orderLines.Select(l => (IDictionary<string, object>)new Dictionary<string, object>
    {
        ["Description"] = l.Description,
        ["Price"]       = l.Price.ToString("N2")
    }).ToList()
}
```

- The first row stays as it is — a header, which may be left empty — so the template row is always the second.
  Rows below it are ordinary content: `{{ Total }}` above is filled from `GlobalParameters`.
- `{{ row_number }}` is the row's position, from 1. Every other tag in the template row reads the collection row,
  regardless of case, and a tag the row does not have is left empty — a `GlobalParameters` key included, so keep
  global values out of the template row. A tag whose key holds anything but ASCII letters, digits, `_` and `.` is
  not a row field and is left for `GlobalParameters`.
- Only the first paragraph of each cell is filled.
- Values are written with `ToString()`: format numbers, amounts and dates in code.
- The title is matched exactly, case included, and one table is filled per title — give each table its own. A key
  without a table is skipped, and an empty collection leaves the table without its template row: wrap the table in
  `{{#if Key}}` (see *Conditional Blocks*) to drop it together with its heading.
- Word.Mini fills collections in MiniWord's own syntax instead (see *Word.Mini limits*); Word.Gotenberg fills them
  through its `IWordCreator`.
- For several rows per item, rows that depend on the item, or content other than one table row, loop over the
  collection instead (see *Loop Blocks*, marker rows): a loop runs on Word.Mini too, and needs no Alt Text title.

### HTML Parameters (Word.Spire, Word.Syncfusion and Word.Aspose)

Prefix `GlobalParameters` keys with `html_` to inject raw HTML. What the HTML may load differs per backend. Word.Aspose loads only `data:` URLs unless `AsposeWordConfig.AllowHtmlResource` allows a URL (by scheme and host; Aspose.Words follows a redirect from an allowed address without asking again), and holds a template or input in any format to the same rule: a picture linked to a refused source is removed, or keeps its stored copy, and an `INCLUDEPICTURE`, `IMPORT`, `INCLUDETEXT`, `INCLUDE` or `LINK` field to one is replaced by its last result; an OLE object linked to one is removed, and an attached template at one is detached. Word.Spire requests every web URL the HTML names, redirects included, and has no setting for it. Word.Syncfusion requests no web URL but reads a local file an `<img>` names. For HTML built from user input, use Word.Aspose, or remove the URLs from the HTML first.

<!-- no-compile -->
```csharp
GlobalParameters = new Dictionary<string, object>
{
    ["html_Notes"] = "<p>This is <strong>bold</strong> text.</p>"
}
```

### Conditional Blocks (Word.Spire, Word.Syncfusion, Word.Aspose and Word.Mini)

A block keeps or drops a stretch of the template depending on a parameter. Each marker stands alone in its own
paragraph:

```text
{{#if IsPaid}}
Thank you for your payment of {{Amount}}.
{{else}}
Please pay {{Amount}} before {{DueDate}}.
{{/if}}
```

- `{{#if Key}}` holds when `GlobalParameters[Key]` is set to anything but `null`, `false`, an empty or blank
  string, zero or an empty collection. The texts `"false"` and `"0"` hold: convert a form or query-string value to
  `bool` before passing it. A JSON value is read by its kind, so a JSON `false`, `0`, `[]` or `{}` is false. An enum
  value always holds, its zero member included: compare it in code (`["IsDraft"] = status == Status.Draft`). A
  `CollectionParameters` key holds when its collection has rows, so `{{#if Items}}` drops a heading together with
  its empty table. A key found in neither is false. Keys match regardless of case; an exact match comes first.
- `{{#if !Key}}` negates. `{{else}}` is optional, and blocks nest.
- Markers are read from the text Word shows: one in a field code or a tracked deletion is not a marker, and a
  marker edited under track changes reads as edited.
- The branch that does not hold goes, with everything in it — paragraphs, tables, a `<{ key }>` placeholder —
  and every marker paragraph goes too, whichever branch holds, with anything else it carries: a page break, a
  bookmark, a picture anchored to it. Keep those in a paragraph of their own; only a section break stored on a
  marker paragraph stays. Blocks are resolved before anything is filled, so a dropped branch's parameters, images
  and nested documents are never processed.
- There is no comparison syntax: compute the flag in code, as `["IsOverdue"] = invoice.DueDate < DateTime.Today`.
- Blocks read `GlobalParameters` and `CollectionParameters` only, of the input whose template holds them: a block in a
  `WordHeaderFooterInput`'s template reads that `Template`'s parameters, not the main input's. A block inside a
  collection table's template row is decided once, for every row; one inside a loop reads the loop's row first (see
  *Loop Blocks*).
- A block opens and closes in the same body, table cell, text box, content control, header or footer, and within
  one section — a content control around whole paragraphs is a container of its own, so a block cannot open outside
  one and close inside it. A table row whose only text is a single marker makes the table's rows the container
  (see *Loop Blocks*, marker rows). Footnotes, endnotes and comments are not read for markers.
- A document uses blocks when one of its paragraphs is `{{#if Key}}`, `{{#if !Key}}` or `{{#each Key}}` and nothing
  else, and only then are its blocks resolved. Everything else in a document that uses none stays as it is — marker
  text among other text, a stray `{{else}}`, `{{/if}}` or `{{/each}}` — so a finished document that writes about
  templates converts and reads unchanged.
- The document `Create` fills is read as a template by any later call. A parameter value that fills a paragraph
  with nothing but a marker — `{{#if X}}` typed into a form — makes that output use blocks: a later `GetText`,
  `Convert` or `ToImages` of it throws, or drops everything between two such values. Keep user-entered values out
  of paragraphs of their own, or produce the final format in the call that fills the template, rather than
  converting the stored output later.
- In a document that uses blocks, these throw `FormatException`: a block that does not open and close in one
  container and section, a closer or `{{else}}` without its opener, a `{{/if}}` closing a loop or a `{{/each}}` a
  condition, a second `{{else}}`, blocks nested more than 100 levels deep in one container, a marker sharing its
  paragraph with other text, and a marker this syntax does not know, such as `{{#unless X}}`, `{{else if X}}` or
  `{{#each !X}}`.

### Loop Blocks (Word.Spire, Word.Syncfusion, Word.Aspose and Word.Mini)

A loop writes a stretch of the template once per row of a collection. Its markers follow the rules of *Conditional
Blocks* — each stands alone in its own paragraph, within one container and section — and loops and conditions nest
in each other:

```text
{{#each Orders}}
Order {{Number}} of {{Date}}
{{#if Note}}
{{Note}}
{{/if}}
{{else}}
There are no orders this month.
{{/each}}
```

<!-- no-compile -->
```csharp
CollectionParameters = new Dictionary<string, ICollection<IDictionary<string, object>>>
{
    ["Orders"] = orders.Select(o => (IDictionary<string, object>)new Dictionary<string, object>
    {
        ["Number"] = o.Number,
        ["Date"]   = o.Date.ToString("d"),
        ["Note"]   = o.Note ?? "",
        ["Lines"]  = o.Lines.Select(l => new { l.Description, Price = l.Price.ToString("N2") }).ToList()
    }).ToList()
}
```

- `{{#each Key}}` runs over `CollectionParameters[Key]`, matched regardless of case, an exact match first. Inside a
  loop, the key can also name a field of the current row, or of a row around it, that holds a list of rows —
  dictionaries, objects read one level deep, or a JSON array — so `{{#each Lines}}` inside `{{#each Orders}}` runs over each order's
  lines. A key that names no list of rows — a missing key, a `GlobalParameters` entry, a field holding one value —
  gives no rows, and the optional `{{else}}` part is written instead.
- Inside a loop, `{{Field}}` reads the current row, then the rows of the loops around it, innermost first, regardless
  of case. A field none of them has is left for `GlobalParameters`, so `{{Currency}}` still reaches a global value, and a
  row's field may share a global key's name (`Status` on each row and globally): inside the loop the row's value wins.
  Word.Mini's one-namespace rule is about its collection tables, not loops.
  `{{ row_number }}` is the current row's position, from 1.
- `{{#if Key}}` inside a loop reads the same rows first, then the input, so it decides per row.
- A row's value is written as text, with `ToString()`, a line ending becoming a line break, as a global one is; an
  `html_` key in a row is text too. Format numbers,
  amounts and dates in code. A value is never read as a marker: a row whose `Number` is `{{/each}}` writes that text.
  It may be read as a field, though, as a global or collection-table value may: a row value holding a `{{Field}}` tag
  of its row, or a `{{Key}}` or `<{ key }>` tag of `GlobalParameters` or nested documents, which are filled after the
  rows, is filled too, and on Word.Mini any tag in it is rewritten as
  MiniWord reads tags (`{{ Code }}` comes out as `{{Code}}`). Keep user-entered text that may hold one out of row
  fields.
- Everything between the markers is copied per row — paragraphs, tables, text boxes, pictures, a page break for a
  page per row (a section break cannot be inside a block). A copy keeps no bookmark, which stays with the first copy,
  and takes drawing, shape and content-control ids of its own. A loop holding a footnote, endnote or comment
  reference throws `FormatException`.
- Nested loops multiply: k loops of n rows each, one inside the other, write their innermost content n^k times, and
  an inner loop whose key the row lacks runs over the input's collection again, so `{{#each Orders}}` inside itself
  writes every order once per order. Nothing caps the output, so the template decides how large the document gets:
  fill templates you trust.
- **Marker rows.** A table row whose only text is a single marker, in any one of its cells — in a content control
  there or not; a text box's text is its own — opens, divides or closes a block over the table's rows. A row-level content control, a repeating
  section, is a container of rows of its own, as a content control around paragraphs is: a block around it keeps or
  copies its rows together, and marker rows inside it open and close their block there. The rows between are written once per item, a condition keeps or drops rows per item,
  and the marker rows go; a table left without rows goes:

  ```text
  | Description     | Qty     | Price     |
  | {{#each Lines}} |         |           |
  | {{Description}} | {{Qty}} | {{Price}} |
  | {{#if Note}}    |         |           |
  | {{Note}}                              |
  | {{/if}}         |         |           |
  | {{/each}}       |         |           |
  | Total           |         | {{Total}} |
  ```

- A collection table found by its Alt Text title, or a MiniWord `{{Items.Name}}` row, reads the top-level
  `CollectionParameters` entry even inside a loop, and only the first table with the title is filled: inside a loop,
  use marker rows. One key can feed a titled table and a loop alike.
- `Images` are matched by name across the whole document, and `html_` keys are read from `GlobalParameters` only: a
  row's fields are text.

---

## Registration

The backends are constructed directly; register one under the interfaces the application injects. Word.Syncfusion
and Word.Aspose take their licence through the constructor, because their vendor needs it before the first document
is touched:

```csharp
using Regira.Office.Word.Syncfusion;   // SyncfusionWordConfig
using Regira.Office.Word.Aspose;       // AsposeWordConfig

IWordService word = new Regira.Office.Word.Spire.WordService();

builder.Services.AddSingleton(new SyncfusionWordConfig { LicenseKey = builder.Configuration["Syncfusion:LicenseKey"] });
builder.Services.AddTransient<IWordService, Regira.Office.Word.Syncfusion.WordService>();

builder.Services.AddSingleton(new AsposeWordConfig { LicensePath = builder.Configuration["Aspose:LicensePath"] });
// or, from a secret store: LicenseBase64 = builder.Configuration["Aspose:License"]
builder.Services.AddTransient<IWordConverter, Regira.Office.Word.Aspose.WordService>();
```

Both licences also resolve from environment variables — `SYNCFUSION_LICENSE_KEY`, and
`ASPOSE_WORDS_LICENSE` (the licence file, Base64-encoded) or `ASPOSE_WORDS_LICENSE_PATH` — so a host that
already sets them needs no configuration. Each is applied once per process. When none of Aspose's four
settings resolves, constructing the service throws; set `AllowEvaluation = true` to accept evaluation output
instead (a trial, a test run).

`Word.Gotenberg` has a DI extension because it talks to a server through a typed `HttpClient`. It
registers `IWordConverter` and `IWordToImagesService`, and takes an `IPdfToImageService` (for
`ToImages`) and an `IWordCreator` (for template substitutions) from the container when they are there:

```csharp
using Regira.Media.Drawing.Services.Abstractions;          // IImageService
using Regira.Office.PDF.Abstractions;                      // IPdfToImageService
using Regira.Office.Word.Gotenberg.DependencyInjection;    // AddGotenbergWord

services.AddSingleton<IImageService, Regira.Drawing.SkiaSharp.Services.ImageService>();
services.AddSingleton<IPdfToImageService, Regira.Office.PDF.PdfPig.PdfService>();
services.AddSingleton<IWordCreator, Regira.Office.Word.Mini.WordService>();
services.AddGotenbergWord(o =>
{
    o.BaseUrl = builder.Configuration["Gotenberg:BaseUrl"]!;   // e.g. http://gotenberg:3000
    o.Timeout = TimeSpan.FromMinutes(2);                       // raise --api-timeout on the server too
});
```

Its `HttpClient` is named `Regira.Office.Word.Gotenberg.DependencyInjection.ServiceCollectionExtensions.HttpClientName`
(add handlers or resilience through `services.AddHttpClient(HttpClientName)`), so it keeps its own base address and
credentials beside `AddOfficeClients`. Both register an `IWordConverter`, and the one registered **last** is
the one resolved — call `AddGotenbergWord` after `AddOfficeClients` to convert with Gotenberg while the Regira
Office API serves the rest, its `IPdfToImageService` included. For template input that needs headers, footers
or nested documents, register a backend with a document model as the `IWordCreator` —
`builder.Services.AddTransient<IWordCreator, Regira.Office.Word.Aspose.WordService>()` beside its config.

The same server converts HTML to PDF through its Chromium route: `Regira.Office.PDF.Gotenberg` registers
`IHtmlToPdfService` with `AddGotenbergPdf`, on a client of its own (see `office.pdf.instructions`).

<!-- {% endraw %} -->
