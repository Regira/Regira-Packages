namespace Office.Word.testing;

/// <summary>
/// What the HTML of an <c>html_</c> parameter may load when a backend converts it: images and a stylesheet from a
/// listener on 127.0.0.1, one of them a redirect, and an image file from the temporary folder. No other host is
/// contacted.
/// </summary>
[TestFixture]
[NonParallelizable]
public class HtmlParameterResourceTests
{
    private static readonly byte[] Pixel = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==");
    private RecordingServer _server = null!;
    private string _png = null!;

    [SetUp]
    public void SetUp()
    {
        _server = new RecordingServer();
        _png = Path.Combine(Path.GetTempPath(), $"html-param-{Guid.NewGuid():N}.png");
        File.WriteAllBytes(_png, Pixel);
    }
    [TearDown]
    public void TearDown()
    {
        _server.Dispose();
        File.Delete(_png);
    }

    private string Remote => $"<p>BODY</p><img src=\"{_server.BaseUrl}/img.png\" /><img src=\"{_server.BaseUrl}/redirect\" /><link rel=\"stylesheet\" href=\"{_server.BaseUrl}/style.css\" />";
    private string LocalFile => $"<p>BODY</p><img src=\"{new Uri(_png).AbsoluteUri}\" />";
    private const string DataImage = "<p>BODY</p><img src=\"data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==\" />";

    // Word.Aspose: AsposeResourceTests, through every way in and out

    // Spire.Doc has no setting for what its HTML import loads: it requests every address, and follows redirects
    [Test]
    public void Spire_Requests_Every_Address_The_Html_Names()
    {
        new Spire.Doc.Document().AddSection().AddParagraph().AppendHTML(Remote);

        Assert.That(_server.Paths, Is.SupersetOf(new[] { "/img.png", "/redirect", "/secret.png" }));
    }

    // Syncfusion requests no address, but reads a local file the HTML names
    [Test]
    public void Syncfusion_Requests_No_Address_But_Reads_A_Local_File()
    {
        var remote = new Syncfusion.DocIO.DLS.WordDocument();
        remote.EnsureMinimal();
        remote.LastParagraph.AppendHTML(Remote);
        var local = new Syncfusion.DocIO.DLS.WordDocument();
        local.EnsureMinimal();
        local.LastParagraph.AppendHTML(LocalFile);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_server.Paths, Is.Empty);
            Assert.That(local.LastSection.Body.ChildEntities.OfType<Syncfusion.DocIO.DLS.WParagraph>().SelectMany(p => p.ChildEntities.OfType<Syncfusion.DocIO.DLS.WPicture>()).Count(), Is.EqualTo(1));
        }
    }
}
