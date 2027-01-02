# Regira Office.PDF AI Agent Instructions

---

## Module Context

Part of **Regira Office**. For routing and full module overview, see [`office.instructions.md`](./office.instructions.md).

| Namespace | Covers |
|---|---|
| `Regira.Office.PDF` | HTML→PDF, Office documents (Word, Excel, PowerPoint)→PDF, PDF operations (merge/split/extract), printing |

Exact usings: `office.namespaces.md`.

**Related:**
- **Media / Drawing** — `IImageService` required by `PdfPig.PdfService` (and `DocNET.PdfManager`): `Regira.Drawing.SkiaSharp.Services.ImageService` from package `Regira.Drawing.SkiaSharp`, registered with `services.AddSingleton<IImageService, Regira.Drawing.SkiaSharp.Services.ImageService>()`; `IImageFile` ↔ PDF conversion. `get_package(id: "Regira.Media", section: "media.instructions")`, or `media.instructions.md` locally.
- **IO.Storage** — `IMemoryFile` used for PDF input/output. `get_package(id: "Regira.IO.Storage", section: "io.storage.instructions")`, or `io.storage.instructions.md` locally.

---

## Installation

```bash
# HTML→PDF (recommended — headless Chromium, any OS)
dotnet add package Regira.Office.PDF.MsPlaywright
dotnet add package Regira.Office.PDF.Puppeteer

# HTML→PDF through a Gotenberg server (Chromium in a container of its own, none in the application)
dotnet add package Regira.Office.PDF.Gotenberg

# HTML→PDF (Windows, up to five pages, nothing to download)
dotnet add package Regira.Office.PDF.SelectPdf

# Word, Excel and PowerPoint → PDF, in-process, no licence
dotnet add package Regira.Office.PDF.MiniPdf

# PDF operations (merge, split, text, images) — recommended
dotnet add package Regira.Office.PDF.PdfPig

# PDF operations on Docnet.Core — deprecated
dotnet add package Regira.Office.PDF.DocNET

# PDF operations + printing
dotnet add package Regira.Office.PDF.Spire

# Print (Windows)
dotnet add package Regira.Office.PDF.PDFtoPrinter
dotnet add package Regira.Office.PDF.PockyBum522
```

---

## Backend Comparison

| Package | Backend | HTML→PDF | Office→PDF | PDF Ops | Print | Runtime footprint |
|---|---|---|---|---|---|---|
| `PDF.SelectPdf` | Select.HtmlToPdf | ✓ full | — | — | — | Pulls `System.Drawing.Common`, which throws on non-Windows from .NET 6 on — treat as **Windows**. The free Community Edition converts only the first **five pages'** worth of a document and drops the rest without an error or a notice |
| `PDF.Puppeteer` | PuppeteerSharp | ✓ full | — | — | — | **Downloads Chromium on first use** (`BrowserFetcher().DownloadAsync()`) — needs network + disk at runtime, or a pre-seeded cache |
| `PDF.MsPlaywright` | Microsoft.Playwright | ✓ full | — | — | — | **Installs its browser on first use** — same constraint; the install is guarded by a process-wide lock, so the first request pays for it |
| `PDF.Gotenberg` | Gotenberg server (Chromium) | ✓ full | — | — | — | **Needs a running Gotenberg server** (`gotenberg/gotenberg:8`); no browser in the application and nothing downloaded at run time |
| `PDF.PdfPig` | PdfPig + PDFtoImage | — | — | merge, split, img↔pdf, text | — | PdfPig is fully managed; page images render through PDFtoImage over PDFium, which ships native binaries for Windows, Linux and macOS (x64 and arm64). On Linux it carries SkiaSharp's dependency-free native library; an application that adds `SkiaSharp.NativeAssets.Linux` itself gets that one instead, which needs `libfontconfig1`. PDFium is not thread-safe: PdfPig and DocNET call it under one lock, `PdfiumLock.Sync` (`Regira.Office.PDF.Utilities`), which the host's own PDFtoImage or Docnet.Core calls take too |
| `PDF.DocNET` | Docnet.Core | — | — | merge, split, img↔pdf, text | — | **Deprecated.** Docnet.Core has had no release since 2.6.0 (2023) and bundles a PDFium build from 2022, which parses every PDF it is given — a risk for uploaded files. Takes fixes for crashes, data loss and security holes only. Managed wrapper over a native library — the RID must be one `Docnet.Core` ships binaries for |
| `PDF.MiniPdf` | MiniPdf | — | ✓ docx, xlsx, pptx | — | — | Managed and in-process: no Office, server or browser. MiniPdf lays documents out itself, so a complex layout comes out less faithful than through LibreOffice or Word. Reported to render reliably: tables (cell shading included) and paragraphs of one run; paragraph shading, paragraph borders and paragraphs mixing runs can land off — build bands and columns as tables. Text renders in the host's system fonts — on a host with few (a container), register TrueType fonts once at startup with `MiniSoftware.MiniPdf.RegisterFont`, a registration for the whole process |
| `PDF.Spire` | FreeSpire.PDF | — | — | merge, split, img, text | ✓ | The **free** edition: loading or creating a PDF of more than **ten pages** throws (a merge whose result passes ten included), and `ToImages` renders only the first **three** pages, returning blank images for the rest |
| `PDF.PDFtoPrinter` | PDFtoPrinter | — | — | — | ✓ (Win) | Drives an external printing utility |
| `PDF.PockyBum522` | SimpleFreePdfPrinter | — | — | — | ✓ (Win) | Targets `net*-windows` — **will not build** on a non-Windows TFM |

**Recommendations:**
- HTML → PDF: **Playwright** — headless Chromium on any OS, every `HtmlInput` setting, no page limit; the browser is
  installed on first use (network and writable disk needed), or in advance after a build with
  `pwsh bin/<Configuration>/<tfm>/playwright.ps1 install chromium` (`PLAYWRIGHT_BROWSERS_PATH` moves the browser
  cache). `PdfManager` keeps no state between calls: register it as a singleton. **Puppeteer** behaves alike.
  **Gotenberg** for container setups: an application image that must stay slim or may download nothing at run time,
  or a deployment that already runs Gotenberg for Word.Gotenberg. **SelectPdf** only where nothing may be downloaded and the host is Windows: it drops
  everything past page five
- HTML → PDF in the application's own process: no backend renders there, as each needs a browser engine. Playwright
  and Puppeteer start a headless Chromium for each `Create` and close it after, with nothing to run beside the app;
  Gotenberg renders in a server of its own. Without a browser, build the document as `.docx` or `.xlsx` and convert it
  with MiniPdf.
- Office documents → PDF: **MiniPdf** — `.docx`, `.xlsx` and `.pptx`, in-process, no licence and no server. For a
  Word document that must lay out as Word does, convert it with a Word backend (`IWordConverter`) instead
- PDF operations: **PdfPig** (merge, split, page removal, images, text extraction) — cross-platform, no licence
- Printing: **Spire** (operations + print) or **PDFtoPrinter** (print-only, Windows)

**Chromium behaviour** (`PDF.MsPlaywright`, `PDF.Puppeteer` and `PDF.Gotenberg`):
- `Format` and `Orientation` set the paper (A0–A10); the CSS `@page` size is not used. `Margins` are in units of `DPI`.
- The header takes a band of `HeaderHeight` mm below the top margin and the footer `FooterHeight` mm above the bottom
  margin (45 pt and 35 pt when `null`), between the left and right margins; the body stays clear of both bands. Body
  height = page height − top margin − bottom margin − the header band (when `HeaderHtmlContent` is set) − the footer band
  (when `FooterHtmlContent` is set): size one-page content (a badge) to that, or it runs onto a second page.
- A header or footer is rendered on its own: the page's stylesheets do not reach it and it loads nothing by URL —
  inline styles, images as `data:` URIs. `<span class="pageNumber"></span>` and `<span class="totalPages"></span>`
  are filled with the page number and count. The Chromium backends place it inside a positioned `<div>`, so
  `<!DOCTYPE>`, `<html>`, `<head>` and `<body>` do not belong in it; a fragment works on every backend.
- CSS background colours and images are left out, as a printer would, and no `HtmlInput` setting turns them on:
  draw a coloured band with a border, inline SVG or an `<img>`.
- Playwright and Puppeteer run no script and the browser connects nowhere by default: only `data:` URLs load, so
  give the HTML inline styles and `data:` images; a render over 30 seconds, the browser's start included, throws
  `TimeoutException`. A refused address is never contacted or rendered: a page whose navigation there is seen before
  the print ends throws `InvalidOperationException`; if the print ends first, the PDF holds the page's own content.
  An `AllowRequest` that throws refuses.
  `PlaywrightPdfConfig` / `PuppeteerPdfConfig` (`EnableJavaScript`, `AllowRequest`, `Timeout`) open it up for HTML
  the application trusts; allow by scheme and host, never every URL (Chromium's own background requests
  are asked about too, so a rule as wide as a domain lets them out). Every connection the browser makes goes
  through a proxy on 127.0.0.1 that asks `AllowRequest`: `http:` by full URL, each redirect hop again; `https:` and
  `wss:` by host and port, asked as `https://host:port/`. An allowed name is trusted with what it resolves to (no
  address is refused after the lookup: allow only names the application controls), and Playwright fetches an
  allowed page request itself, outside the proxy. With script on, fetches, WebSockets, opened windows, posted
  forms and WebRTC are held to the same rule. `PlaywrightPdfConfig.ChromiumSandbox` (off, as Playwright has it)
  turns Chromium's sandbox on: recommended wherever the system supports it (Windows; Linux as non-root with user
  namespaces; containers as non-root with a seccomp profile that allows them). SelectPdf runs no
  script and reads no file by default but fetches every web URL, and Gotenberg is restricted by its server's flags:
  for those, remove or allow-list the URLs of HTML built from user input, or restrict the host's outbound network.
- Playwright and Puppeteer start a browser for each `Create`: one to three seconds per PDF. Gotenberg keeps Chromium
  running in its container: a one-page PDF takes about a tenth of a second once the server is warm.

**Gotenberg behaviour** (`Regira.Office.PDF.Gotenberg.PdfService`, registered with `AddGotenbergPdf`):
- Text renders in the fonts installed in the Gotenberg image, not the host's, so a page laid out through Playwright on
  Windows can wrap differently. Web fonts by URL or `data:` URI render alike on every backend.
- An absolute URL in the HTML is fetched from the container, where `localhost` is the container itself, so HTML built
  from user input can make the server request internal addresses. Gotenberg's default deny list,
  `^file:(?!//\/tmp/).*`, refuses every `file:` URL but its own working files. A `--chromium-deny-list` (regular
  expressions matched against every URL Chromium requests) replaces that default, so a pattern of your own keeps the
  `file:` rule. HTML that needs nothing from the network takes `--chromium-deny-list=^(https?://|file:(?!//\/tmp/)).*`.
  For HTML built from user input, also start the server with `--chromium-deny-private-ips`, which refuses every URL
  whose host resolves to a loopback, private or link-local address, cloud metadata included; a `--chromium-allow-list`
  match bypasses that check (in the current `gotenberg/gotenberg:8` image, 8.40; an older image does not start with
  it). Then restrict the container's outbound network. A refused page answers `403`; a refused
  image, frame or stylesheet is left out of the PDF. A pattern such as `^(?!data:).*` also refuses the page Gotenberg
  loads itself, so every conversion answers `403`.
- A refused request throws `HttpRequestException` carrying the status code and Gotenberg's message: `400` for
  settings Chromium refuses (margins that leave no room for content), `503` for a conversion past the server's
  `--api-timeout` (30 s by default).

The flags follow the image's `gotenberg` command; single quotes keep a shell from reading the `!` and the parentheses
of the pattern:

```bash
# HTML that needs nothing from the network
docker run --rm -p 3000:3000 gotenberg/gotenberg:8 gotenberg '--chromium-deny-list=^(https?://|file:(?!//\/tmp/)).*'
# HTML built from user input that loads public URLs
docker run --rm -p 3000:3000 gotenberg/gotenberg:8 gotenberg --chromium-deny-private-ips
```
- The whole HTML, `data:` images included, goes over HTTP on every call.
- `AddGotenbergPdf` registers `IHtmlToPdfService` on an `HttpClient` named
  `Regira.Office.PDF.Gotenberg.DependencyInjection.ServiceCollectionExtensions.HttpClientName` (add handlers or
  resilience through `services.AddHttpClient(HttpClientName)`), its own beside Word.Gotenberg's even when both point
  at one server. `Username` and `Password` send basic authentication, for a server started with
  `--api-enable-basic-auth`. Without DI, construct `PdfService` with an `HttpClient` whose `BaseAddress` points at the
  server.

**SelectPdf behaviour:** a header or footer is rendered as a page of its own, with the default 8px around its body —
reset it (`body{margin:0}`) to fill the band — and shows no page numbers. Every page holds the whole document, clipped
to its own part, so text read per page from a SelectPdf PDF (`GetTextPerPage`, `RemoveEmptyPages`) is the whole
document's on every page. By default it treats the HTML as untrusted, in the page, the header and the footer alike:
scripts and plugins do not run, `file:` URLs do not load, and a part that takes longer than 15 seconds to load fails
the conversion. Web URLs do load, fetched from the host it runs on, internal addresses and cloud metadata
(`169.254.169.254`) included: convert HTML built from user input only once its URLs are removed or allow-listed, or on
a host whose outbound network is restricted.

For HTML the application trusts, such as its own templates, `SelectPdfConfig` runs scripts (`EnableJavaScript`),
loads `file:` URLs (`AllowLocalFileAccess`) or waits longer (`MaxPageLoadTime`, 15 s by default); plugins stay off.
Never pass it for HTML a caller sends. Registered for DI, `PdfManager` takes the `SelectPdfConfig` registered beside
it, and the defaults when none is. `MaxPageLoadTime` does not stop a script that keeps running: with scripts on, one
that never ends holds the conversion. Its WebKit engine is an old one: a page that depends on its scripts belongs on
Playwright, Puppeteer or Gotenberg, which run a current Chromium.

```csharp
using Regira.Office.PDF.SelectPdf;

var pdfService = new PdfManager(new SelectPdfConfig
{
    EnableJavaScript = true,
    AllowLocalFileAccess = true,
    MaxPageLoadTime = TimeSpan.FromSeconds(30)
});
```

**PdfPig behaviour** (`Regira.Office.PDF.PdfPig.PdfService`, constructed with an `IImageService` — `Regira.Drawing.SkiaSharp.Services.ImageService`, package `Regira.Drawing.SkiaSharp`):
- `ImagesToPdf` puts each image on a page of its own, of the input's `Format` and `Orientation` (A4 portrait by
  default), centred horizontally between the `Margins` and starting at the top margin, at one pixel per `DPI` unit and
  scaled down when it does not fit — never up.
  JPEG and PNG are embedded as they are, any other format as PNG.
- `ToImages` draws annotations and filled-in form fields.
- `GetText` reads the text in the order the PDF draws it. A scanned page holds no text, so `RemoveEmptyPages`
  removes it.

**DocNET behaviour:** `ImagesToPdf` makes each page the size of its image: the image is scaled down to fit the
format's page less its margins, measured in units of `DPI`, and the page takes that many points.

---

## Interfaces

### `IHtmlToPdfService`

<!-- no-compile -->
```csharp
Task<IMemoryFile> Create(HtmlInput input, CancellationToken cancellationToken = default);
```

HTML you build formats dates and numbers in the thread's culture: the host's in a reactor, a job and a request
without request localization. Set `CultureInfo.DefaultThreadCurrentCulture` at startup, or pass a culture to `ToString`.

### `IDocumentToPdfService`

<!-- no-compile -->
```csharp
Task<IMemoryFile> Create(DocumentInput input, CancellationToken cancellationToken = default);
```

Converts a Word document, a spreadsheet or a presentation. A source format or a `DocumentInput` setting the
backend cannot handle throws `NotSupportedException`; a setting is never ignored silently.

### `IPdfMerger`

<!-- no-compile -->
```csharp
Task<IMemoryFile?>             Merge(IEnumerable<IMemoryFile> items, CancellationToken cancellationToken = default);
```

Merging no files returns `null`.

### `IPdfSplitter`

<!-- no-compile -->
```csharp
Task<IEnumerable<IMemoryFile>>  Split(IMemoryFile pdf, IEnumerable<PdfSplitRange> ranges, CancellationToken cancellationToken = default);
Task<int>                       GetPageCount(IMemoryFile pdf, CancellationToken cancellationToken = default);
```

`Split` returns one PDF per range, in order. A range that starts before page 1, ends after the document's last page or
starts after its end throws `ArgumentOutOfRangeException`, before anything is split.

### `IPdfEditor` (extends `IPdfMerger` + `IPdfSplitter`)

<!-- no-compile -->
```csharp
Task<IMemoryFile?>  RemovePages(IMemoryFile pdf, IEnumerable<int> pages, CancellationToken cancellationToken = default);
```

A page number the document does not have is ignored; removing every page returns `null`.

### `IPdfToImageService` / `IImagesToPdfService`

<!-- no-compile -->
```csharp
Task<IList<IImageFile>>  ToImages(IMemoryFile pdf, PdfToImagesOptions? options = null, CancellationToken cancellationToken = default);
Task<IMemoryFile?>       ImagesToPdf(ImagesInput input, CancellationToken cancellationToken = default);
```

`ToImages` returns an image per page (for one page, split it off first: `office.pdf.examples` → *Preview the first page*), fitted to `PdfToImagesOptions.Size` either way round — the page's shorter side
to the smaller dimension, its longer side to the larger — keeping the page's aspect ratio; without options it takes
`PdfDefaults.ImageSize` (1080 × 1920) and `PdfDefaults.ImageFormat` (JPEG). A `Size` past `ImageLimits.MaxPixels` (`Regira.Media.Drawing.Utilities`, 256 megapixels by default) throws `ArgumentException` before a page is rendered; the
limit bounds one page, so cap the page count of a PDF from outside too. `ImagesToPdf` without images returns
`null`. `PdfClient` (`Regira.Office.Clients`) posts the images only, so the Office API lays them out on its defaults: an
`ImagesInput` with another `Format`, `Orientation` or `Margins` throws `NotSupportedException`.

### `IPdfToImageAsyncService`

<!-- no-compile -->
```csharp
IAsyncEnumerable<IImageFile>  ToImagesAsync(IMemoryFile pdf, PdfToImagesOptions? options = null);
```

No backend implements `IPdfToImageAsyncService`; use `IPdfToImageService`.

### `IPdfTextExtractor`

<!-- no-compile -->
```csharp
Task<string>          GetText(IMemoryFile pdf, CancellationToken cancellationToken = default);
```

### `IPdfTextService` (extends `IPdfTextExtractor`)

<!-- no-compile -->
```csharp
Task<IList<string>>   GetTextPerPage(IMemoryFile pdf, CancellationToken cancellationToken = default);
Task<IMemoryFile?>    RemoveEmptyPages(IMemoryFile pdf, CancellationToken cancellationToken = default);
```

### `IPdfPrinter`

<!-- no-compile -->
```csharp
string              DefaultPrinter { get; }
Task<IList<string>> List(CancellationToken cancellationToken = default);
Task                Print(PdfPrinterInput input, CancellationToken cancellationToken = default);
```

### `IPdfService`

Composite: `IPdfEditor + IPdfImageService + IPdfTextService`. Implemented by `PDF.PdfPig.PdfService` (and the deprecated `PDF.DocNET.PdfManager`). `PDF.Spire.PdfManager` implements `IPdfMerger`, `IPdfSplitter`, `IPdfToImageService` and `IPdfTextExtractor` only — resolve those, not `IPdfService`.

---

## Models

### `HtmlInput`

| Property | Type | Default | Description |
|---|---|---|---|
| `HtmlContent` | `string?` | `null` | HTML to convert |
| `HeaderHtmlContent` | `string?` | `null` | Repeating page header: the band's markup, a fragment such as a `<div>`, not a document |
| `FooterHtmlContent` | `string?` | `null` | Repeating page footer: the band's markup, a fragment such as a `<div>`, not a document |
| `HeaderHeight` | `int?` | `null` | Header height in mm; `null` is 45 pt |
| `FooterHeight` | `int?` | `null` | Footer height in mm; `null` is 35 pt |
| `Format` | `PageSize` | `A4` | Paper size |
| `Orientation` | `PageOrientation` | `Portrait` | Portrait / Landscape |
| `Margins` | `Margins` | 10 mm all, held in units of `DPI` (37.8 at 96) | Page margins, in units of `DPI` — from millimetres with `DimensionsUtility.MmToPt(10f, dpi)` (`dpi` defaults to `DimensionsUtility.DPI.DEFAULT`, 96, `HtmlInput`'s default; `Regira.Utilities`, package `Regira.Common`), a `float` (an `int` literal is ambiguous with the `Size2D` overload, CS0121); `Margins.ModifyDpi(srcDpi, targetDpi)` measures them at another. A `float[]` gives one value for every side, two for left and right then top and bottom, three for top, left and right, bottom, four for top, right, bottom, left. A `new Margins()` starts every side at `Margins.DEFAULT_MARGIN` (70.85, 25 mm at 72 DPI), not at this default: set all four sides |
| `DPI` | `int` | `96` | Units per inch of `Margins`. Pass it to the constructor (`new HtmlInput(72)`, `new ImagesInput(300)`): the default `Margins` are computed from the constructor's DPI, so `new ImagesInput { DPI = 300 }` keeps 37.8 units, 3.2 mm at 300 |

### `DocumentInput`

| Property | Type | Default | Description |
|---|---|---|---|
| `Document` | `IMemoryFile` | *(required)* | Document to convert |
| `Format` | `PageSize?` | `null` | Paper size; `null` keeps the document's own |
| `Orientation` | `PageOrientation?` | `null` | Portrait / Landscape; `null` keeps the document's own |
| `Margins` | `Margins?` | `null` | Page margins in points; `null` keeps the document's own |

MiniPdf applies them per source format:

| Source | Takes | Throws `NotSupportedException` for |
|---|---|---|
| `.docx` | `Format` (with or without `Orientation`), `Margins` | `Orientation` without `Format` — MiniPdf replaces the page size as a whole |
| `.xlsx` | `Orientation` | `Format`, `Margins` |
| `.pptx` | — (a slide keeps the presentation's slide size) | `Format`, `Orientation`, `Margins` |

Any other source — `.doc`, `.xls`, `.odt`, `.rtf`, a PDF — throws `NotSupportedException`. The format is read from
the package's parts, not from the file name or content type. Every visible sheet of a workbook is rendered, in order.
`PdfService` applies no fit-to-width: unless the workbook's own page setup scales a sheet to one page wide (Excel's
*Scale to Fit*, width 1 page), columns past the page width print on further pages, and the sheet name is not printed.
For a wide sheet, use `Orientation = PageOrientation.Landscape`, fewer or narrower columns, or a `.docx` table.

A document is a zip package: before converting, `PdfService` reads it through once, held to `ArchiveLimits`
(`Regira.IO.Compression`, `ArchiveLimits.InMemory` unless given: 10,000 entries, 1 GiB a part, 512 MiB in all, at
most 100 times the compressed size for a part past 1 MiB and for the package as a whole, no parts sharing bytes), and throws `InvalidDataException` naming the limit past one. `new PdfService(limits)` takes others.
MiniPdf then reads each part whole into memory, so cap the file's size for uploads too.

### `PdfSplitRange`

| Property | Type | Description |
|---|---|---|
| `Start` | `int` | First page (1-indexed) |
| `End` | `int?` | Last page, included (`null` = last page of document) |

### `PdfToImagesOptions`

| Property | Type | Default | Description |
|---|---|---|---|
| `Size` | `ImageSize?` | `1080 × 1920` | The box each page image fits, either way round |
| `Format` | `ImageFormat` | `Jpeg` | Output image format |

### `PdfPrinterInput`

| Property | Type | Default | Description |
|---|---|---|---|
| `PdfFile` | `IMemoryFile` | *(required)* | PDF to print |
| `PrinterName` | `string?` | default printer | Target printer |
| `PageSize` | `PageSize` | `A4` | Paper size, for Spire only: PDFtoPrinter and PockyBum522 ignore it and print with the printer's defaults. A printer without that size prints on its default paper |
| `PageOrientation` | `PageOrientation` | `Portrait` | Spire only, as `PageSize`. `Portrait` turns the paper for a landscape page; `Landscape` prints every page on landscape paper |

---

## Usage

<!-- no-compile -->
```csharp
// HTML → PDF (Playwright)
IHtmlToPdfService pdf = new Regira.Office.PDF.MsPlaywright.PdfManager();
IMemoryFile file = await pdf.Create(new HtmlInput
{
    HtmlContent = "<h1>Invoice</h1>",
    Format      = PageSize.A4,
    Orientation = PageOrientation.Portrait
});

// HTML → PDF through a Gotenberg server, for DI (Regira.Office.PDF.Gotenberg.DependencyInjection)
services.AddGotenbergPdf(o =>
{
    o.BaseUrl = builder.Configuration["Gotenberg:BaseUrl"]!;   // e.g. http://gotenberg:3000
    o.Timeout = TimeSpan.FromMinutes(2);                       // raise --api-timeout on the server too
});

// Word, Excel or PowerPoint → PDF (MiniPdf)
IDocumentToPdfService converter = new Regira.Office.PDF.MiniPdf.PdfService();
IMemoryFile reportPdf = await converter.Create(new DocumentInput
{
    Document = File.ReadAllBytes("report.docx").ToMemoryFile(),
    Format   = PageSize.A4
});

// Merge PDFs (PdfPig) — its IImageService comes from Regira.Drawing.SkiaSharp
IImageService imageService = new Regira.Drawing.SkiaSharp.Services.ImageService();
// …or both for DI (IImageService: using Regira.Media.Drawing.Services.Abstractions;)
services.AddSingleton<IImageService, Regira.Drawing.SkiaSharp.Services.ImageService>();
services.AddSingleton<IPdfService, Regira.Office.PDF.PdfPig.PdfService>(); // inject IPdfService to merge or split too: it extends IPdfEditor (IPdfMerger + IPdfSplitter)
IPdfMerger merger = new Regira.Office.PDF.PdfPig.PdfService(imageService);
IMemoryFile merged = (await merger.Merge([pdf1, pdf2, pdf3]))!;

// Extract text (PdfPig)
IPdfTextExtractor extractor = new Regira.Office.PDF.PdfPig.PdfService(imageService);
string text = await extractor.GetText(pdfFile);

// Reading a result: whether it carries bytes or a stream depends on the method, so read it with
// GetBytes() (Regira.IO.Extensions, in Regira.Common), which normalises both shapes.
byte[] bytes = file.GetBytes()!;
```

⚠️ **Read the result with `GetBytes()`, never `.Bytes` directly.** `IMemoryFile` extends both
`IMemoryBytesFile` (`Bytes`) and `IMemoryStreamFile` (`Stream`), which makes `.Bytes` look like the obvious
accessor — but a producer fills exactly one of them, and which one is a property of the **method**, not of
the backend you picked. `Create` returns a stream-backed file on SelectPdf and Puppeteer and a byte-backed
one on Playwright; DocNET's `Split` returns bytes where its `Merge(IEnumerable<IMemoryFile>)` returns a
stream; Spire is stream-backed throughout `Merge`/`Split`. So there is nothing to check at the call site,
and `.Bytes` is simply null for half the API — producing a **200 with an empty body**: no exception, no
log, and a download that opens as a zero-byte file. `GetBytes()` returns the bytes whichever half is
populated.

---
