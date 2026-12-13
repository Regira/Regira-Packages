# Regira.Office.PDF.SelectPdf

HTML→PDF backend for [Regira Office](https://regira.github.io/Regira-Packages/src/Common.Office/), built on [Select.HtmlToPdf.NetCore](https://www.nuget.org/packages/Select.HtmlToPdf.NetCore). `PdfManager` implements `IHtmlToPdfService`. It applies every `HtmlInput` property — page size, orientation, margins, headers and footers — and needs no browser installation.

Two limits decide whether it fits:

- **Windows only.** It renders through `System.Drawing.Common`, which throws on other platforms.
- **Five pages.** The free Community Edition of Select.HtmlToPdf converts only the first five pages' worth of a document. The rest is left out of the PDF, without an error or a notice. A longer document needs the vendor's paid edition or a headless-Chromium backend.

By default it renders HTML as if it came from a caller it does not trust, in the page, the header and the footer alike: scripts and plugins do not run, `file:` URLs do not load, and a part that takes longer than 15 seconds to load fails the conversion. Web URLs do load, fetched from the host it runs on, internal addresses included. Remove or check the URLs of HTML built from user input, or run it on a host whose outbound network is restricted.

For HTML the application trusts, such as its own templates, a `SelectPdfConfig` runs scripts, loads `file:` URLs or waits longer; plugins stay off. Never pass it for HTML a caller sends:

```csharp
using Regira.Office.PDF.SelectPdf;

var pdfService = new PdfManager(new SelectPdfConfig
{
    EnableJavaScript = true,
    AllowLocalFileAccess = true,
    MaxPageLoadTime = TimeSpan.FromSeconds(30)
});
```

With dependency injection, `PdfManager` takes the `SelectPdfConfig` registered beside it, and the defaults when none is. `MaxPageLoadTime` does not stop a script that keeps running: with scripts on, one that never ends holds the conversion. Its WebKit engine is an old one: for a page that depends on its scripts, use the Playwright, Puppeteer or Gotenberg backend, which run a current Chromium.

## Installation

```xml
<PackageReference Include="Regira.Office.PDF.SelectPdf" Version="6.*" />
```

SelectPdf needs its native companion file `Select.Html.dep` beside the application. The package's build targets copy it from the restored Select.HtmlToPdf.NetCore package into the build and publish output; set the MSBuild property `RegiraSelectPdfCopyNativeDep` to `false` to place it yourself.

## Documentation

- [PDF](https://regira.github.io/Regira-Packages/src/Common.Office/docs/pdf/) — `IHtmlToPdfService`, the `HtmlInput` model, and how the HTML→PDF backends compare
- [PDF examples](https://regira.github.io/Regira-Packages/src/Common.Office/docs/pdf/examples.html) — HTML to PDF with a header and footer, and a template-to-PDF pipeline

## License

Apache License 2.0 — this package contains no license validation and no runtime limits. See [LICENSE](https://github.com/Regira/Regira-Packages/blob/main/LICENSE). Regira Entities is commercially licensed, free under the Community terms; see the [licensing overview](https://regira.github.io/Regira-Packages/licensing.html).

The wrapped Select.HtmlToPdf library is licensed separately by its vendor; see its [package page](https://www.nuget.org/packages/Select.HtmlToPdf.NetCore).
