using System.Text.Encodings.Web;
using Regira.Serializing.Newtonsoft.Json;
using Regira.Web.HTML;
using Web.HTML.Testing.Models;

namespace Web.HTML.Testing;

[TestFixture]
[Parallelizable(ParallelScope.All)]
public class HtmlTemplateParserTests
{
    private const string OrderTemplate = "<h1>{title}</h1>\n<ul>\n<!--{{orderLines}}-->\n<li>{rowNr}. {title}</li>\n<!--{{/orderLines}}-->\n</ul>";

    private static Order CreateOrder(string title, string lineTitle) => new()
    {
        Title = title,
        OrderLines = [new OrderLine { Title = lineTitle, Amount = 2, Price = 10 }, new OrderLine { Title = "Item #2", Amount = 1, Price = 25 }]
    };

    [Test]
    public async Task Tokens_Are_Replaced_By_Serialized_Keys()
    {
        var parser = new HtmlTemplateParser(new JsonSerializer());
        var parsedHtml = await parser.Parse(OrderTemplate, CreateOrder("Order #1", "Item #1"));

        Assert.That(parsedHtml, Is.EqualTo("<h1>Order #1</h1>\n<ul>\n<li>1. Item #1</li><li>2. Item #2</li>\n</ul>"));
    }

    [Test]
    public async Task Token_Without_A_Value_Stays()
    {
        var parser = new HtmlTemplateParser(new JsonSerializer());
        var parsedHtml = await parser.Parse("<p>{title} {id} {missing}</p>", new Order { Title = "Order #1", Id = null });

        Assert.That(parsedHtml, Is.EqualTo("<p>Order #1 {id} {missing}</p>"));
    }

    [Test]
    public async Task Model_Values_Are_Encoded_By_Default()
    {
        var parser = new HtmlTemplateParser(new JsonSerializer());
        var parsedHtml = await parser.Parse(OrderTemplate, CreateOrder("Order <b>#1</b>", "Tea & <i>biscuits</i>"));

        Assert.That(parsedHtml, Is.EqualTo("<h1>Order &lt;b&gt;#1&lt;/b&gt;</h1>\n<ul>\n<li>1. Tea &amp; &lt;i&gt;biscuits&lt;/i&gt;</li><li>2. Item #2</li>\n</ul>"));
    }

    [Test]
    public async Task Without_HtmlEncode_Model_Values_Are_Written_As_They_Are()
    {
        var parser = new HtmlTemplateParser(new JsonSerializer()) { HtmlEncode = false };
        var parsedHtml = await parser.Parse(OrderTemplate, CreateOrder("Order <b>#1</b>", "Tea & <i>biscuits</i>"));

        Assert.That(parsedHtml, Is.EqualTo("<h1>Order <b>#1</b></h1>\n<ul>\n<li>1. Tea & <i>biscuits</i></li><li>2. Item #2</li>\n</ul>"));
    }

    [Test]
    public async Task ValueConverter_Does_Not_Reach_Block_Values()
    {
        var parser = new HtmlTemplateParser(new JsonSerializer(), (_, value) => HtmlEncoder.Default.Encode(value?.ToString() ?? string.Empty)) { HtmlEncode = false };
        var parsedHtml = await parser.Parse(OrderTemplate, CreateOrder("Order <b>#1</b>", "Tea & <i>biscuits</i>"));

        Assert.That(parsedHtml, Is.EqualTo("<h1>Order &lt;b&gt;#1&lt;/b&gt;</h1>\n<ul>\n<li>1. Tea & <i>biscuits</i></li><li>2. Item #2</li>\n</ul>"));
    }

    [Test]
    public async Task HtmlEncode_Encodes_Top_Level_And_Block_Values()
    {
        var parser = new HtmlTemplateParser(new JsonSerializer()) { HtmlEncode = true };
        var parsedHtml = await parser.Parse(OrderTemplate, CreateOrder("Order <b>#1</b>", "Tea & <i>biscuits</i>"));

        Assert.That(parsedHtml, Is.EqualTo("<h1>Order &lt;b&gt;#1&lt;/b&gt;</h1>\n<ul>\n<li>1. Tea &amp; &lt;i&gt;biscuits&lt;/i&gt;</li><li>2. Item #2</li>\n</ul>"));
    }

    [Test]
    public async Task HtmlEncode_Keeps_Number_Formats_In_Blocks()
    {
        var parser = new HtmlTemplateParser(new JsonSerializer()) { HtmlEncode = true };
        var template = "<ul>\n<!--{{orderLines}}-->\n<li>{title}: {price:0.00}</li>\n<!--{{/orderLines}}-->\n</ul>";
        var parsedHtml = await parser.Parse(template, CreateOrder("Order #1", "Tea & biscuits"));

        Assert.That(parsedHtml, Is.EqualTo($"<ul>\n<li>Tea &amp; biscuits: {10m:0.00}</li><li>Item #2: {25m:0.00}</li>\n</ul>"));
    }

    [Test]
    public async Task HtmlEncode_Raw_Writes_Markup()
    {
        var parser = new HtmlTemplateParser(new JsonSerializer()) { HtmlEncode = true };
        var template = "<h1>{title:raw}</h1><p>{title}</p>\n<ul>\n<!--{{orderLines}}-->\n<li>{title:raw}</li>\n<!--{{/orderLines}}-->\n</ul>";
        var parsedHtml = await parser.Parse(template, CreateOrder("Order <b>#1</b>", "Tea & <i>biscuits</i>"));

        Assert.That(parsedHtml, Is.EqualTo("<h1>Order <b>#1</b></h1><p>Order &lt;b&gt;#1&lt;/b&gt;</p>\n<ul>\n<li>Tea & <i>biscuits</i></li><li>Item #2</li>\n</ul>"));
    }

    [Test]
    public async Task HtmlEncode_Block_Value_Cannot_Spell_A_Raw_Token()
    {
        // the block writes its value before the top-level pass fills {title:raw}, so the value must not spell that token
        var parser = new HtmlTemplateParser(new JsonSerializer()) { HtmlEncode = true };
        var parsedHtml = await parser.Parse(OrderTemplate, CreateOrder("<img src=x onerror=alert(1)>", "{title:raw}"));

        Assert.Multiple(() =>
        {
            Assert.That(parsedHtml, Does.Not.Contain("<img"));
            Assert.That(parsedHtml, Does.Contain("<li>1. &#123;title:raw&#125;</li>"));
        });
    }

    [Test]
    public async Task HtmlEncode_Raw_Value_Cannot_Spell_A_Token()
    {
        // a raw value goes in as it is, so its own text must not be read as a token that writes another value raw
        var parser = new HtmlTemplateParser(new JsonSerializer()) { HtmlEncode = true };
        var template = "<i>{title:raw}</i>\n<ul>\n<!--{{lines}}-->\n<li>{name} {name:raw}</li>\n<!--{{/lines}}-->\n</ul><p>{secret}</p>";
        var parsedHtml = await parser.Parse(template, new
        {
            Title = "<b>T</b>{secret:raw}",
            Secret = "<script>s</script>",
            Lines = new[] { new { Name = "{secret:raw}<img>" } }
        });

        Assert.That(parsedHtml, Is.EqualTo("<i><b>T</b>{secret:raw}</i>\n<ul>\n<li>&#123;secret:raw&#125;&lt;img&gt; {secret:raw}<img></li>\n</ul><p>&lt;script&gt;s&lt;/script&gt;</p>"));
    }

    [Test]
    public async Task HtmlEncode_Value_Cannot_Spell_A_Raw_Placeholder()
    {
        var parser = new HtmlTemplateParser(new JsonSerializer()) { HtmlEncode = true };
        var forged = (char)0xE000 + "0" + (char)0xE001;
        var parsedHtml = await parser.Parse("<p>{title}</p><i>{secret:raw}</i>", new { Title = forged, Secret = "<b>S</b>" });

        Assert.That(parsedHtml, Is.EqualTo("<p>&#xE000;0&#xE001;</p><i><b>S</b></i>"));
    }

    [Test]
    public async Task HtmlEncode_Encodes_ValueConverter_Output()
    {
        var parser = new HtmlTemplateParser(new JsonSerializer(), (_, value) => $"<em>{value}</em>") { HtmlEncode = true };
        var parsedHtml = await parser.Parse("<h1>{title}</h1>", new Order { Title = "Order #1" });

        Assert.That(parsedHtml, Is.EqualTo("<h1>&lt;em&gt;Order #1&lt;/em&gt;</h1>"));
    }

    [Test]
    public async Task Raw_Token_Writes_The_Value_When_Encoding_Is_Off()
    {
        var parser = new HtmlTemplateParser(new JsonSerializer());
        var parsedHtml = await parser.Parse("<h1>{title:raw}</h1>", new Order { Title = "Order <b>#1</b>" });

        Assert.That(parsedHtml, Is.EqualTo("<h1>Order <b>#1</b></h1>"));
    }

    private const string LinesBlock = "<ul>\n<!--{{lines}}-->\n<li>{name}|{code}</li>\n<!--{{/lines}}-->\n</ul>";

    [TestCase(false)]
    [TestCase(true)]
    public async Task A_Top_Level_Value_Is_Never_Read_For_Tokens(bool encode)
    {
        var parser = new HtmlTemplateParser(new JsonSerializer()) { HtmlEncode = encode };
        var parsedHtml = await parser.Parse("<p>{a}</p><p>{b}</p><p>{c}</p>", new { A = "x{secret}y", B = "{a}", C = "{n:D30}", Secret = "S3", N = 1 });

        Assert.That(parsedHtml, Is.EqualTo(encode
            ? "<p>x&#123;secret&#125;y</p><p>&#123;a&#125;</p><p>&#123;n:D30&#125;</p>"
            : "<p>x{secret}y</p><p>{a}</p><p>{n:D30}</p>"));
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task A_Block_Value_Is_Never_Read_For_Tokens(bool encode)
    {
        // a top-level key, a key of the same item, and a format token: each stays the value's own text
        var parser = new HtmlTemplateParser(new JsonSerializer()) { HtmlEncode = encode };
        var parsedHtml = await parser.Parse(LinesBlock, new
        {
            Secret = "S3",
            Lines = new[] { new { Name = "{secret}", Code = "{name}" }, new { Name = "{rowNr:D40}", Code = "{code}" } }
        });

        Assert.That(parsedHtml, Is.EqualTo(encode
            ? "<ul>\n<li>&#123;secret&#125;|&#123;name&#125;</li><li>&#123;rowNr:D40&#125;|&#123;code&#125;</li>\n</ul>"
            : "<ul>\n<li>{secret}|{name}</li><li>{rowNr:D40}|{code}</li>\n</ul>"));
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task A_Value_Cannot_Spell_A_Block(bool encode)
    {
        var parser = new HtmlTemplateParser(new JsonSerializer()) { HtmlEncode = encode };
        var template = "<p>{a}</p>\n<!--{{lines}}-->\n<i>{name}</i>\n<!--{{/lines}}-->";
        var parsedHtml = await parser.Parse(template, new { A = "<!--{{lines}}-->\n{name}\n<!--{{/lines}}-->", Lines = new[] { new { Name = "n" } } });

        Assert.That(parsedHtml, Is.EqualTo(encode
            ? "<p>&lt;!--&#123;&#123;lines&#125;&#125;--&gt;&#xA;&#123;name&#125;&#xA;&lt;!--&#123;&#123;/lines&#125;&#125;--&gt;</p>\n<i>n</i>"
            : "<p><!--{{lines}}-->\n{name}\n<!--{{/lines}}--></p>\n<i>n</i>"));
    }

    [Test]
    public async Task A_Block_Token_Without_An_Item_Value_Takes_The_Top_Level_Value()
    {
        var parser = new HtmlTemplateParser(new JsonSerializer());
        var parsedHtml = await parser.Parse("<ul>\n<!--{{lines}}-->\n<li>{name} of {title}</li>\n<!--{{/lines}}-->\n</ul>", new { Title = "T", Lines = new[] { new { Name = "n" } } });

        Assert.That(parsedHtml, Is.EqualTo("<ul>\n<li>n of T</li>\n</ul>"));
    }

    [Test]
    public async Task Keys_That_Prefix_Other_Keys_Are_Matched_Whole()
    {
        var parser = new HtmlTemplateParser(new JsonSerializer());
        var parsedHtml = await parser.Parse("<p>{a}|{ab}|{a.b}</p>", new Dictionary<string, object> { ["a"] = "A", ["ab"] = "AB", ["a.b"] = "AdotB" });

        Assert.That(parsedHtml, Is.EqualTo("<p>A|AB|AdotB</p>"));
    }

    [Test]
    public async Task Raw_Writes_A_Number_As_Its_Text()
    {
        var parser = new HtmlTemplateParser(new JsonSerializer());
        var parsedHtml = await parser.Parse("<!--{{lines}}-->\n<i>{a:raw}|{b:raw}</i>\n<!--{{/lines}}-->", new { Lines = new[] { new { A = 15, B = "<b>" } } });

        Assert.That(parsedHtml, Is.EqualTo("<i>15|<b></i>"));
    }

    [Test]
    public async Task A_Format_Within_The_Precision_Bound_Applies()
    {
        var parser = new HtmlTemplateParser(new JsonSerializer()) { MaxFormatPrecision = 6 };
        var parsedHtml = await parser.Parse("<!--{{lines}}-->\n<i>{rowNr:D6}|{a:X4}</i>\n<!--{{/lines}}-->", new { Lines = new[] { new { A = 255 } } });

        Assert.That(parsedHtml, Is.EqualTo("<i>000001|00FF</i>"));
    }

    [TestCase("{rowNr:D10000}", "10000")]
    [TestCase("{a:N3000}", "3000")]
    [TestCase("{a:D999999999}", "999999999")]
    [TestCase("{a:F99999999999}", "99999999999")]
    public async Task A_Format_Over_The_Precision_Bound_Is_A_Template_Error(string token, string precision)
    {
        var parser = new HtmlTemplateParser(new JsonSerializer());
        var template = $"<ul>\n<!--{{{{lines}}}}-->\n<li>{token}</li>\n<!--{{{{/lines}}}}-->\n</ul>";

        var ex = await Assert.ThrowsAsync<FormatException>(() => parser.Parse(template, new { Lines = new[] { new { A = 1 } } }));
        Assert.That(ex!.Message, Does.Contain(token).And.Contain(precision).And.Contain(nameof(HtmlTemplateParser.MaxFormatPrecision)));
    }

    [Test]
    public async Task A_Format_That_Does_Not_Apply_Names_The_Token()
    {
        var parser = new HtmlTemplateParser(new JsonSerializer());

        var ex = await Assert.ThrowsAsync<FormatException>(() => parser.Parse("<!--{{lines}}-->\n<i>{a:Q}</i>\n<!--{{/lines}}-->", new { Lines = new[] { new { A = 1 } } }));
        Assert.That(ex!.Message, Does.Contain("{a:Q}"));
    }

    [Test]
    public async Task A_Token_With_A_Brace_In_Its_Format_Stays_As_Written()
    {
        var parser = new HtmlTemplateParser(new JsonSerializer());
        var parsedHtml = await parser.Parse("<p>{n:0{0}}</p>", new { N = 5 });

        Assert.That(parsedHtml, Is.EqualTo("<p>{n:0{0}}</p>"));
    }

    [Test]
    public async Task A_Render_Over_The_Output_Bound_Is_Refused()
    {
        var parser = new HtmlTemplateParser(new JsonSerializer()) { MaxOutputLength = 1000 };
        var model = new { Lines = Enumerable.Range(0, 300).Select(i => new { A = i }).ToArray() };

        var ex = await Assert.ThrowsAsync<FormatException>(() => parser.Parse("<!--{{lines}}-->\n<i>{a}</i>\n<!--{{/lines}}-->", model));
        Assert.That(ex!.Message, Does.Contain(nameof(HtmlTemplateParser.MaxOutputLength)));

        parser.MaxOutputLength = 10_000;
        var parsedHtml = await parser.Parse("<!--{{lines}}-->\n<i>{a}</i>\n<!--{{/lines}}-->", model);
        Assert.That(parsedHtml, Does.StartWith("<i>0</i><i>1</i>").And.EndWith("<i>299</i>"));
    }

    public class Node { public string? Name { get; set; } public Node? Child { get; set; } }

    [Test]
    public async Task A_Model_Graph_Is_Bounded_By_The_Serializer()
    {
        var parser = new HtmlTemplateParser(new JsonSerializer());
        var cycle = new Node { Name = "c" };
        cycle.Child = cycle;
        Assert.That(await parser.Parse("<p>{name}</p>", cycle), Is.EqualTo("<p>c</p>"));

        var deep = new Node { Name = "0" };
        var current = deep;
        for (var i = 1; i < 200; i++)
        {
            current.Child = new Node { Name = $"{i}" };
            current = current.Child;
        }
        await Assert.ThrowsAsync<Newtonsoft.Json.JsonReaderException>(() => parser.Parse("<p>{name}</p>", deep));
    }

    // ---- the cost of a render: every token and every block row counts against MaxRenderedItems, also when it writes nothing

    private const string EmptyLines = "<!--{{lines}}-->\n\n<!--{{/lines}}-->";
    private static object Rows(int count) => new { Lines = Enumerable.Range(0, count).Select(i => new { A = i, B = "" }).ToArray() };

    [Test]
    public async Task A_Repeated_Block_Counts_Every_Row_Even_When_It_Writes_Nothing()
    {
        // 10 occurrences of an empty block over 2,000 rows fill exactly 20,000 rows, plus the 10 blocks themselves
        var parser = new HtmlTemplateParser(new JsonSerializer()) { MaxRenderedItems = 20_010 };
        Assert.That(await parser.Parse(string.Concat(Enumerable.Repeat(EmptyLines, 10)), Rows(2000)), Is.Empty);

        var ex = await Assert.ThrowsAsync<FormatException>(() => parser.Parse(string.Concat(Enumerable.Repeat(EmptyLines, 11)), Rows(2000)));
        Assert.That(ex!.Message, Does.Contain(nameof(HtmlTemplateParser.MaxRenderedItems)).And.Contain("20"));
    }

    [Test]
    public async Task A_Token_Counts_Even_When_It_Writes_Nothing()
    {
        // 100 rows of one row and three tokens that write nothing, plus the block and one top-level token: 402
        const string template = "{b}<!--{{lines}}-->\n{b}{b}{b}\n<!--{{/lines}}-->";
        var parser = new HtmlTemplateParser(new JsonSerializer()) { MaxRenderedItems = 402 };
        Assert.That(await parser.Parse(template, Rows(100)), Is.EqualTo("{b}"));

        parser.MaxRenderedItems = 401;
        await Assert.ThrowsAsync<FormatException>(() => parser.Parse(template, Rows(100)));
    }

    [Test]
    public void The_Bounds_Refuse_A_Negative_Value()
    {
        var parser = new HtmlTemplateParser(new JsonSerializer());
        Assert.Multiple(() =>
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => parser.MaxFormatPrecision = -1);
            Assert.Throws<ArgumentOutOfRangeException>(() => parser.MaxOutputLength = -1);
            Assert.Throws<ArgumentOutOfRangeException>(() => parser.MaxRenderedItems = -1);
        });
    }

    // ---- what a template means

    [Test]
    public async Task A_Top_Level_Format_Is_Ignored()
    {
        // top-level values go through ValueConverter, which makes them text: only a token in a block is formatted
        var parser = new HtmlTemplateParser(new JsonSerializer());
        Assert.That(await parser.Parse("<p>{n:Q}|{n:N80}|{n:D999999999}|{n:0.00}</p>", new { N = 5 }), Is.EqualTo("<p>5|5|5|5</p>"));
    }

    [Test]
    public async Task Two_Blocks_With_One_Name_Each_Repeat_Their_Own_Content()
    {
        var parser = new HtmlTemplateParser(new JsonSerializer());
        var parsedHtml = await parser.Parse("<!--{{lines}}-->\n<i>{a}</i>\n<!--{{/lines}}--><hr><!--{{lines}}-->\n<b>{rowNr}</b>\n<!--{{/lines}}-->", Rows(2));

        Assert.That(parsedHtml, Is.EqualTo("<i>0</i><i>1</i><hr><b>1</b><b>2</b>"));
    }

    [Test]
    public async Task A_Top_Level_Key_That_Shares_A_Block_Name_Is_Filled()
    {
        var parser = new HtmlTemplateParser(new JsonSerializer());
        var parsedHtml = await parser.Parse("<p>{lines}</p><!--{{lines}}-->\n<i>{a}</i>\n<!--{{/lines}}-->", new { Lines = "scalar" });

        Assert.That(parsedHtml, Is.EqualTo("<p>scalar</p>"));
    }

    [Test]
    public async Task A_Colon_In_A_Token_Starts_Its_Format()
    {
        var parser = new HtmlTemplateParser(new JsonSerializer());
        var parsedHtml = await parser.Parse("<p>{a:b}</p>", new Dictionary<string, object> { ["a:b"] = "AB", ["a"] = "A" });

        Assert.That(parsedHtml, Is.EqualTo("<p>A</p>"));
    }

    [Test]
    public async Task A_Block_Ends_At_The_First_Closer_Whatever_Its_Name()
    {
        var parser = new HtmlTemplateParser(new JsonSerializer());
        var parsedHtml = await parser.Parse("<!--{{lines}}-->\n<i>{a}</i><!--{{inner}}-->{a}\n<!--{{/inner}}-->\n<!--{{/lines}}-->", Rows(1));

        Assert.That(parsedHtml, Is.EqualTo("<i>0</i><!--{{inner}}-->0\n<!--{{/lines}}-->"));
    }

    [Test]
    public async Task A_Block_Opener_Without_A_Closer_Is_Text()
    {
        var parser = new HtmlTemplateParser(new JsonSerializer());
        var parsedHtml = await parser.Parse("<p>{a}</p><!--{{lines}}--><!--{{a}}-->", new { A = 1 });

        Assert.That(parsedHtml, Is.EqualTo("<p>1</p><!--{{lines}}--><!--{1}-->"));
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task ValueConverter_Output_Is_Never_Read_For_Tokens(bool encode)
    {
        var parser = new HtmlTemplateParser(new JsonSerializer(), (key, value) => key == "title" ? "{secret}<!--{{lines}}-->" : $"{value}") { HtmlEncode = encode };
        var parsedHtml = await parser.Parse("<p>{title}</p>", new { Title = "t", Secret = "S" });

        Assert.That(parsedHtml, Is.EqualTo(encode ? "<p>&#123;secret&#125;&lt;!--&#123;&#123;lines&#125;&#125;--&gt;</p>" : "<p>{secret}<!--{{lines}}--></p>"));
    }
}
