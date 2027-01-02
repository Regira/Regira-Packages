using Office.PDF.Testing.Abstractions;
using Regira.Office.PDF.Puppeteer;

namespace Office.PDF.Testing;

/// <summary>PDF.Puppeteer runs every shared scenario in <see cref="HtmlToPdfTestsBase"/>, in a Chromium it downloads on first use.</summary>
[TestFixture]
[Category("Browser")]
public class PuppeteerTests() : HtmlToPdfTestsBase(new PdfManager(), "Puppeteer")
{
    [OneTimeSetUp]
    public Task WarmUp() => ChromiumWarmUp.Puppeteer();

    // the browser's own start limit never ends a render before its Timeout does
    [TestCase(3)]
    [TestCase(30)]
    [TestCase(120)]
    public void The_Browser_May_Start_For_Longer_Than_A_Render_May_Take(int seconds)
        => Assert.That(PdfManager.LaunchTimeout(TimeSpan.FromSeconds(seconds)), Is.GreaterThan(seconds * 1000));

    [Test]
    public void Without_A_Render_Timeout_The_Browsers_Start_Has_No_Limit()
        => Assert.That(PdfManager.LaunchTimeout(Timeout.InfiniteTimeSpan), Is.Zero);
}
