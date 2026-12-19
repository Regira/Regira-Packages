using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Unicode;
using System.Text.RegularExpressions;
using Regira.Serializing.Abstractions;
using Regira.Utilities;
using Regira.Web.HTML.Abstractions;

namespace Regira.Web.HTML;

/// <summary>
/// Replaces <c>{key}</c> and <c>{key:format}</c> tokens with a model's values and repeats a block once per item of a collection.
/// The tokens are found once, in the template's own text, and replaced in a single pass: a value is never read for tokens,
/// so text from the model cannot become a token or a block, whatever <see cref="HtmlEncode"/> is.
/// </summary>
public class HtmlTemplateParser : IHtmlParser
{
    private readonly ISerializer _serializer;
    public Func<string, object?, string> ValueConverter { get; set; }
    /// <summary>
    /// HTML-encodes every text value inserted into a <c>{key}</c> token, at the top level and in blocks, and the output of
    /// <see cref="ValueConverter"/>; <c>{key:raw}</c> writes a value unencoded, for markup the application trusts. Numbers
    /// stay as they are, so a format such as <c>{price:0.00}</c> still applies. On by default; <c>false</c> inserts every
    /// value as it is, as versions before 6.7.1 did. A converter's output is treated as a value, not as markup: a converter
    /// that builds markup (<c>&lt;br&gt;</c> for line breaks) is written with <c>{key:raw}</c>. A value the application
    /// already encoded is encoded again, so pass values unencoded.
    /// <para>
    /// Encoding makes a value text in an element and in a quoted attribute (<c>"</c> and <c>'</c> are encoded) that is not
    /// an event handler (<c>on…</c>), <c>style</c>, <c>srcdoc</c> or a URL, and a value that alone starts an <c>href</c>,
    /// <c>src</c>, <c>action</c>, <c>formaction</c>, <c>poster</c>, <c>background</c>, <c>cite</c>, <c>data</c> or
    /// <c>xlink:href</c> attribute and names a <c>javascript:</c> or <c>vbscript:</c> URL is written as
    /// <c>about:blank#blocked</c>. It does not make a value safe inside <c>&lt;script&gt;</c> or <c>&lt;style&gt;</c>, in
    /// an event-handler attribute, a <c>style</c> attribute or <c>srcdoc</c> (the browser decodes the entities before it
    /// runs or parses them), in an unquoted attribute, or as any other URL: keep tokens out of those places, and check the
    /// scheme (<c>https</c>, <c>mailto</c>) of a value meant for a URL attribute.
    /// </para>
    /// </summary>
    public bool HtmlEncode { get; set; } = true;
    /// <summary>
    /// The largest precision a standard format may ask for, such as the 6 of <c>{rowNr:D6}</c> or the 2 of <c>{price:N2}</c>
    /// (default 50). A token in a block asking for more is a template error, a <see cref="FormatException"/> naming the token.
    /// Custom formats such as <c>0.00</c>, and standard formats without a precision, are not bounded: what they write grows
    /// with the value and the format's own length, and <see cref="MaxOutputLength"/> bounds the total.
    /// </summary>
    public int MaxFormatPrecision { get; set => field = NotNegative(value); } = FormatPrecisionUtility.DefaultMaxPrecision;
    /// <summary>
    /// The most characters one render may write (default 10,000,000). A render that would write more stops with a
    /// <see cref="FormatException"/>: a block repeats its content for every item, so a large collection multiplies the
    /// block's size.
    /// </summary>
    public int MaxOutputLength { get; set => field = NotNegative(value); } = 10_000_000;
    /// <summary>
    /// The most tokens, blocks and block rows one render may fill (default 10,000,000). Each token, each block and each
    /// repetition of a block counts one, also when it writes nothing, so a template that repeats a block over a large
    /// collection, or holds many blocks, is bounded even when its output is empty. A render that would fill more stops
    /// with a <see cref="FormatException"/>. The model is read once per render, whatever the template holds.
    /// </summary>
    public int MaxRenderedItems { get; set => field = NotNegative(value); } = 10_000_000;

    public HtmlTemplateParser(ISerializer serializer, Func<string, object?, string>? valueConverter = null)
    {
        _serializer = serializer;
        ValueConverter = valueConverter ?? ((_, value) => value?.ToString() ?? string.Empty);
    }


    public Task<string> Parse<T>(string html, T model)
    {
        var flatModel = GetFlatDictionary(model);
        var content = ProcessInput(html, flatModel);
        return Task.FromResult(content);
    }


    protected IDictionary<string, object?>? GetFlatDictionary<T>(T model)
    {
        if (model == null)
        {
            return null;
        }
        var json = _serializer.Serialize(model);
        var dic = _serializer.Deserialize<Dictionary<string, object?>>(json)!;
        return DictionaryUtility.Flatten(dic);
    }
    protected string ProcessInput(string htmlContent, IDictionary<string, object?>? paramObj)
    {
        var render = new RenderState(paramObj ?? new Dictionary<string, object?>());
        var pieces = Tokenize(htmlContent);
        var blockNames = pieces.OfType<BlockPiece>().Select(b => b.Name).ToHashSet(StringComparer.Ordinal);
        // one pass over the model: a block's items are its own, grouped under its name for the block to read, and the top
        // level does not write them (a key that only shares the block's name is not one)
        var topLevel = new Dictionary<string, object?>();
        foreach (var p in render.Parameters)
        {
            var dot = p.Key.IndexOf('.');
            var name = dot > 0 ? p.Key[..dot] : null;
            if (name != null && blockNames.Contains(name))
            {
                if (!render.BlockItems.TryGetValue(name, out var items))
                {
                    render.BlockItems[name] = items = [];
                }
                items.Add(new KeyValuePair<string, object?>(p.Key[(dot + 1)..], p.Value));
            }
            else
            {
                topLevel[p.Key] = ValueConverter(p.Key, p.Value);
            }
        }
        render.TopLevel = topLevel;

        foreach (var piece in pieces)
        {
            switch (piece)
            {
                case TextPiece text:
                    Append(render, text.Value);
                    break;
                case TokenPiece token:
                    Count(render);
                    Append(render, Replacement(token, render.TopLevel, null));
                    break;
                case BlockPiece block:
                    RenderBlock(block, render);
                    break;
            }
        }
        return render.Output.ToString();
    }

    private static int NotNegative(int value, [System.Runtime.CompilerServices.CallerMemberName] string? option = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(value, option);
        return value;
    }

    // a block's rows are built once per render, from its own items only, and its content tokenized once, however often
    // the template repeats it; the block itself counts one item where it stands, so a block without rows is bounded too
    private void RenderBlock(BlockPiece block, RenderState render)
    {
        Count(render);
        if (!render.Rows.TryGetValue(block.Name, out var rows))
        {
            rows = BuildRows(render.BlockItems.GetValueOrDefault(block.Name) ?? []);
            render.Rows[block.Name] = rows;
        }
        if (!render.Contents.TryGetValue(block.Content, out var content))
        {
            // a block inside a block's content is not a repetition: its text is written as it is
            content = Tokenize(block.Content).Select(p => p is BlockPiece nested ? new TextPiece(nested.Value) : p).ToList();
            render.Contents[block.Content] = content;
        }
        foreach (var row in rows)
        {
            Count(render);
            foreach (var piece in content)
            {
                if (piece is TokenPiece token)
                {
                    Count(render);
                    Append(render, Replacement(token, render.TopLevel!, row));
                }
                else
                {
                    Append(render, ((TextPiece)piece).Value);
                }
            }
        }
    }

    // items: the block's model entries, each key without the block's name (0.price, 0.lines.1.name, …)
    private static List<Dictionary<string, object?>> BuildRows(List<KeyValuePair<string, object?>> items)
    {
        var blockParameters = items
            .Select(p => new { p.Key, p.Value })
            .GroupBy(p => p.Key.Split('.').First())
            .ToDictionary(g => int.Parse(g.Key), g => g.ToDictionary(x => string.Join(".", x.Key.Split('.').Skip(1)), x => x.Value));
        var rows = new List<Dictionary<string, object?>>(blockParameters.Count);
        for (var i = 0; i < blockParameters.Count; i++)
        {
            var item = blockParameters[i];
            if (!item.ContainsKey("rowNr"))
            {
                item["rowNr"] = i + 1;
            }
            rows.Add(item);
        }
        return rows;
    }

    // one linear pass over a template's own text: each block and each token is found here, never in a value written later.
    // A block opener is matched to the first block closer after it; an opener without one is text, and the scan goes on
    // inside it.
    private static List<Piece> Tokenize(string template)
    {
        var pieces = new List<Piece>();
        var closers = BlockCloser.Matches(template).Select(m => (m.Index, End: m.Index + m.Length)).ToList();
        var closerStarts = closers.Select(c => c.Index).ToList();
        var position = 0;
        var match = TemplateItem.Match(template);
        while (match.Success)
        {
            if (match.Groups["open"].Success)
            {
                // the block holds at least one character between its markers
                var next = closerStarts.BinarySearch(match.Index + match.Length + 1);
                var closer = next < 0 ? ~next : next;
                if (closer >= closers.Count)
                {
                    match = TemplateItem.Match(template, match.Index + 1);
                    continue;
                }
                AddText(pieces, template, position, match.Index);
                var value = template[match.Index..closers[closer].End];
                pieces.Add(new BlockPiece(match.Groups["name"].Value, value, BlockContent(value)));
                position = closers[closer].End;
                match = TemplateItem.Match(template, position);
                continue;
            }
            AddText(pieces, template, position, match.Index);
            var before = template[Math.Max(0, match.Index - 64)..match.Index];
            pieces.Add(new TokenPiece(match.Value, match.Groups["key"].Value, match.Groups["format"].Success ? match.Groups["format"].Value : null,
                UrlAttributeStart.IsMatch(before)));
            position = match.Index + match.Length;
            match = match.NextMatch();
        }
        AddText(pieces, template, position, template.Length);
        return pieces;
    }

    private static void AddText(List<Piece> pieces, string template, int start, int end)
    {
        if (end > start)
        {
            pieces.Add(new TextPiece(template[start..end]));
        }
    }

    // the lines between the block's opening and closing lines
    private static string BlockContent(string block)
    {
        var lines = block.Split(Environment.NewLine.ToCharArray());
        return string.Join(Environment.NewLine, lines.Skip(1).Take(lines.Length - 2)).Trim()
            .Replace(Environment.NewLine + Environment.NewLine, Environment.NewLine);
    }

    // the token as written when no value has its key; in a block, the item's own value first, then the top level's
    private string Replacement(TokenPiece token, IDictionary<string, object?> topLevel, IDictionary<string, object?>? row)
    {
        object? value;
        if (row == null || !row.TryGetValue(token.Key, out value))
        {
            if (!topLevel.TryGetValue(token.Key, out value))
            {
                return token.Value;
            }
        }

        if (token.Format == "raw")
        {
            return value?.ToString() ?? string.Empty;
        }
        if (value is IFormattable formattable)
        {
            return token.Format == null ? formattable.ToString(null, CultureInfo.CurrentCulture) : Format(token.Value, formattable, token.Format);
        }
        var text = value?.ToString() ?? string.Empty;
        if (!HtmlEncode)
        {
            return text;
        }
        return Encode(token.StartsUrlAttribute && IsScriptUrl(text) ? BlockedUrl : text);
    }

    private const string BlockedUrl = "about:blank#blocked";
    // a browser skips leading spaces and control characters, and drops tabs and line breaks anywhere in a URL's scheme
    private static bool IsScriptUrl(string url)
    {
        var scheme = new string(url.TrimStart((char[])[.. Enumerable.Range(0, 33).Select(i => (char)i)]).Where(c => c is not ('\t' or '\n' or '\r')).Take(12).ToArray());
        return scheme.StartsWith("javascript:", StringComparison.OrdinalIgnoreCase) || scheme.StartsWith("vbscript:", StringComparison.OrdinalIgnoreCase);
    }

    private string Format(string token, IFormattable value, string format)
    {
        if (FormatPrecisionUtility.ExceedsMaxPrecision(format, MaxFormatPrecision, out var precision))
        {
            throw new FormatException($"Template token {token} asks for a precision of {precision}, more than {nameof(MaxFormatPrecision)} ({MaxFormatPrecision}).");
        }
        try
        {
            return value.ToString(format, CultureInfo.CurrentCulture);
        }
        catch (FormatException ex)
        {
            throw new FormatException($"Template token {token} has a format that does not apply to its value ({value.GetType().Name}): {ex.Message}", ex);
        }
    }

    private void Count(RenderState render)
    {
        if (++render.Items > MaxRenderedItems)
        {
            throw new FormatException($"The template fills more than {nameof(MaxRenderedItems)} ({MaxRenderedItems:N0} tokens, blocks and block rows).");
        }
    }

    private void Append(RenderState render, string text)
    {
        if (render.Output.Length + (long)text.Length > MaxOutputLength)
        {
            throw new FormatException($"The template writes more than {nameof(MaxOutputLength)} ({MaxOutputLength:N0} characters).");
        }
        render.Output.Append(text);
    }

    // braces too, which HtmlEncoder leaves, so an encoded value reads as text wherever it is copied to; letters of any
    // script stay as they are
    private static readonly HtmlEncoder Encoder = HtmlEncoder.Create(UnicodeRanges.All);
    private static string Encode(string value)
        => Encoder.Encode(value).Replace("{", "&#123;").Replace("}", "&#125;");

    private sealed class RenderState(IDictionary<string, object?> parameters)
    {
        public IDictionary<string, object?> Parameters { get; } = parameters;
        public IDictionary<string, object?>? TopLevel { get; set; }
        public Dictionary<string, List<KeyValuePair<string, object?>>> BlockItems { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, List<Dictionary<string, object?>>> Rows { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, List<Piece>> Contents { get; } = new();
        public StringBuilder Output { get; } = new();
        public long Items { get; set; }
    }

    private abstract record Piece;
    private sealed record TextPiece(string Value) : Piece;
    private sealed record TokenPiece(string Value, string Key, string? Format, bool StartsUrlAttribute) : Piece;
    private sealed record BlockPiece(string Name, string Value, string Content) : Piece;

    // a block opener <!--{{name}}-->, or a token {key} / {key:format}; neither part of a token holds a brace
    private static readonly Regex TemplateItem = new(
        @"(?<open><!--\{\{(?<name>[a-z][a-z|A-Z]*)\}\}-->)|(?<token>\{(?<key>[^{}:]+)(?::(?<format>[^{}]+))?\})",
        RegexOptions.Compiled);
    // the text just before a token that opens a URL attribute's value: href=", src=' or src=
    private static readonly Regex UrlAttributeStart = new(
        @"[\s""'/](?:href|src|action|formaction|poster|background|cite|data|xlink:href)\s*=\s*[""']?$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    // a block closer <!--{{/name}}-->; an opener is closed by the first one after it
    private static readonly Regex BlockCloser = new(@"<!--\{\{\/([a-z][a-z|A-Z]*)\}\}-->", RegexOptions.Compiled);
}
