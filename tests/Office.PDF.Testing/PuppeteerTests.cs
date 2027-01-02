using Office.PDF.Testing.Abstractions;
using PuppeteerSharp;
using Regira.Office.PDF.Puppeteer;

namespace Office.PDF.Testing;

/// <summary>PDF.Puppeteer runs every shared scenario in <see cref="HtmlToPdfTestsBase"/>, in a Chromium it downloads on first use.</summary>
[TestFixture]
[Category("Browser")]
public class PuppeteerTests() : HtmlToPdfTestsBase(new PdfManager(), "Puppeteer")
{
    [OneTimeSetUp]
    public Task WarmUp() => ChromiumWarmUp.Puppeteer();

    // there is no browser to close yet, and no limit on the start, so only the stop ends the process. The launch fails
    // once the process is gone
    [Test]
    public async Task A_Stop_Kills_A_Browser_That_Is_Still_Starting()
    {
        var browser = BrowserThatNeverStarts();
        try
        {
            using var stop = new CancellationTokenSource();
            var launching = PdfManager.Launch(new LaunchOptions { ExecutablePath = browser }, stop.Token);
            await Task.Delay(500);
            Assert.That(launching.IsCompleted, Is.False, "the launch ended before the stop");

            await stop.CancelAsync();

            Assert.That(async () => await launching.WaitAsync(TimeSpan.FromSeconds(20)), Throws.InstanceOf<ProcessException>());
        }
        finally
        {
            File.Delete(browser);
        }
    }

    // such a browser would otherwise fail the start after 30 seconds: the render opens a page of its own
    [Test]
    public async Task A_Browser_Without_A_First_Page_Starts()
    {
        var options = new LaunchOptions { Headless = true, Args = ["--no-startup-window"] };

        await using var browser = await PdfManager.Launch(options, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(25));

        Assert.That(await browser.NewPageAsync(), Is.Not.Null);
    }

    [Test]
    public async Task No_Limit_Of_PuppeteerSharp_Ends_A_Render_Before_Its_Timeout()
    {
        var options = new LaunchOptions { Headless = true };

        await using var browser = await PdfManager.Launch(options, CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(options.Timeout, Is.Zero, "the start");
            Assert.That(options.ProtocolTimeout, Is.Zero, "a command, such as the print");
            Assert.That(browser.DefaultWaitForTimeout, Is.Zero, "a new page");
        }
    }

    // a script that runs on and never says where it listens, as a browser does once it has started
    private static string BrowserThatNeverStarts()
    {
        var path = Path.Combine(Path.GetTempPath(), $"never-starts-{Guid.NewGuid():N}{(OperatingSystem.IsWindows() ? ".cmd" : ".sh")}");
        if (OperatingSystem.IsWindows())
        {
            // short pings, so the one running when the script is killed ends right after it
            File.WriteAllText(path, "@echo off\r\n:wait\r\nping -n 2 127.0.0.1 >nul\r\ngoto wait\r\n");
        }
        else
        {
            File.WriteAllText(path, "#!/bin/sh\nexec sleep 600\n");
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
        return path;
    }
}
