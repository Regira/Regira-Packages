# Regira.Web.HTML.RazorEngineCore

Razor template engine for [Regira Web](https://regira.github.io/Regira-Packages/src/Common.Web/), built on [RazorEngineCore](https://www.nuget.org/packages/RazorEngineCore). `RazorTemplateParser` implements `IHtmlParser` and renders a Razor template string with a model to HTML. The engine has no layout support: `@model` directives and `Layout = null` blocks are stripped before compiling, so it suits simple templates without layout inheritance. Compiled templates are cached by their text, so each distinct template compiles once per process. Every value a template writes with `@` is HTML-encoded, as RazorLight does; `@Raw(value)` writes a value unencoded, and `RazorTemplateParser.Options.HtmlEncode = false` writes every value as it is. Encoding does not make a value safe inside `<script>` or `<style>`, in an event-handler (`on…`) attribute, a `style` attribute or `srcdoc` (the browser decodes the entities before it runs or parses them), in an unquoted attribute, or as a URL.

## Installation

```xml
<PackageReference Include="Regira.Web.HTML.RazorEngineCore" Version="6.*" />
```

A template compiles to C# and runs in your process with no sandbox: let only trusted administrators edit one.

## Documentation

- [HTML Template Parsing](https://regira.github.io/Regira-Packages/src/Common.Web/#html-template-parsing) — the shared `IHtmlParser` contract, how the three template engines differ and template caching
- [Examples](https://regira.github.io/Regira-Packages/src/Common.Web/docs/examples.html) — a Razor invoice template rendered through `IHtmlParser`, and HTML-to-PDF

## License

Apache License 2.0 — this package contains no license validation and no runtime limits. See [LICENSE](https://github.com/Regira/Regira-Packages/blob/main/LICENSE). Regira Entities is commercially licensed, free under the Community terms; see the [licensing overview](https://regira.github.io/Regira-Packages/licensing.html).
