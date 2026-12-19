# Regira.Office.PDF.MsPlaywright

HTML→PDF backend for [Regira Office](https://regira.github.io/Regira-Packages/src/Common.Office/) that renders through headless Chromium with [Microsoft.Playwright](https://www.nuget.org/packages/Microsoft.Playwright), for pages whose CSS needs a browser engine. `PdfManager` (namespace `Regira.Office.PDF.MsPlaywright`) implements `IHtmlToPdfService` and applies every `HtmlInput` setting — page size, orientation, margins, header and footer — on Windows, Linux and macOS, with no page limit. It is the recommended HTML→PDF backend.

## Installation

```xml
<PackageReference Include="Regira.Office.PDF.MsPlaywright" Version="6.*" />
```

Chromium is installed on first use, so the first conversion needs network access and writable disk at run time, or a browser installed in advance.

## What a page may run and load

By default no script runs and the browser connects nowhere: only `data:` URLs load, so give the HTML inline styles and
`data:` images. A render that takes longer than 30 seconds, the browser's start included (its closing afterwards is not), throws `TimeoutException`.
A refused address is never contacted and never rendered: when the page navigates itself and that is seen before
the print ends, the render throws `InvalidOperationException`; when the print ends first, the PDF holds the page's own
content. An `AllowRequest` that throws refuses, as `false` does. For HTML the
application trusts, `PlaywrightPdfConfig` opens this up: `EnableJavaScript`, `AllowRequest` and `Timeout`. Every connection the
browser makes, prefetches, WebSockets and windows the page opens included, goes through a proxy on 127.0.0.1 that asks
`AllowRequest`: an `http:` request by its full URL, each redirect hop again; an `https:` or `wss:` connection by its
host and port. Allow by scheme and host, never every URL, for HTML built from user input. `ChromiumSandbox` turns
Chromium's sandbox on, off by default as Playwright has it: turn it on wherever the system supports it, and always
before `EnableJavaScript` for HTML a caller sends.

```csharp
var pdfService = new PdfManager(new PlaywrightPdfConfig
{
    AllowRequest = uri => uri.Scheme == "https" && uri.Host == "cdn.example.com"
});
```

## Documentation

- [PDF](https://regira.github.io/Regira-Packages/src/Common.Office/docs/pdf/) — `IHtmlToPdfService`, the `HtmlInput` model, and how the headless-Chromium backends place a header and footer

## License

Apache License 2.0 — this package contains no license validation and no runtime limits. See [LICENSE](https://github.com/Regira/Regira-Packages/blob/main/LICENSE). Regira Entities is commercially licensed, free under the Community terms; see the [licensing overview](https://regira.github.io/Regira-Packages/licensing.html).
