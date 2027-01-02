using Microsoft.Playwright;
using Office.PDF.Testing.Abstractions;
using Regira.Office.PDF.MsPlaywright;

namespace Office.PDF.Testing;

/// <summary>PDF.MsPlaywright runs every shared scenario in <see cref="HtmlToPdfTestsBase"/>, in a Chromium it installs on first use.</summary>
[TestFixture]
[Category("Browser")]
public class PlaywrightTests() : HtmlToPdfTestsBase(new PdfManager(), "Playwright")
{
    [OneTimeSetUp]
    public Task WarmUp() => ChromiumWarmUp.Playwright();

    // no browser starts within a millisecond, so this fails as soon as Playwright's own limit on the start counts
    [Test]
    public async Task No_Limit_Of_Playwright_Ends_The_Browsers_Start()
    {
        using var playwright = await Playwright.CreateAsync();

        await using var browser = await PdfManager.Launch(playwright, new BrowserTypeLaunchOptions { Headless = true, Timeout = 1 }, CancellationToken.None);

        Assert.That(browser.IsConnected);
    }

    // there is no browser to close yet, and no limit on the start, so only the stop ends it. It takes 30 seconds: as long
    // as Playwright gives a browser to close by itself
    [Test]
    public async Task A_Stop_Ends_A_Browser_That_Is_Still_Starting()
    {
        // a program that runs on and never answers, in the place of the browser
        var options = OperatingSystem.IsWindows()
            ? new BrowserTypeLaunchOptions { ExecutablePath = Path.Combine(Environment.SystemDirectory, "PING.EXE"), Args = ["-n", "600", "127.0.0.1"] }
            : new BrowserTypeLaunchOptions { ExecutablePath = "/bin/sleep", Args = ["600"] };
        options.IgnoreAllDefaultArgs = true;
        using var playwright = await Playwright.CreateAsync();
        using var stop = new CancellationTokenSource();
        var launching = PdfManager.Launch(playwright, options, stop.Token);
        await Task.Delay(2000);
        Assert.That(launching.IsCompleted, Is.False, "the launch ended before the stop");

        await stop.CancelAsync();

        Assert.That(async () => await launching.WaitAsync(TimeSpan.FromSeconds(60)), Throws.InstanceOf<PlaywrightException>());
    }
}
