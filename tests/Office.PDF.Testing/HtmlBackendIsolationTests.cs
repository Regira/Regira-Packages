using Office.PDF.Testing.Abstractions;
using Regira.IO.Extensions;
using Regira.Office.PDF.Abstractions;
using Regira.Office.PDF.Models;
using UglyToad.PdfPig;

namespace Office.PDF.Testing;

/// <summary>
/// What a backend lets a page run and load, recorded by a listener on 127.0.0.1 and a temporary file: no other host is
/// contacted. The page asks for a stylesheet, an image, a CSS background, a frame, a redirect to another path, a
/// <c>file:</c> frame, and runs a script that writes text and makes a request.
/// </summary>
[TestFixture]
[Category("Browser")]
[NonParallelizable]
public class HtmlBackendIsolationTests
{
    public record Settings(bool EnableJavaScript = false, Func<Uri, bool>? AllowRequest = null, TimeSpan? Timeout = null);

    private static IEnumerable<TestCaseData> Chromium()
    {
        yield return new TestCaseData((Func<Settings, IHtmlToPdfService>)(s => new Regira.Office.PDF.Puppeteer.PdfManager(new Regira.Office.PDF.Puppeteer.PuppeteerPdfConfig
        {
            EnableJavaScript = s.EnableJavaScript,
            AllowRequest = s.AllowRequest,
            Timeout = s.Timeout ?? TimeSpan.FromSeconds(30)
        }))).SetArgDisplayNames("Puppeteer");
        yield return new TestCaseData((Func<Settings, IHtmlToPdfService>)(s => new Regira.Office.PDF.MsPlaywright.PdfManager(new Regira.Office.PDF.MsPlaywright.PlaywrightPdfConfig
        {
            EnableJavaScript = s.EnableJavaScript,
            AllowRequest = s.AllowRequest,
            Timeout = s.Timeout ?? TimeSpan.FromSeconds(30)
        }))).SetArgDisplayNames("Playwright");
    }

    private RecordingServer _server = null!;
    private string _file = null!;

    [OneTimeSetUp]
    public async Task WarmUp()
    {
        await ChromiumWarmUp.Puppeteer();
        await ChromiumWarmUp.Playwright();
    }

    [SetUp]
    public void SetUp()
    {
        _server = new RecordingServer();
        _file = Path.Combine(Path.GetTempPath(), $"isolation-{Guid.NewGuid():N}.txt");
        File.WriteAllText(_file, "FILE-READ");
    }
    [TearDown]
    public void TearDown()
    {
        _server.Dispose();
        File.Delete(_file);
    }

    private string Page => $$"""
        <html><head><link rel="stylesheet" href="{{_server.BaseUrl}}/style.css"></head><body>
        <p>BODY</p>
        <img src="{{_server.BaseUrl}}/img.png">
        <div style="background:url({{_server.BaseUrl}}/bg.png);width:10px;height:10px">x</div>
        <iframe src="{{_server.BaseUrl}}/frame"></iframe>
        <iframe src="{{new Uri(_file).AbsoluteUri}}"></iframe>
        <img src="{{_server.BaseUrl}}/redirect">
        <img src="data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==">
        <script>document.body.insertAdjacentHTML('beforeend','<p>SCRIPT-RAN</p>'); fetch('{{_server.BaseUrl}}/script-fetch').catch(function(){});</script>
        </body></html>
        """;

    private async Task<string> Render(IHtmlToPdfService backend, string html)
    {
        using var pdf = await backend.Create(new HtmlInput { HtmlContent = html });
        // a request still on its way when the render ends
        await Task.Delay(300);
        using var doc = PdfDocument.Open(pdf.GetBytes()!);
        return string.Join(" ", doc.GetPages().Select(p => p.Text));
    }

    [TestCaseSource(nameof(Chromium))]
    public async Task By_Default_Nothing_Runs_And_Nothing_Is_Requested(Func<Settings, IHtmlToPdfService> backend)
    {
        var text = await Render(backend(new Settings()), Page);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(text, Does.Contain("BODY"));
            Assert.That(_server.Paths, Is.Empty);
            Assert.That(text, Does.Not.Contain("SCRIPT-RAN").And.Not.Contain("REMOTE-LOADED").And.Not.Contain("CSS-LOADED").And.Not.Contain("FILE-READ"));
        }
    }

    // each hop of a redirect is checked: an allowed address cannot lead the page to one that is not
    [TestCaseSource(nameof(Chromium))]
    public async Task Only_What_AllowRequest_Allows_Is_Requested_Each_Redirect_Hop_Included(Func<Settings, IHtmlToPdfService> backend)
    {
        var allowed = new[] { "/img.png", "/redirect", "/style.css" };
        var text = await Render(backend(new Settings(AllowRequest: uri => uri.Port == _server.Port && allowed.Contains(uri.AbsolutePath))), Page);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_server.Paths, Is.EquivalentTo(allowed));
            Assert.That(text, Does.Contain("CSS-LOADED"));
        }
    }

    [TestCaseSource(nameof(Chromium))]
    public async Task Opened_Up_The_Page_Runs_Its_Script_And_Loads_What_It_Names(Func<Settings, IHtmlToPdfService> backend)
    {
        var text = await Render(backend(new Settings(EnableJavaScript: true, AllowRequest: uri => uri.Port == _server.Port)), Page);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(text, Does.Contain("SCRIPT-RAN").And.Contain("REMOTE-LOADED").And.Contain("CSS-LOADED"));
            Assert.That(_server.Paths, Is.SupersetOf(new[] { "/style.css", "/img.png", "/bg.png", "/frame", "/redirect", "/secret.png", "/script-fetch" }));
        }
    }

    // Chromium itself refuses a file: URL to a page set as content, whatever AllowRequest says
    [TestCaseSource(nameof(Chromium))]
    public async Task A_File_Url_Is_Not_Read_Even_When_Allowed(Func<Settings, IHtmlToPdfService> backend)
    {
        var text = await Render(backend(new Settings(EnableJavaScript: true, AllowRequest: _ => true)), Page);

        Assert.That(text, Does.Not.Contain("FILE-READ"));
    }

    [TestCaseSource(nameof(Chromium))]
    public async Task An_Infinite_Timeout_Renders_The_Page_And_What_It_Loads(Func<Settings, IHtmlToPdfService> backend)
    {
        var text = await Render(backend(new Settings(AllowRequest: uri => uri.Port == _server.Port, Timeout: Timeout.InfiniteTimeSpan)), Page);

        Assert.That(text, Does.Contain("BODY").And.Contain("CSS-LOADED"));
    }

    [TestCaseSource(nameof(Chromium))]
    public async Task A_Render_That_Does_Not_End_Is_Stopped_At_The_Timeout(Func<Settings, IHtmlToPdfService> backend)
    {
        var started = DateTime.UtcNow;

        await Assert.ThrowsAsync<TimeoutException>(() => Render(backend(new Settings(EnableJavaScript: true, Timeout: TimeSpan.FromSeconds(3))), "<p>x</p><script>for(;;){}</script>"));

        Assert.That(DateTime.UtcNow - started, Is.LessThan(TimeSpan.FromSeconds(30)));
    }

    // SelectPdf's defaults run no script and read no file, but it requests every web address the page names, and
    // follows redirects: its default engine has no switch for that
    [Test]
    public async Task SelectPdf_Runs_No_Script_And_Reads_No_File_But_Requests_Every_Address()
    {
        var text = await Render(new Regira.Office.PDF.SelectPdf.PdfManager(), Page);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(text, Does.Not.Contain("SCRIPT-RAN").And.Not.Contain("FILE-READ"));
            Assert.That(_server.Paths, Does.Contain("/img.png").And.Contain("/secret.png"));
        }
    }
}
