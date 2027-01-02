# Regira Web AI Agent Instructions
<!-- {% raw %} -->

> Razor-based HTML template rendering plus common web utilities, middleware, and Swagger configuration.

## Projects

| Project | Package | Purpose |
|---|---|---|
| `Common.Web` | `Regira.Web` | Core web utilities, middleware, exception handling |
| `Web.Analytics` | `Regira.Web.Analytics` | Abstract visitor analytics — pluggable capture, enrichment, and storage hooks |
| `Web.Analytics.GeoIP2` | `Regira.Web.Analytics.GeoIP2` | Country/city enrichment from a local MaxMind GeoIP2/GeoLite2 database |
| `Web.HTML.RazorComponents` | `Regira.Web.HTML.RazorComponents` | Razor components (`.razor`) compiled with the app, rendered via ASP.NET Core's `HtmlRenderer` |
| `Web.HTML.RazorEngineCore` | `Regira.Web.HTML.RazorEngineCore` | Razor templates via RazorEngineCore |
| `Web.HTML.RazorLight` | `Regira.Web.HTML.RazorLight` | Razor templates via RazorLight |
| `Web.Swagger` | `Regira.Web.Swagger` | Swagger/OpenAPI JWT & API Key support |

---

## Installation

```bash
# Core web utilities and middleware
dotnet add package Regira.Web

# Visitor analytics (+ optional geolocation)
dotnet add package Regira.Web.Analytics
dotnet add package Regira.Web.Analytics.GeoIP2

# Razor templates (pick one)
dotnet add package Regira.Web.HTML.RazorEngineCore
dotnet add package Regira.Web.HTML.RazorLight

# Razor components compiled with the app
dotnet add package Regira.Web.HTML.RazorComponents

# Swagger JWT + API Key support
dotnet add package Regira.Web.Swagger

```

---

## HTML Template Parsing

### `IHtmlParser`

<!-- no-compile -->
```csharp
Task<string> Parse<T>(string html, T model);
```

All three implementations share this interface.

---

### `HtmlTemplateParser` — simple `{token}` placeholders

Replaces `{key}` tokens with the model's values. The model goes through the `ISerializer` first, so a key is the
serialized name. Give it Regira's Newtonsoft serializer, `Regira.Serializing.Newtonsoft.Json.JsonSerializer` (package
`Regira.Serializing.Newtonsoft`): the parser reads nested objects and collections as the dictionaries and lists it
returns. It camel-cases property names (`Name` → `{name}`, `Customer.Name` → `{customer.name}`), keeps dictionary
keys as written, writes a `bool` as `1` or `0` and leaves nulls out. A token with no value — a missing key, or a null the serializer leaves out — stays in the output as written.

A block repeats its content once for each item of a collection, with that item's keys and a 1-based `{rowNr}`. Its
name is letters only and starts lowercase. A block is not a condition: a `true` flag renders nothing.
`{key:format}` formats a number inside a block; the optional `valueConverter` turns each top-level value into text
(`ToString()` by default) and never sees block values.

```html
<h1>{title}</h1>
<ul>
<!--{{orderLines}}-->
<li>{rowNr}. {title}: {price:0.00}</li>
<!--{{/orderLines}}-->
</ul>
```

Values are HTML-encoded by default, at the top level and in blocks, and so is what `valueConverter` returns: a value
holding `<b>` comes out as text. `{key:raw}` writes a value unencoded, for markup the application itself trusts;
`HtmlEncode = false` writes every value as it is. A converter's output is a value, not markup: a converter that builds
markup (`<br>` for line breaks) is written with `{key:raw}`. A value already encoded is encoded again, so pass values
unencoded. Encoding makes a value text in an element and in a quoted attribute that is not an event handler, `style`,
`srcdoc` or a URL, and a value that alone starts an `href`, `src`, `action`, `formaction`, `poster`, `background`, `cite`, `data` or
`xlink:href` attribute and names a `javascript:` or `vbscript:` URL becomes `about:blank#blocked`. It does not make a
value safe inside `<script>` or `<style>`, in an event-handler (`on…`) attribute, a `style` attribute or `srcdoc` (the
browser decodes the entities before it runs or parses them), in an unquoted attribute, after other text in a URL
attribute, or as a URL in general (an `http:` address in `src` is still fetched by whatever renders the HTML): keep
tokens out of those places, quote every attribute, check the scheme (`https`, `mailto`) of a value meant for a URL
attribute, and let the renderer restrict what it loads.

The tokens and blocks are found once, in the template's own text, and replaced in a single pass: a value is never read
for tokens, so model text holding `{otherKey}`, `{rowNr:D9}` or a block's markers comes out as written, whatever
`HtmlEncode` is. Three options bound what a template can make the parser do; a negative value throws
`ArgumentOutOfRangeException`:

| Option | Default | Over it |
|---|---|---|
| `MaxFormatPrecision` | 50 | A standard format in a block asking for a larger precision (`{rowNr:D999}`, `{price:N80}`) throws a `FormatException` naming the token |
| `MaxOutputLength` | 10,000,000 characters | The render throws a `FormatException`; a block repeats its content for every item, so a large collection multiplies it |
| `MaxRenderedItems` | 10,000,000 tokens, blocks and block rows | The render throws a `FormatException`; a token, a block or a row counts also when it writes nothing, so a block repeated over a large collection, or a template of many blocks, is bounded even when its output is empty. The model is read once per render, whatever the template holds |

A format in a block that does not apply to its value (`{price:Q}`) throws a `FormatException` naming the token too. A
top-level value is text once `valueConverter` has made it so: a format on a top-level token is ignored and the value
written as it is. A colon always starts a token's format, so a model key holding a colon or a brace cannot be reached
from a template; a token whose format holds a brace is not a token and stays as written. The work of a render grows
with the template's length and the model's size: cap the length of a template an end user saves.

<!-- no-compile -->
```csharp
var parser = new HtmlTemplateParser(new Regira.Serializing.Newtonsoft.Json.JsonSerializer());
string html = await parser.Parse(template, order);
```

---

### `RazorEngineCore.RazorTemplateParser` — full Razor syntax

Best for simple templates without layout inheritance. Strips `@model` directives and `Layout` blocks.

Every value a template writes with `@` is HTML-encoded by default, in text and in attribute values, the way RazorLight
does; `@Raw(value)` writes a value unencoded, and `HtmlEncode = false` writes every value as it is. Encoding does not
make a value safe inside `<script>` or `<style>`, in an event-handler (`on…`) attribute, a `style` attribute or
`srcdoc`, in an unquoted attribute, or as a URL.

<!-- no-compile -->
```csharp
IHtmlParser parser = new Regira.Web.HTML.RazorEngineCore.RazorTemplateParser();
string html = await parser.Parse(razorTemplate, model);
```

---

### `RazorLight.RazorTemplateParser` — full Razor syntax

Compiles the `@model` directive as written. Encodes every value a template writes with `@`; `@Raw(value)` writes a
value unencoded. The host project needs `<PreserveCompilationContext>true</PreserveCompilationContext>`: without it
the first `Parse` throws `RazorLightException` (*Can't load metadata reference from the entry assembly*).

<!-- no-compile -->
```csharp
IHtmlParser parser = new Regira.Web.HTML.RazorLight.RazorTemplateParser();
string html = await parser.Parse(razorTemplate, model);
```

---

### Compiled Razor templates

Both Razor parsers compile a template into an assembly that stays loaded until the process exits, and cache it by the template text for the whole process: each distinct template compiles once, whichever parser instance renders it, and later calls only render. Keep the template text fixed and pass the data as the model. Data concatenated into the text makes a new template on every call, which compiles every time and grows memory without bound.

RazorLight's `Options.TemplateKey` is `[Obsolete]`, ignored and removed in v7: a parser renders the template it is given.

**A runtime Razor template is code.** RazorLight and RazorEngineCore compile it as C# and run it in the API process,
with that process's file system, network and configuration; there is no sandbox. Let only trusted administrators edit
one, keep user text in the model (where `@` encodes it), and for templates end users write use `HtmlTemplateParser`
which encodes values, replaces tokens and runs nothing, never reads a value for tokens, and bounds a format's
precision and a render's size and work; cap the length of a template an end user saves. Each edited or previewed version compiles a new
assembly that stays loaded until the process exits. A template that does not compile throws the engine's own exception
(RazorLight's `TemplateCompilationException`, RazorEngineCore's `RazorEngineCompilationException`), which lists each
error with its line.

---

## Razor Components

`Regira.Web.HTML.RazorComponents` renders a Razor component — a `.razor` file compiled with the application — to HTML
with ASP.NET Core's `HtmlRenderer`. It turns a template and a model into HTML as the parsers above do, but it takes a
component type, not template text, so it implements `IHtmlComponentRenderer` rather than `IHtmlParser`. A template is
checked at build time and nothing compiles at runtime. Templates that change without a rebuild — stored in a database
or deployed as files — need RazorLight instead, edited by trusted administrators only: a runtime Razor template runs
as C# in the API (*Compiled Razor templates*). Templates end users edit belong to `HtmlTemplateParser`.

### `IHtmlComponentRenderer`

<!-- no-compile -->
```csharp
Task<string> Render(Type componentType, IDictionary<string, object?>? parameters = null);

// Extensions — HtmlComponentRendererExtensions, in Regira.Web.HTML.Abstractions beside the interface
Task<string> Render<TComponent>(IDictionary<string, object?>? parameters = null) where TComponent : IComponent;
Task<string> Render<TComponent, TModel>(TModel model) where TComponent : IComponent;   // sets the component's Model parameter
```

Each dictionary entry sets the component parameter of that name. The `Type` form serves a template picked at runtime.

### Registration

```csharp
using Regira.Web.HTML.Abstractions;
using Regira.Web.HTML.RazorComponents;

services.AddTransient<IHtmlComponentRenderer, RazorComponentRenderer>();
```

Register it transient. The renderer takes the provider that resolves it, so `@inject` resolves from the request's
scope; as a singleton it holds the root provider, and a scoped service such as a `DbContext` fails. Without DI,
`new RazorComponentRenderer()` renders any component that injects nothing.

### A template

The model is a parameter named `Model`, which `Render<TComponent, TModel>` sets. `Templates/InvoiceTemplate.razor`:

```razor
<h1>Invoice #@Model.Number</h1>
<p>Customer: @Model.CustomerName</p>

@code {
    [Parameter, EditorRequired] public InvoiceDto Model { get; set; } = null!;
}
```

<!-- no-compile -->
```csharp
string html = await renderer.Render<InvoiceTemplate, InvoiceDto>(invoice);
```

A `.cshtml` template ports by replacing `@model InvoiceDto` with the `[Parameter]` property and `@Raw(value)` with
`@((MarkupString)value)`.

### Project setup

The `.razor` files compile in the consuming project, which needs the Razor SDK: `Microsoft.NET.Sdk.Web` has it, and a
worker, console app or class library uses `Microsoft.NET.Sdk.Razor`. A project on the Razor SDK that also holds
`.cshtml` template files for RazorLight or RazorEngineCore sets
`<EnableDefaultRazorGenerateItems>false</EnableDefaultRazorGenerateItems>`, so the SDK leaves them as template text
rather than taking them for MVC views. `PreserveCompilationContext` is not needed for the components; RazorLight
needs it (above).

A component's class is the root namespace plus its folder: `Templates/Mail/Welcome.razor` is
`MyApp.Templates.Mail.Welcome`. `[Parameter]` and `RenderFragment` need no `@using`; the model's namespace and
components in other folders do, so put those in `Templates/_Imports.razor`. The `AddTransient` line is the whole
registration: `AddRazorComponents()` is not needed. A template may start with `<!DOCTYPE html>`.

### Rendering behaviour

- **Encoding.** Values are HTML-encoded. `@((MarkupString)value)` writes markup.
- **Async.** `OnInitializedAsync` and `OnParametersSetAsync` are awaited before the HTML is returned.
- **Components.** Child components and generic components (`@typeparam`) render.
- **Layouts.** `@layout` has no effect. A shared document frame is a component with a `ChildContent` parameter that
  wraps the content.
- **HTML only.** No `NavigationManager`, no event handlers, no render modes, no JavaScript interop.
- **Culture.** The caller's `CurrentCulture`, so `UseRequestLocalization()` applies to the rendered HTML. A reactor, job or
  seeder runs outside a request, in the host's culture: set the culture it should render in around the call.
- **Whitespace.** Whitespace between elements in code blocks is trimmed; `@preservewhitespace true` keeps it.
- **Exceptions** pass through unwrapped: the template's own, and `InvalidOperationException` for a parameter the
  component does not declare or an `@inject` service the provider cannot resolve.
- **Memory.** Each call renders on its own `HtmlRenderer` and disposes it, so nothing is retained between calls.

---

## Template Engine Comparison

| Engine | Class | When to use | HTML-encodes model values |
|---|---|---|---|
| `HtmlTemplateParser` | `Regira.Web.HTML` | Simple token replacement, no Razor; the one for templates end users edit | By default; `{key:raw}` writes markup, `HtmlEncode = false` writes every value as it is |
| `RazorEngineCore` | `Regira.Web.HTML.RazorEngineCore` | Full Razor, no layout support. Templates run as C#: trusted editors only | By default; `@Raw(value)` writes markup, `HtmlEncode = false` writes every value as it is |
| `RazorLight` | `Regira.Web.HTML.RazorLight` | Full Razor, keeps `@model`. Templates run as C#: trusted editors only | Yes; `@Raw(value)` writes markup |
| Razor components | `Regira.Web.HTML.RazorComponents` | Templates that ship with the app: checked at build time, no runtime compiler, no third-party dependency. Not for templates that change without a rebuild | Yes; `@((MarkupString)value)` writes markup |

---

## Common.Web Middleware

### Exceptions and Request Culture

ASP.NET Core's own middleware: `AddProblemDetails()` with `UseExceptionHandler()` for unhandled exceptions, and
`UseRequestLocalization()` for the culture of a request (`?culture=`, a cookie or `Accept-Language`).

```csharp
services.AddProblemDetails();
app.UseExceptionHandler();
app.UseRequestLocalization(options => options
    .SetDefaultCulture("en")
    .AddSupportedCultures("en", "nl-BE")
    .AddSupportedUICultures("en", "nl-BE"));
```

### Central Route Prefix

Extension on `MvcOptions` from **`Regira.Web`** (`using Regira.Web.Routing;`). It prepends the prefix to
**every** controller: an attribute-routed selector is combined with it (`[Route("products")]` →
`api/v1/products`), and a selector with no route model of its own takes the prefix as its route. It
registers at the head of `opts.Conventions` so it runs before conventions that read the finished route. An absolute
template (`/x` or `~/x`, on a controller or an action) is not combined and skips the prefix: write the base into it
(`[HttpPost("/api/v1/shipments/{id}/invoice")]`).

```csharp
services.AddControllers(options =>
    options.UseCentralRoutePrefix(new RouteAttribute("api/v1")));
```

### `TextPlainInputFormatter`

Enables `[FromBody] string` binding for `text/plain` requests.

```csharp
services.AddControllers(options =>
    options.InputFormatters.Insert(0, new TextPlainInputFormatter()));
```

### `ControllerExtensions`, `NamedFileResultExtensions` and `FormFileExtensions`

<!-- no-compile -->
```csharp
return this.File(namedFile, inline: true);              // return INamedFile as download or inline
return namedFile.ToFileResult(httpContext, inline: true); // the same from a minimal-API endpoint, as an IResult
var upload = formFile.ToNamedFile();                    // IFormFile → INamedFile
```

- `File()` and `ToFileResult()` answer 404 for a file without content, and send `X-Content-Type-Options: nosniff` and,
  with every file but a PDF, `Content-Security-Policy: sandbox`, so a file served from the app's origin renders but runs no script, whatever its name or stored type. A PDF
  goes without: a sandbox keeps the browser's PDF viewer from loading. The sandbox is added to a policy the app
  already sent, not put in its place; a middleware that sets `Content-Security-Policy` once the response starts
  (`OnStarting`) must append to the header too, or it replaces the sandbox.
- `ToNamedFile()` sets `ContentType` from the file name's extension (`application/octet-stream` when unknown), never
  from the type the client declared. Restrict uploads by extension where it matters.

### `RequestUtility` — `HttpRequest` extension methods

<!-- no-compile -->
```csharp
string     url     = Request.CurrentUrl();
Uri        baseUrl = Request.GetBaseUrl();
Uri        abs     = Request.GetAbsoluteUrl("/images/logo.png");
Uri?       ref     = Request.GetReferrer();
IPAddress? ip      = Request.GetIPAddress();
```

`GetAbsoluteUrl` throws `ArgumentException` for an input that leads to another scheme or host (`https://…`, `//host`, `/\host`, `\\host`, or a leading space or control character), so it suits a path the app builds, not a return URL taken as is. The scheme and host are the request's: its `Host` header, which the client writes. Limit it with `AllowedHosts` in `appsettings.json` (a list of the app's own host names, not `*`), and behind a proxy take scheme and host from it with `app.UseForwardedHeaders(...)`, trusting only that proxy (`KnownProxies` / `KnownNetworks`).

---

## Web.Swagger

Add JWT Bearer and/or API Key inputs to the Swagger UI:

```csharp
builder.Services.AddSwaggerGen(o =>
{
    JwtAuthenticationExtensions.AddJwtAuthentication(o);
    // or
    ApiKeyAuthenticationExtensions.AddApiKeyAuthentication(o, parameterName: "X-Api-Key");
});
```

The package brings Swashbuckle (`using Regira.Web.Swagger.Security;` for the two extensions). Serve the document and
the UI inside the Development block: `app.UseSwagger(); app.UseSwaggerUI();`.

Display enums as strings in Swagger:

```csharp
builder.Services.AddControllers().DisplayEnumAsString();   // using Regira.Web.Swagger.Extensions;
```

---

## Host config, background tasks, Windows Service

`WebHostOptions` (`UseWebHostOptions`), the background task queue (`UseBackgroundQueue`,
`IBackgroundTaskQueue`, `IBackgroundQueueManager<TTask>`) and `AddWindowsServiceInstaller` ship in
**`Regira.System.Hosting`**, not in this family — `Regira.Web` does not reference it. Read
`get_package(id: "Regira.System", section: "system.instructions")`, or `system.instructions.md`
locally, before wiring any of them.

---

<!-- {% endraw %} -->
