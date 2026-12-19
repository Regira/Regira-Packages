using RazorEngineCore;
using Regira.Web.HTML.Abstractions;
using System.Collections.Concurrent;
using System.Text.RegularExpressions;

namespace Regira.Web.HTML.RazorEngineCore;

public class RazorTemplateParser(RazorTemplateParser.Options? options) : IHtmlParser
{
    public class Options
    {
        /// <summary>
        /// HTML-encodes every value the template writes with <c>@</c>, as RazorLight does; <c>@Raw(value)</c> writes a value
        /// unencoded, for markup the application trusts. On by default; <c>false</c> writes every value as it is, as versions
        /// before 6.7.1 did. Encoding does not make a value safe inside <c>&lt;script&gt;</c> or <c>&lt;style&gt;</c>, in an
        /// event-handler (<c>on…</c>) attribute, a <c>style</c> attribute or <c>srcdoc</c> (the browser decodes the
        /// entities before it runs or parses them), in an unquoted attribute, or as a URL (<c>javascript:</c>).
        /// </summary>
        public bool HtmlEncode { get; set; } = true;
    }

    // Each compile loads an assembly that is never unloaded: compile each distinct template text once per process, for
    // both modes. GetOrAdd can run its factory on several threads at once, so it only creates the Lazy and one Lazy compiles
    private static readonly ConcurrentDictionary<string, Lazy<Task<IRazorEngineCompiledTemplate<HtmlEncodingTemplateBase>>>> Templates = new();

    public RazorTemplateParser()
        : this(null)
    {
    }

    public async Task<string> Parse<T>(string html, T model)
    {
        var template = await Templates.GetOrAdd(html, text => new(() => new RazorEngine().CompileAsync<HtmlEncodingTemplateBase>(ToTemplateSource(text)))).Value;
        // the typed run leaves an anonymous model as it is, and its members are internal to the caller's assembly
        object? templateModel = model != null && model.IsAnonymous() ? new AnonymousTypeWrapper(model) : model;
        var htmlEncode = options?.HtmlEncode ?? true;
        return await template.RunAsync(instance =>
        {
            instance.Model = templateModel;
            instance.HtmlEncode = htmlEncode;
        });
    }

    private static string ToTemplateSource(string html)
    {
        // RazorEngineCore does not support the @model directive; strip it before compiling
        var templateSource = Regex.Replace(html, @"^\s*@model\s+\S+\s*$", string.Empty, RegexOptions.Multiline);
        // RazorEngineCore has no Layout support; strip @{ Layout = null; } blocks
        return Regex.Replace(templateSource, @"@\{\s*Layout\s*=\s*null\s*;\s*\}", string.Empty);
    }
}
