using System.Collections;
using Regira.Serializing.Newtonsoft.Json;
using Regira.Utilities;
using Regira.Web.HTML;

namespace Web.HTML.Testing;

/// <summary>
/// What a value becomes in the markup: <see cref="HtmlTemplateParser"/> encodes by default, writes markup only through
/// <c>{key:raw}</c> or with encoding turned off, and <see cref="StringUtility.Inject(string?, Hashtable?, System.Globalization.CultureInfo?)"/>
/// never encodes. The payloads are the ones a renderer would act on: scripts, remote and local fetches, a refresh and an
/// attribute breakout.
/// </summary>
[TestFixture]
[Parallelizable(ParallelScope.All)]
public class TemplateEncodingTests
{
    private static readonly string[] Payloads =
    [
        "<script>fetch('http://127.0.0.1:9/x')</script>",
        "<img src=\"http://127.0.0.1:9/pixel.png\">",
        "<iframe src=\"file:///C:/Windows/win.ini\"></iframe>",
        "<link rel=\"stylesheet\" href=\"http://127.0.0.1:9/x.css\">",
        "<div style=\"background:url(http://127.0.0.1:9/bg.png)\"></div>",
        "<meta http-equiv=\"refresh\" content=\"0;url=http://169.254.169.254/\">"
    ];

    private static HtmlTemplateParser Parser(bool? encode = null)
    {
        var parser = new HtmlTemplateParser(new JsonSerializer());
        if (encode.HasValue)
        {
            parser.HtmlEncode = encode.Value;
        }
        return parser;
    }

    [TestCaseSource(nameof(Payloads))]
    public async Task By_Default_A_Value_Is_Text_At_The_Top_Level_And_In_A_Block(string payload)
    {
        var html = await Parser().Parse("<p>{v}</p><!--{{rows}}-->\n<li>{v}</li>\n<!--{{/rows}}-->", new { v = payload, rows = new[] { new { v = payload } } });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(html, Does.Contain("&lt;"));
            Assert.That(html.Count(c => c == '<'), Is.EqualTo(4), "only the template's own tags");
        }
    }

    // the compatibility option and the raw syntax write the markup as it is: for templates and values the app trusts
    [TestCaseSource(nameof(Payloads))]
    public async Task Without_Encoding_Or_Through_Raw_A_Value_Is_Markup(string payload)
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(await Parser(encode: false).Parse("<p>{v}</p>", new { v = payload }), Is.EqualTo($"<p>{payload}</p>"));
            Assert.That(await Parser().Parse("<p>{v:raw}</p>", new { v = payload }), Is.EqualTo($"<p>{payload}</p>"));
        }
    }

    [TestCaseSource(nameof(Payloads))]
    public void Inject_Never_Encodes(string payload)
        => Assert.That("<p>{v}</p>".Inject(new Hashtable { ["v"] = payload }), Is.EqualTo($"<p>{payload}</p>"));

    // a quote cannot end a quoted attribute
    [TestCase("x\" onmouseover=\"alert(1)", "x&quot; onmouseover=&quot;alert(1)")]
    [TestCase("x' onmouseover='alert(1)", "x&#x27; onmouseover=&#x27;alert(1)")]
    public async Task A_Value_Cannot_Leave_A_Quoted_Attribute(string value, string expected)
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(await Parser().Parse("<a title=\"{v}\">x</a>", new { v = value }), Is.EqualTo($"<a title=\"{expected}\">x</a>"));
            Assert.That(await Parser().Parse("<a title='{v}'>x</a>", new { v = value }), Is.EqualTo($"<a title='{expected}'>x</a>"));
            Assert.That(await Parser(encode: false).Parse("<a title=\"{v}\">x</a>", new { v = value }), Is.EqualTo($"<a title=\"{value}\">x</a>"));
        }
    }

    // a script URL that alone starts a URL attribute is replaced
    [TestCase("<a href=\"{v}\">x</a>", "javascript:alert(1)")]
    [TestCase("<a href='{v}'>x</a>", " JaVaScRiPt:alert(1)")]
    [TestCase("<a href={v}>x</a>", "\u0001java\tscript:alert(1)")]
    [TestCase("<img src=\"{v}\">", "vbscript:msgbox(1)")]
    [TestCase("<form action=\"{v}\"></form>", "javascript:alert(1)")]
    [TestCase("<button formaction=\"{v}\"></button>", "javascript:alert(1)")]
    [TestCase("<iframe SRC = \"{v}\"></iframe>", "javascript:alert(1)")]
    [TestCase("<svg><a xlink:href=\"{v}\"></a></svg>", "javascript:alert(1)")]
    public async Task A_Script_Url_Starting_A_Url_Attribute_Is_Blocked(string template, string value)
    {
        var html = await Parser().Parse(template, new { v = value });
        var inBlock = await Parser().Parse($"<!--{{{{rows}}}}-->\n{template}\n<!--{{{{/rows}}}}-->", new { rows = new[] { new { v = value } } });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(html, Does.Contain("about:blank#blocked").And.Not.Contain("script:").IgnoreCase);
            Assert.That(inBlock, Does.Contain("about:blank#blocked").And.Not.Contain("script:").IgnoreCase);
        }
    }

    // elsewhere a script URL is text, and other URLs are written, encoded: what they fetch is the renderer's to restrict
    [TestCase("<p>{v}</p>", "javascript:alert(1)", "<p>javascript:alert(1)</p>")]
    [TestCase("<a title=\"{v}\">x</a>", "javascript:alert(1)", "<a title=\"javascript:alert(1)\">x</a>")]
    [TestCase("<a href=\"{v}\">x</a>", "https://example.com/?a=1&b=2", "<a href=\"https://example.com/?a=1&amp;b=2\">x</a>")]
    [TestCase("<img src=\"{v}\">", "data:image/png;base64,AAAA", "<img src=\"data:image/png;base64,AAAA\">")]
    [TestCase("<div style=\"background:url({v})\"></div>", "http://127.0.0.1:9/bg.png", "<div style=\"background:url(http://127.0.0.1:9/bg.png)\"></div>")]
    public async Task Other_Values_In_Attributes_Are_Written_Encoded(string template, string value, string expected)
        => Assert.That(await Parser().Parse(template, new { v = value }), Is.EqualTo(expected));

    [Test]
    public async Task Raw_And_The_Compatibility_Option_Leave_A_Script_Url()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(await Parser().Parse("<a href=\"{v:raw}\">x</a>", new { v = "javascript:alert(1)" }), Is.EqualTo("<a href=\"javascript:alert(1)\">x</a>"));
            Assert.That(await Parser(encode: false).Parse("<a href=\"{v}\">x</a>", new { v = "javascript:alert(1)" }), Is.EqualTo("<a href=\"javascript:alert(1)\">x</a>"));
        }
    }

    [Test]
    public async Task Letters_Of_Any_Script_Stay_As_They_Are()
        => Assert.That(await Parser().Parse("<p>{v}</p>", new { v = "Café Ω 日本" }), Is.EqualTo("<p>Café Ω 日本</p>"));
}
