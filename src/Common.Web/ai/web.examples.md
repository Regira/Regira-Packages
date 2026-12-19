# Web — Example: Invoice Email with Razor Template
<!-- {% raw %} -->

> Context: A billing service renders an HTML invoice email using a Razor template, then sends it. The API answers unhandled exceptions with problem details and uses a central route prefix.

## DI Registration

```csharp
// Program.cs
services.AddSingleton<IHtmlParser>(new Regira.Web.HTML.RazorLight.RazorTemplateParser());

services.AddControllers(options =>
{
    options.UseCentralRoutePrefix(new RouteAttribute("api/v1"));
    options.InputFormatters.Insert(0, new TextPlainInputFormatter());
});

services.AddProblemDetails();
app.UseExceptionHandler();
```

## Render an invoice email body

<!-- no-compile -->
```csharp
// invoice-email.cshtml (Razor template)
// <h2>Invoice #@Model.Number</h2>
// <p>Dear @Model.CustomerName, ...</p>

public async Task<string> RenderInvoiceEmail(Invoice invoice)
    => await _htmlParser.Parse(await File.ReadAllTextAsync("Templates/invoice-email.cshtml"), invoice);
```

## Simple token-based template (no Razor)

<!-- no-compile -->
```csharp
var parser = new HtmlTemplateParser(_jsonSerializer);
string html = await parser.Parse(
    "<p>Hello {name}, your order <strong>{orderNumber}</strong> is confirmed.</p>",
    new { Name = "Alice", OrderNumber = "ORD-0042" });
// a value is never read for tokens; a format in a block over MaxFormatPrecision (50), or a render over
// MaxOutputLength (10,000,000 characters) or MaxRenderedItems (10,000,000 tokens, blocks and rows), throws a FormatException
```

## Background export task (System.Hosting)

The queue ships in `Regira.System.Hosting` — read
`get_package(id: "Regira.System", section: "system.instructions")`, or `system.instructions.md`
locally, for its API. The example below is only the Web-side call.

<!-- no-compile -->
```csharp
[HttpPost("reports/generate")]
public IActionResult StartReport([FromServices] IBackgroundTaskQueue queue)
{
    queue.QueueBackgroundWorkItem(async token =>
    {
        var report = await _reportService.Generate(token);
        await _fileService.Save("reports/latest.xlsx", report.GetBytes()!);
    });
    return Accepted();
}
```

## Return a file from a controller

<!-- no-compile -->
```csharp
[HttpGet("invoices/{id}/download")]
public async Task<IActionResult> Download(int id)
{
    var pdf = await _invoiceService.GetPdf(id);
    return this.File(pdf.ToBinaryFile($"invoice-{id}.pdf"), inline: false);   // an Office IMemoryFile gets its name from ToBinaryFile (Regira.IO.Extensions)
}
```

<!-- {% endraw %} -->
