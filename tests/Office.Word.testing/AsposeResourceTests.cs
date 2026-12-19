using System.Text;
using Aspose.Words;
using Aspose.Words.Drawing;
using Aspose.Words.Loading;
using Regira.IO.Abstractions;
using Regira.IO.Extensions;
using Regira.Office.Models;
using Regira.Office.Word.Aspose;
using Regira.Office.Word.Models;
using AsposeBuilder = Aspose.Words.DocumentBuilder;

namespace Office.Word.testing;

/// <summary>
/// What a document Word.Aspose builds may read from outside the input, through every way in: the HTML of an
/// <c>html_</c> parameter, an HTML or MHTML template, a DOCX, DOC or RTF template with linked pictures and
/// <c>INCLUDEPICTURE</c> or <c>INCLUDETEXT</c> fields; and through every way out: <c>Create</c>, and <c>Convert</c> to
/// DOCX, PDF and HTML. A listener on 127.0.0.1 records every request; a PNG in the temporary folder stands for a local
/// file. No other host is contacted.
/// </summary>
[TestFixture]
[NonParallelizable]
public class AsposeResourceTests
{
    private static readonly byte[] Pixel = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==");
    private RecordingServer _server = null!;
    private string _png = null!;

    [SetUp]
    public void SetUp()
    {
        _server = new RecordingServer();
        _png = Path.Combine(Path.GetTempPath(), $"aspose-resource-{Guid.NewGuid():N}.png");
        File.WriteAllBytes(_png, Pixel);
    }
    [TearDown]
    public void TearDown()
    {
        _server.Dispose();
        File.Delete(_png);
    }

    private string LocalUrl => new Uri(_png).AbsoluteUri;
    private string RemoteHtml => $"<p>BODY</p><img src=\"{_server.BaseUrl}/param.png\" /><img src=\"{_server.BaseUrl}/redirect\" />"
                                + $"<link rel=\"stylesheet\" href=\"{_server.BaseUrl}/param.css\" /><style>@import url('{_server.BaseUrl}/import.css'); "
                                + $"@font-face {{ font-family: x; src: url('{_server.BaseUrl}/font.ttf'); }}</style>";
    private string LocalHtml => $"<p>BODY</p><img src=\"{LocalUrl}\" /><img src=\"{_png}\" />";

    private static WordService Service(Func<Uri, bool>? allow = null)
    {
        var config = AsposeTests.LicenseFromEnvironment();
        config.AllowHtmlResource = allow;
        return new WordService(config);
    }

    public static IEnumerable<FileFormat> Outputs => [FileFormat.Docx, FileFormat.Pdf, FileFormat.Html];

    // the template paragraph an html_ parameter replaces
    private static IMemoryFile ParameterTemplate()
    {
        var doc = new Document();
        new AsposeBuilder(doc).Writeln("{{html_x}}");
        return Save(doc, SaveFormat.Docx);
    }

    [TestCaseSource(nameof(Outputs))]
    public async Task An_Html_Parameter_Loads_Nothing_Through_Any_Output(FileFormat format)
    {
        var input = new WordTemplateInput
        {
            Template = ParameterTemplate(),
            GlobalParameters = new Dictionary<string, object> { ["html_x"] = RemoteHtml + LocalHtml }
        };

        var output = await Service().Convert(input, format);
        var baseline = await Baseline(format);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_server.Paths, Is.Empty);
            AssertNoImageNorLink(output, format, baseline);
        }
    }

    [Test]
    public async Task Create_Leaves_No_Link_To_A_Refused_Resource()
    {
        var input = new WordTemplateInput
        {
            Template = ParameterTemplate(),
            GlobalParameters = new Dictionary<string, object> { ["html_x"] = RemoteHtml + LocalHtml }
        };

        var output = await Service().Create(input);
        var baseline = await Baseline(FileFormat.Docx);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_server.Paths, Is.Empty);
            AssertNoImageNorLink(output, FileFormat.Docx, baseline);
        }
    }

    // an HTML or MHTML template is loaded as HTML: what it names is refused the same way
    [TestCaseSource(nameof(Outputs))]
    public async Task An_Html_Template_Loads_Nothing(FileFormat format)
    {
        var html = $"<html><head><link rel=\"stylesheet\" href=\"{_server.BaseUrl}/template.css\" /></head><body>{RemoteHtml}{LocalHtml}</body></html>";

        var output = await Service().Convert(new WordTemplateInput { Template = Encoding.UTF8.GetBytes(html).ToMemoryFile() }, format);
        var baseline = await Baseline(format);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_server.Paths, Is.Empty);
            AssertNoImageNorLink(output, format, baseline);
        }
    }

    [TestCaseSource(nameof(Outputs))]
    public async Task An_Mhtml_Template_Loads_Nothing(FileFormat format)
    {
        var mhtml = "MIME-Version: 1.0\r\nContent-Type: multipart/related; boundary=\"part\"\r\n\r\n--part\r\n"
                    + "Content-Type: text/html; charset=\"utf-8\"\r\nContent-Location: http://example.invalid/page.html\r\n\r\n"
                    + $"<html><body>{RemoteHtml}{LocalHtml}</body></html>\r\n--part--\r\n";

        var output = await Service().Convert(new WordTemplateInput { Template = Encoding.UTF8.GetBytes(mhtml).ToMemoryFile() }, format);
        var baseline = await Baseline(format);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_server.Paths, Is.Empty);
            AssertNoImageNorLink(output, format, baseline);
        }
    }

    // a Word template that links pictures and includes a picture or a text from an address
    public static IEnumerable<TestCaseData> LinkingTemplates()
    {
        foreach (var template in new[] { SaveFormat.Docx, SaveFormat.Doc, SaveFormat.Rtf })
        {
            foreach (var output in Outputs)
            {
                yield return new TestCaseData(template, output);
            }
        }
    }

    [TestCaseSource(nameof(LinkingTemplates))]
    public async Task A_Word_Template_With_Links_Loads_Nothing(SaveFormat templateFormat, FileFormat format)
    {
        var template = LinkingTemplate(templateFormat);
        _server.Requests.Clear();

        var output = await Service().Convert(new WordTemplateInput { Template = template }, format);
        var baseline = await Baseline(format);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_server.Paths, Is.Empty);
            // the picture that stores its image keeps it, without the link
            AssertNoImageNorLink(output, format, baseline, stored: 1);
        }
    }

    [Test]
    public async Task What_AllowHtmlResource_Allows_Is_Loaded()
    {
        var input = new WordTemplateInput
        {
            Template = ParameterTemplate(),
            GlobalParameters = new Dictionary<string, object> { ["html_x"] = RemoteHtml }
        };

        var output = await Service(uri => uri.Port == _server.Port && uri.AbsolutePath == "/param.png").Convert(input, FileFormat.Docx);
        var baseline = await Baseline(FileFormat.Docx);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_server.Paths.Distinct(), Is.EqualTo(new[] { "/param.png" }));
            Assert.That(ImageCount(output, FileFormat.Docx), Is.EqualTo(baseline + 1));
        }
    }

    [Test]
    public async Task A_Data_Url_Is_Read()
    {
        var input = new WordTemplateInput
        {
            Template = ParameterTemplate(),
            GlobalParameters = new Dictionary<string, object> { ["html_x"] = $"<img src=\"data:image/png;base64,{Convert.ToBase64String(Pixel)}\" />" }
        };

        var output = await Service().Convert(input, FileFormat.Docx);

        Assert.That(ImageCount(output, FileFormat.Docx), Is.EqualTo(await Baseline(FileFormat.Docx) + 1));
    }

    // an IMPORT field, an attached template and a linked OLE object: Word, opening the output, would read each
    [Test]
    public async Task A_Docx_Output_Keeps_No_Other_Link_To_A_Refused_Address()
    {
        var doc = new Document();
        var builder = new AsposeBuilder(doc);
        builder.Writeln("BODY");
        builder.InsertField($"IMPORT \"{_server.BaseUrl}/import.png\"");
        builder.Writeln();
        var linkedDocx = Path.ChangeExtension(_png, ".docx");
        new Document().Save(linkedDocx, SaveFormat.Docx);
        try
        {
            await using var presentation = new MemoryStream(Pixel);
            builder.InsertOleObject(linkedDocx, "Word.Document.12", isLinked: true, asIcon: false, presentation);
        }
        finally
        {
            File.Delete(linkedDocx);
        }
        doc.AttachedTemplate = $"{_server.BaseUrl}/attached.dotm";
        var template = Save(doc, SaveFormat.Docx);
        var templateParts = PartsText(template);
        Assert.That(new[] { "attached.dotm", "import.png", Path.GetFileNameWithoutExtension(_png) }.Where(link => !templateParts.Contains(link)), Is.Empty, "the template does not carry these links");
        Assert.That(templateParts, Does.Contain("Type=\"Link\""), "the OLE object is not linked");
        _server.Requests.Clear();

        var output = await Service().Convert(new WordTemplateInput { Template = template }, FileFormat.Docx);

        var parts = PartsText(output);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(_server.Paths, Is.Empty);
            Assert.That(parts, Does.Not.Contain("attached.dotm"), "the attached template is left");
            Assert.That(parts, Does.Not.Contain("import.png"), "the IMPORT field is left");
            Assert.That(parts, Does.Not.Contain(Path.GetFileNameWithoutExtension(_png)), "the linked OLE object is left");
        }
    }

    // every XML part and relationship of a DOCX, as one text
    private static string PartsText(IMemoryFile docx)
    {
        using var zip = new System.IO.Compression.ZipArchive(new MemoryStream(docx.GetBytes()!), System.IO.Compression.ZipArchiveMode.Read);
        var text = new StringBuilder();
        foreach (var entry in zip.Entries.Where(entry => entry.FullName.EndsWith(".xml") || entry.FullName.EndsWith(".rels")))
        {
            using var reader = new StreamReader(entry.Open());
            text.Append(reader.ReadToEnd());
        }
        return text.ToString();
    }

    private IMemoryFile LinkingTemplate(SaveFormat format)
    {
        var doc = new Document();
        var builder = new AsposeBuilder(doc);
        builder.Writeln("BODY");
        // a picture that only links to an address, one that links to a local file, and one that links and stores
        foreach (var source in new[] { $"{_server.BaseUrl}/linked.png", _png })
        {
            var linked = new Shape(doc, ShapeType.Image) { Width = 10, Height = 10 };
            linked.ImageData.SourceFullName = source;
            builder.InsertNode(linked);
        }
        var stored = builder.InsertImage(Pixel);
        stored.ImageData.SourceFullName = $"{_server.BaseUrl}/stored.png";
        builder.Writeln();
        builder.InsertField($"INCLUDEPICTURE \"{_server.BaseUrl}/includepicture.png\" \\d");
        builder.Writeln();
        builder.InsertField($"INCLUDETEXT \"{_png}\"");
        builder.Writeln();
        builder.InsertField($"INCLUDETEXT \"{_server.BaseUrl}/includetext.docx\"");
        return Save(doc, format);
    }

    private static IMemoryFile Save(Document doc, SaveFormat format)
    {
        // saved without loading anything: the links are written as they are
        doc.ResourceLoadingCallback = new SkipAll();
        using var ms = new MemoryStream();
        doc.Save(ms, format);
        return ms.ToArray().ToMemoryFile();
    }

    private static List<Shape> Shapes(IMemoryFile docx)
    {
        using var stream = new MemoryStream(docx.GetBytes()!);
        var doc = new Document(stream, new LoadOptions { ResourceLoadingCallback = new SkipAll() });
        return doc.GetChildNodes(NodeType.Shape, true).OfType<Shape>().Where(shape => shape.HasImage).ToList();
    }

    // an unlicensed Aspose.Words adds an evaluation watermark, an image of its own: images are counted against the
    // same output of a document that names no resource
    private async Task<int> Baseline(FileFormat format)
    {
        var input = new WordTemplateInput
        {
            Template = ParameterTemplate(),
            GlobalParameters = new Dictionary<string, object> { ["html_x"] = "<p>BODY</p>" }
        };
        return ImageCount(await Service().Convert(input, format), format);
    }

    private static int ImageCount(IMemoryFile output, FileFormat format)
    {
        var bytes = output.GetBytes()!;
        return format switch
        {
            FileFormat.Docx => Shapes(output).Count(shape => shape.ImageData.HasImage),
            FileFormat.Html => Occurrences(Encoding.UTF8.GetString(bytes), "data:image"),
            // an image with transparency is two image objects in a PDF, the image and its soft mask
            _ => Occurrences(Encoding.Latin1.GetString(bytes), "/Subtype /Image") + Occurrences(Encoding.Latin1.GetString(bytes), "/Subtype/Image")
                 - Occurrences(Encoding.Latin1.GetString(bytes), "/SMask ")
        };
    }

    private static int Occurrences(string text, string value)
    {
        var count = 0;
        for (var i = text.IndexOf(value, StringComparison.Ordinal); i >= 0; i = text.IndexOf(value, i + value.Length, StringComparison.Ordinal))
        {
            count++;
        }
        return count;
    }

    private void AssertNoImageNorLink(IMemoryFile output, FileFormat format, int baseline, int stored = 0)
    {
        var bytes = output.GetBytes()!;
        var text = format == FileFormat.Html ? Encoding.UTF8.GetString(bytes) : Encoding.Latin1.GetString(bytes);
        Assert.That(ImageCount(output, format), Is.EqualTo(baseline + stored), "a refused resource was read into the output");
        if (format == FileFormat.Docx)
        {
            Assert.That(Shapes(output).Where(shape => shape.ImageData.IsLink).Select(shape => shape.ImageData.SourceFullName), Is.Empty, "a link to a refused resource is left in the output");
            using var stream = new MemoryStream(bytes);
            var doc = new Document(stream, new LoadOptions { ResourceLoadingCallback = new SkipAll() });
            Assert.That(doc.Range.Fields.Select(field => field.Type), Has.None.AnyOf(Aspose.Words.Fields.FieldType.FieldIncludePicture, Aspose.Words.Fields.FieldType.FieldIncludeText));
        }
        else
        {
            Assert.That(text, Does.Not.Contain("127.0.0.1").And.Not.Contain(Path.GetFileNameWithoutExtension(_png)));
        }
    }

    private sealed class SkipAll : IResourceLoadingCallback
    {
        public ResourceLoadingAction ResourceLoading(ResourceLoadingArgs args) => ResourceLoadingAction.Skip;
    }
}
