# Regira Office.PDF

Regira Office.PDF provides a **unified abstraction** for PDF operations — HTML→PDF, Office documents→PDF, images→PDF, PDF→images, text extraction, merge/split, and printing — across multiple underlying libraries.

## Projects

| Project | Package | Backend | HTML→PDF | Office→PDF | PDF ops | Print |
|---------|---------|---------|----------|------------|---------|-------|
| `Common.Office` | *(transitive)* | Shared abstractions | — | — | — | — |
| `PDF.SelectPdf` | `Regira.Office.PDF.SelectPdf` | Select.HtmlToPdf | ✓ full | — | — | — |
| `PDF.Puppeteer` | `Regira.Office.PDF.Puppeteer` | PuppeteerSharp | ✓ full | — | — | — |
| `PDF.Playwright` | `Regira.Office.PDF.MsPlaywright` | Microsoft.Playwright | ✓ full | — | — | — |
| `PDF.Gotenberg` | `Regira.Office.PDF.Gotenberg` | Gotenberg server (Chromium) | ✓ full | — | — | — |
| `PDF.PdfPig` | `Regira.Office.PDF.PdfPig` | PdfPig + PDFtoImage | — | — | merge, split, img↔pdf, text | — |
| `PDF.DocNET` | `Regira.Office.PDF.DocNET` | Docnet.Core (deprecated) | — | — | merge, split, img↔pdf, text | — |
| `PDF.MiniPdf` | `Regira.Office.PDF.MiniPdf` | MiniPdf | — | ✓ docx, xlsx, pptx | — | — |
| `PDF.Spire` | `Regira.Office.PDF.Spire` | FreeSpire.PDF | — | — | merge, split, pdf→img, text | ✓ |
| `PDF.PDFtoPrinter` | `Regira.Office.PDF.PDFtoPrinter` | PDFtoPrinter | — | — | — | ✓ (Win) |
| `PDF.PockyBum522` | `Regira.Office.PDF.PockyBum522` | SimpleFreePdfPrinter | — | — | — | ✓ (Win) |

## Installation

```xml
<!-- HTML→PDF (recommended — headless Chromium, any OS) -->
<PackageReference Include="Regira.Office.PDF.MsPlaywright" Version="6.*" />
<PackageReference Include="Regira.Office.PDF.Puppeteer" Version="6.*" />

<!-- HTML→PDF through a Gotenberg server (Chromium in a container of its own, none in the application) -->
<PackageReference Include="Regira.Office.PDF.Gotenberg" Version="6.*" />

<!-- HTML→PDF (Windows, up to five pages, nothing to download) -->
<PackageReference Include="Regira.Office.PDF.SelectPdf" Version="6.*" />

<!-- Word, Excel and PowerPoint → PDF (in-process, no licence) -->
<PackageReference Include="Regira.Office.PDF.MiniPdf" Version="6.*" />

<!-- PDF operations (merge, split, text, images) -->
<PackageReference Include="Regira.Office.PDF.PdfPig" Version="6.*" />
<PackageReference Include="Regira.Office.PDF.Spire" Version="6.*" />

<!-- PDF operations on Docnet.Core (deprecated) -->
<PackageReference Include="Regira.Office.PDF.DocNET" Version="6.*" />

<!-- Print (Windows) -->
<PackageReference Include="Regira.Office.PDF.PDFtoPrinter" Version="6.*" />
<PackageReference Include="Regira.Office.PDF.PockyBum522" Version="6.*" />
```

## Quick Start

```csharp
// HTML → PDF (Playwright)
IHtmlToPdfService pdf = new Regira.Office.PDF.MsPlaywright.PdfManager();
IMemoryFile file = await pdf.Create(new HtmlInput
{
    HtmlContent = "<h1>Hello</h1>",
    Format      = PageSize.A4,
    Orientation = PageOrientation.Portrait
});

// Word, Excel or PowerPoint → PDF (MiniPdf)
IDocumentToPdfService converter = new Regira.Office.PDF.MiniPdf.PdfService();
IMemoryFile reportPdf = await converter.Create(new DocumentInput
{
    Document = File.ReadAllBytes("report.docx").ToMemoryFile(),
    Format   = PageSize.A4
});

// Merge PDFs (PdfPig — needs an IImageService for the image-related operations)
IMemoryFile pdf1 = File.ReadAllBytes("1.pdf").ToMemoryFile();
IMemoryFile pdf2 = File.ReadAllBytes("2.pdf").ToMemoryFile();
IMemoryFile pdf3 = File.ReadAllBytes("3.pdf").ToMemoryFile();
IImageService imageService = new Regira.Drawing.SkiaSharp.Services.ImageService();
IPdfMerger merger = new Regira.Office.PDF.PdfPig.PdfService(imageService);
IMemoryFile merged = (await merger.Merge([pdf1, pdf2, pdf3]))!;

// Reading a result — GetBytes() (Regira.IO.Extensions), not .Bytes
byte[] bytes = merged.GetBytes()!;
```

`IMemoryFile` extends both `IMemoryBytesFile` (`Bytes`) and `IMemoryStreamFile` (`Stream`), and a producer
fills exactly one. Which one varies per method rather than per backend — DocNET's `Split` returns
byte-backed files while its `Merge` returns a stream-backed one — so `.Bytes` reads `null` for half the
API and yields an empty file with no exception. `GetBytes()` normalises both and is correct everywhere.

## Interfaces

### IHtmlToPdfService

<!-- no-compile -->
```csharp
Task<IMemoryFile> Create(HtmlInput template, CancellationToken cancellationToken = default);
```

### IDocumentToPdfService

<!-- no-compile -->
```csharp
Task<IMemoryFile> Create(DocumentInput input, CancellationToken cancellationToken = default);
```

Converts a Word document, a spreadsheet or a presentation. A source format or a `DocumentInput` setting the
backend cannot handle throws `NotSupportedException` rather than being ignored.

### IPdfMerger / IPdfSplitter / IPdfEditor

<!-- no-compile -->
```csharp
// IPdfMerger
Task<IMemoryFile?>              Merge(IEnumerable<IMemoryFile> items, CancellationToken cancellationToken = default);

// IPdfSplitter
Task<IEnumerable<IMemoryFile>>  Split(IMemoryFile pdf, IEnumerable<PdfSplitRange> ranges, CancellationToken cancellationToken = default);
Task<int>                       GetPageCount(IMemoryFile pdf, CancellationToken cancellationToken = default);

// IPdfEditor : IPdfMerger, IPdfSplitter
Task<IMemoryFile?>              RemovePages(IMemoryFile pdf, IEnumerable<int> pages, CancellationToken cancellationToken = default);
```

Every backend treats the edges alike:

- `Merge` of no files returns `null`.
- `Split` returns one PDF per range, in order. A range that starts before page 1, ends after the document's last page
  or starts after its end throws `ArgumentOutOfRangeException`, before anything is split.
- `RemovePages` ignores a page number the document does not have; removing every page returns `null`.

### IPdfToImageService / IImagesToPdfService

<!-- no-compile -->
```csharp
Task<IList<IImageFile>>  ToImages(IMemoryFile pdf, PdfToImagesOptions? options = null, CancellationToken cancellationToken = default);
Task<IMemoryFile?>       ImagesToPdf(ImagesInput input, CancellationToken cancellationToken = default);
```

`ToImages` returns an image per page, fitted to `PdfToImagesOptions.Size` either way round — the page's shorter side
to the smaller dimension, its longer side to the larger — keeping the page's aspect ratio, so the default
`1080 × 1920` gives a portrait A4 page 1080 pixels wide and a landscape one 1080 pixels high. Without options it takes
`PdfDefaults.ImageSize` and `PdfDefaults.ImageFormat` (JPEG). A `Size` past `ImageLimits.MaxPixels` (`Regira.Media.Drawing.Utilities`, 256 megapixels by default) throws `ArgumentException` before a page is rendered; that bounds one page, so
cap the page count of a PDF from outside too. `ImagesToPdf` without images returns `null`. `PdfClient`
(`Regira.Office.Clients`) posts the images only, so the Office API lays them out on its defaults: an `ImagesInput` with
another `Format`, `Orientation` or `Margins` throws `NotSupportedException`.

### IPdfTextExtractor / IPdfTextService

<!-- no-compile -->
```csharp
Task<string>          GetText(IMemoryFile pdf, CancellationToken cancellationToken = default);
Task<IList<string>>   GetTextPerPage(IMemoryFile pdf, CancellationToken cancellationToken = default);
Task<IMemoryFile?>    RemoveEmptyPages(IMemoryFile pdf, CancellationToken cancellationToken = default);
```

### IPdfPrinter

<!-- no-compile -->
```csharp
string              DefaultPrinter { get; }
Task<IList<string>> List(CancellationToken cancellationToken = default);
Task                Print(PdfPrinterInput input, CancellationToken cancellationToken = default);
```

### IPdfService

Composite: `IPdfEditor + IPdfImageService + IPdfTextService`. Implemented by PdfPig's `PdfService` (and the deprecated DocNET `PdfManager`).

## Input / Output Models

### HtmlInput

| Property | Type | Default | Description |
|----------|------|---------|-------------|
| `HtmlContent` | `string?` | `null` | HTML to convert |
| `HeaderHtmlContent` | `string?` | `null` | Repeating page header: the band's markup, a fragment such as a `<div>`, not a document |
| `FooterHtmlContent` | `string?` | `null` | Repeating page footer: the band's markup, a fragment such as a `<div>`, not a document |
| `HeaderHeight` | `int?` | `null` | Header height in mm; `null` is 45 pt |
| `FooterHeight` | `int?` | `null` | Footer height in mm; `null` is 35 pt |
| `Format` | `PageSize` | `A4` | Paper size |
| `Orientation` | `PageOrientation` | `Portrait` | Portrait / Landscape |
| `Margins` | `Margins` | `10mm` all | Page margins, in units of `DPI`; `Margins.ModifyDpi` measures them at another. A `float[]` gives one value for every side, two for left and right then top and bottom, three for top, left and right, bottom, four for top, right, bottom, left. A `new Margins()` starts every side at `Margins.DEFAULT_MARGIN` (70.85, 25 mm at 72 DPI), not at this default: set all four sides |
| `DPI` | `int` | `96` | Units per inch of `Margins`. Pass it to the constructor (`new HtmlInput(72)`, `new ImagesInput(300)`): the default `Margins` are computed from the constructor's DPI, so `new ImagesInput { DPI = 300 }` keeps 37.8 units, 3.2 mm at 300 |

### DocumentInput

The page settings override the document's own page setup; each one left `null` keeps what the document says.

| Property | Type | Default | Description |
|----------|------|---------|-------------|
| `Document` | `IMemoryFile` | *(required)* | Document to convert |
| `Format` | `PageSize?` | `null` | Paper size |
| `Orientation` | `PageOrientation?` | `null` | Portrait / Landscape |
| `Margins` | `Margins?` | `null` | Page margins (in points) |

### ImagesInput

Same base properties as `HtmlInput` plus:

| Property | Type | Description |
|----------|------|-------------|
| `Images` | `ICollection<byte[]>` | One image per page |

### PdfToImagesOptions

| Property | Type | Default | Description |
|----------|------|---------|-------------|
| `Size` | `ImageSize?` | `1080 × 1920` | The box each page image fits, either way round |
| `Format` | `ImageFormat` | `Jpeg` | Output image format |

### PdfSplitRange

| Property | Type | Description |
|----------|------|-------------|
| `Start` | `int` | First page (1-indexed) |
| `End` | `int?` | Last page, included (`null` = last page of document) |

### PdfPrinterInput

| Property | Type | Default | Description |
|----------|------|---------|-------------|
| `PdfFile` | `IMemoryFile` | *(required)* | PDF to print |
| `PrinterName` | `string?` | default printer | Target printer |
| `PageSize` | `PageSize` | `A4` | Paper size, for Spire only: PDFtoPrinter and PockyBum522 ignore it and print with the printer's defaults. A printer without that size prints on its default paper |
| `PageOrientation` | `PageOrientation` | `Portrait` | Spire only, as `PageSize`. `Portrait` turns the paper for a landscape page; `Landscape` prints every page on landscape paper |

## Implementation notes

### Playwright / Puppeteer — headless Chromium, recommended for HTML→PDF

Both render in headless Chromium and apply every `HtmlInput` setting, on Windows, Linux and macOS, with no page limit;
Playwright is the recommended one. Chromium is installed (Playwright) or downloaded (Puppeteer) on first use, guarded
by a process-wide lock, so the first conversion needs network access and writable disk, or a browser installed in
advance. Each conversion starts a browser of its own, which takes one to three seconds.

- **Page.** `Format` and `Orientation` set the paper, A0 to A10; the CSS `@page` size is not used.
- **Header and footer.** The header takes a band of `HeaderHeight` below the top margin and the footer a band of
  `FooterHeight` above the bottom margin, both between the left and right margins; the body starts below the header's
  band and ends above the footer's. Chromium renders each on its own: the page's stylesheets do not reach it and it
  loads nothing by URL, so give it inline styles and images as `data:` URIs. Each Chromium backend places it inside a
  positioned `<div>`, so `<!DOCTYPE>`, `<html>`, `<head>` and `<body>` do not belong in it; a fragment works on every
  backend. Its text starts at 16px. An element with
  the class `pageNumber` or `totalPages` gets the page number or the page count:

  ```html
  <div style="text-align:center">Page <span class="pageNumber"></span> of <span class="totalPages"></span></div>
  ```
- **Backgrounds.** Chromium prints as a printer would: CSS background colours and images are left out, and no
  `HtmlInput` setting turns them on. Draw a coloured band with a border, inline SVG or an `<img>`.
- **What the page may run and load.** By default no script runs and the browser connects nowhere: images,
  stylesheets, fonts, frames, objects, prefetch, preconnect and preload hints are refused, and only `data:` URLs
  load, so give the page inline styles and images as `data:` URIs. A refused address is never contacted and never
  rendered: when the page navigates itself, by a `<meta http-equiv="refresh">` or a script, and that is seen
  before the print ends, the render throws `InvalidOperationException`; when the print ends first, the PDF holds the
  page's own content. A render that takes longer than 30 seconds, the browser's start included, throws
  `TimeoutException` and its browser is closed. `PlaywrightPdfConfig` and `PuppeteerPdfConfig` open this up, for HTML
  the application trusts: `EnableJavaScript` runs the page's scripts, `AllowRequest` decides what the browser may
  reach (one that throws refuses; `data:`, `about:` and `blob:` URLs are never fetched and never asked about), and
  `Timeout` sets the limit.

  Every connection the browser makes, for the page, a frame, a window the page opens, a hint, a WebSocket or its own
  background traffic, goes through a proxy on 127.0.0.1 that lives for the render and asks `AllowRequest`: a plain
  `http:` request by its full URL, each hop of a redirect again, one request per connection; a tunnel (`https:`,
  `wss:`) by its host and port alone, asked as `https://host:port/`, as the proxy cannot see inside it. The page's own
  requests are asked by their full URL too; with Playwright, an allowed one is fetched by Playwright from the
  application's process, outside the proxy, each redirect hop asked again. With script on, a fetch, an `EventSource`, a WebSocket, a window it opens and a form it posts are held
  to the same rule, and WebRTC sends no UDP. The browser resolves no host name itself: the proxy resolves an allowed
  one (Playwright, for a page request it fetches), so allowing a name trusts what it resolves to, internal addresses
  and cloud metadata (`169.254.169.254`) included: no address is refused after the lookup, so allow only names the
  application controls. Allow by scheme and host, never every URL, for HTML built from user input: Chromium's own
  background requests, its update and time checks among them, are asked about like any other, so a rule as wide as a
  whole domain lets them out. A `file:` URL is not read
  either way: Chromium refuses it to a page set as content.

  Playwright starts Chromium without its sandbox, as Playwright does by default; `PlaywrightPdfConfig.ChromiumSandbox`
  turns it on. Turn it on wherever the system supports it, and always before `EnableJavaScript` for HTML a caller
  sends: on Windows it works for an ordinary account; on Linux the process must not run as root and the kernel must
  allow user namespaces; in a container, run as a non-root user with a seccomp profile that allows them. Where the
  support is missing the browser does not start and the render fails. Puppeteer always starts Chromium with its
  sandbox, so the same support is needed there.

  ```csharp
  var pdfService = new Regira.Office.PDF.MsPlaywright.PdfManager(new Regira.Office.PDF.MsPlaywright.PlaywrightPdfConfig
  {
      AllowRequest = uri => uri.Scheme == "https" && uri.Host == "cdn.example.com",
      Timeout      = TimeSpan.FromSeconds(60)
  });
  ```

### Gotenberg — HTML→PDF without a browser in the application

`PdfService` posts the HTML to the Chromium route of a [Gotenberg](https://gotenberg.dev) server (MIT, a Docker image
bundling Chromium and LibreOffice). It applies every `HtmlInput` setting as Playwright does: page, margins, header and
footer bands and page numbers are those described above, and backgrounds are left out. Nothing runs or downloads in
the application, and Chromium stays running in the container, so a one-page PDF takes about a tenth of a second once
the server is warm. Pick it for container setups: an application image that must stay slim or may download nothing at
run time, or a deployment that already runs Gotenberg for Word.Gotenberg.

- **Fonts.** Text renders in the fonts installed in the Gotenberg image, not the host's, so a page laid out through
  Playwright on Windows can wrap differently. Web fonts by URL or `data:` URI render alike on every backend.
- **URLs.** An absolute URL in the HTML is fetched from the container, where `localhost` is the container itself, so
  HTML built from user input can make the server request internal addresses. Gotenberg's default deny list,
  `^file:(?!//\/tmp/).*`, refuses every `file:` URL but its own working files. A `--chromium-deny-list` (regular
  expressions matched against every URL Chromium requests) replaces that default, so a pattern of your own keeps the
  `file:` rule. HTML that needs nothing from the network takes `--chromium-deny-list=^(https?://|file:(?!//\/tmp/)).*`.
  For HTML built from user input, also start the server with `--chromium-deny-private-ips`, which refuses every URL
  whose host resolves to a loopback, private or link-local address, cloud metadata (`169.254.169.254`) included; a
  `--chromium-allow-list` match bypasses that check. The flag is in the current `gotenberg/gotenberg:8` image (8.40);
  an older image that does not know it refuses to start, so pull the tag again. Then restrict the container's outbound network. A refused page
  answers `403`; a refused image, frame or stylesheet is left out of the PDF. A pattern such as `^(?!data:).*` also
  refuses the page Gotenberg loads itself, so every conversion answers `403`.
- **Errors.** A refused request throws `HttpRequestException` carrying the status code and Gotenberg's message: `400`
  for settings Chromium refuses (margins that leave no room for content), `503` for a conversion past the server's
  `--api-timeout` (30 seconds by default). Raise that on the server as well as `Timeout` here for large documents: the
  whole HTML, `data:` images included, goes over HTTP on every call.

Start a server and register the service. The hardening flags follow the image's `gotenberg` command; single quotes
keep a shell from reading the `!` and the parentheses of the pattern:

```bash
docker run --rm -p 3000:3000 gotenberg/gotenberg:8
# HTML that needs nothing from the network
docker run --rm -p 3000:3000 gotenberg/gotenberg:8 gotenberg '--chromium-deny-list=^(https?://|file:(?!//\/tmp/)).*'
# HTML built from user input that loads public URLs
docker run --rm -p 3000:3000 gotenberg/gotenberg:8 gotenberg --chromium-deny-private-ips
```

```csharp
using Microsoft.Extensions.DependencyInjection;
using Regira.Office.PDF.Gotenberg.DependencyInjection;

IServiceCollection services = new ServiceCollection();

services.AddGotenbergPdf(o =>
{
    o.BaseUrl = "http://localhost:3000";
    o.Timeout = TimeSpan.FromMinutes(2);
});
```

`AddGotenbergPdf` registers `IHtmlToPdfService` on an `HttpClient` named `ServiceCollectionExtensions.HttpClientName`
— add handlers or resilience through `services.AddHttpClient(ServiceCollectionExtensions.HttpClientName)` — which
keeps its own base address and credentials beside Word.Gotenberg's, even when both point at one server. `Username` and
`Password` send basic authentication, for a server started with `--api-enable-basic-auth`. Without DI, construct
`PdfService` with an `HttpClient` whose `BaseAddress` points at the server.

### SelectPdf — HTML→PDF on Windows, up to five pages

Applies every `HtmlInput` property: page size, orientation, margins, headers, footers. Does not require a browser
installation.

It runs on Windows only: it renders through `System.Drawing.Common`, which throws on other platforms. The free
Community Edition of Select.HtmlToPdf converts only the first five pages' worth of a document, and leaves the rest out
of the PDF without an error or a notice. For longer documents, use the vendor's paid edition or Playwright.

It renders a header or footer as a page of its own, with the browser's default 8px around its body, and shows no page
numbers in it. Every page holds the whole document, clipped to its own part, so text extracted from one page is the
whole document's.

By default it renders HTML as if it came from a caller it does not trust, in the page, the header and the footer
alike: scripts and plugins do not run, `file:` URLs do not load, and a part that takes longer than 15 seconds to load
fails the conversion. Web URLs do load, fetched from the host it runs on, internal addresses and cloud metadata
(`169.254.169.254`) included, so HTML built from user input needs its URLs removed or checked, or a host whose
outbound network is restricted.

For HTML the application trusts, such as its own templates, a `SelectPdfConfig` runs scripts, loads `file:` URLs or
waits longer; plugins stay off. Never pass it for HTML a caller sends:

```csharp
using Regira.Office.PDF.SelectPdf;

var pdfService = new PdfManager(new SelectPdfConfig
{
    EnableJavaScript = true,
    AllowLocalFileAccess = true,
    MaxPageLoadTime = TimeSpan.FromSeconds(30)
});
```

With dependency injection, `PdfManager` takes the `SelectPdfConfig` registered beside it, and the defaults when none
is. `MaxPageLoadTime` does not stop a script that keeps running: with scripts on, one that never ends holds the
conversion. Its WebKit engine is an old one: for a page that depends on its scripts, use Playwright, Puppeteer or
Gotenberg, which run a current Chromium.

### MiniPdf — Word, Excel and PowerPoint to PDF

`PdfService` implements `IDocumentToPdfService` with [MiniPdf](https://github.com/mini-software/MiniPdf): it
converts `.docx`, `.xlsx` and `.pptx` in-process, with no Office installation, server, browser or licence. MiniPdf
lays documents out itself, so a complex layout comes out less faithful than through LibreOffice or Word; for a Word
document that must match Word's layout, convert it with a Word backend's `IWordConverter`.

It applies the `DocumentInput` settings per source format:

| Source | Takes | Throws `NotSupportedException` for |
|--------|-------|-------------------------------------|
| `.docx` | `Format` (with or without `Orientation`), `Margins` | `Orientation` without `Format` — MiniPdf replaces the page size as a whole |
| `.xlsx` | `Orientation` | `Format`, `Margins` |
| `.pptx` | — (a slide keeps the presentation's slide size) | `Format`, `Orientation`, `Margins` |

Any other source — `.doc`, `.xls`, `.odt`, `.rtf`, a PDF — throws `NotSupportedException`. The format is read from
the package's parts, not from the file name or content type. Every visible sheet of a workbook is rendered, in order.
`PdfService` applies no fit-to-width: unless the workbook's own page setup scales a sheet to one page wide (Excel's
*Scale to Fit*, width 1 page), columns past the page width print on further pages, and the sheet name is not printed.
For a wide sheet, use `Orientation = PageOrientation.Landscape`, fewer or narrower columns, or a `.docx` table.

A `.docx`, `.xlsx` or `.pptx` is a zip package. Before converting, `PdfService` reads it through once, held to
`ArchiveLimits` (`Regira.IO.Compression`, `ArchiveLimits.InMemory` unless given): at most 10,000 entries, 1 GiB a
part and 512 MiB in all, and at most 100 times the compressed size for a part past 1 MiB and for the package as a
whole; parts that share their compressed bytes are refused. Past one it throws `InvalidDataException` naming the limit;
`new PdfService(limits)` takes other limits. MiniPdf then reads each part whole into memory, so for uploads cap the
file's size as well.

Text renders in the host's system fonts. On a host with few — a container — register TrueType fonts once at
startup; the registration holds for the whole process:

<!-- no-compile -->
```csharp
MiniSoftware.MiniPdf.RegisterFont("NotoSans", File.ReadAllBytes("Fonts/NotoSans-Regular.ttf"));
```

### PdfPig — recommended for PDF operations

`PdfService` implements `IPdfService`: merge, split, page removal, text extraction, and images↔PDF. Merging,
splitting, text and images→PDF run on [PdfPig](https://github.com/UglyToad/PdfPig), which is fully managed; page
images render through [PDFtoImage](https://github.com/sungaila/PDFtoImage) over PDFium, which ships native binaries
for Windows, Linux and macOS (x64 and arm64). Both are free for commercial use (Apache-2.0 and MIT). The constructor
takes an `IImageService`, which reads the images going into a PDF and produces the page images coming out of one.

```csharp
IImageService imageService = new Regira.Drawing.SkiaSharp.Services.ImageService();
var pdf = new Regira.Office.PDF.PdfPig.PdfService(imageService);
```

- **Images → PDF.** Each image gets a page of its own, of the input's `Format` and `Orientation` (A4 portrait by
  default). The image is centred horizontally between the `Margins` and starts at the top margin, at one pixel per
  `DPI` unit, scaled down when it does not fit — never up. JPEG and PNG are embedded as they are, any other format as
  PNG.
- **PDF → images.** Annotations and filled-in form fields are drawn, as a PDF viewer shows them.
- **Linux.** The package carries SkiaSharp's dependency-free Linux native library, at the SkiaSharp version
  Regira.Drawing.SkiaSharp uses, so nothing needs installing. An application that adds `SkiaSharp.NativeAssets.Linux`
  itself, as Regira.Drawing.SkiaSharp describes, gets that library instead, which needs `libfontconfig1` on the host.
- **Text.** `GetText` and `GetTextPerPage` read the text in the order the PDF draws it. A scanned page holds images
  and no text, so `RemoveEmptyPages` removes it.
- **Threads.** PDFium is not thread-safe, and a process loads one copy of it. PdfPig and DocNET render one page at a
  time under one lock, `PdfiumLock.Sync` (`Regira.Office.PDF.Utilities`), so both may serve requests at once. Code of
  your own that calls PDFtoImage, Docnet.Core or another PDFium wrapper in the same process takes that lock too, or
  the process can end with an access violation.

### DocNET — deprecated

Implements `IPdfService` on [Docnet.Core](https://www.nuget.org/packages/Docnet.Core), which has had no release since
2.6.0 (2023) and bundles a PDFium build from 2022. PDFium parses every PDF it is given, so an outdated build is a risk
for uploaded files; use PdfPig. Its calls into PDFium hold `PdfiumLock.Sync`, as PdfPig's do. It takes fixes for crashes, data loss and security holes only. `ImagesToPdf` makes each page the size of its image: the image is scaled down to fit
the format's page less its margins, measured in units of `DPI`, and the page takes that many points. Requires
`IImageService` in the constructor.

### Spire — PDF operations + printing

Implements `IPdfMerger`, `IPdfSplitter`, `IPdfToImageService` and `IPdfTextExtractor` — not the full `IPdfService`: there is no `RemovePages`, `ImagesToPdf`, `GetTextPerPage` or `RemoveEmptyPages`, and image conversion is PDF→image only. Also ships `PdfPrinter` for Windows printing with a choice of paper size and orientation.

FreeSpire.PDF is the vendor's free edition. Loading or creating a PDF of more than ten pages throws, a merge whose result passes ten included, and `ToImages` renders only the first three pages, returning blank images for the rest.

## Overview

1. **[Index](README.md)** — Overview, interfaces, models, and implementation notes
1. [Examples](examples.md) — HTML→PDF, Office documents→PDF, merge, split, text extraction, printing
