using Regira.Office.PDF.Abstractions;
using Regira.Office.PDF.Models;

namespace Office.PDF.Testing.Abstractions;

/// <summary>
/// Renders one page with each Chromium backend before the first test that uses it, once per run. The first start of a
/// browser just downloaded can take longer than a render may (30 seconds by default), and would fail whichever test
/// comes first.
/// </summary>
public static class ChromiumWarmUp
{
    private const int Attempts = 3;
    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(2);

    private static readonly Lazy<Task> PuppeteerRender = new(() => Render(
        new Regira.Office.PDF.Puppeteer.PdfManager(new Regira.Office.PDF.Puppeteer.PuppeteerPdfConfig { Timeout = Timeout })));
    private static readonly Lazy<Task> PlaywrightRender = new(() => Render(
        new Regira.Office.PDF.MsPlaywright.PdfManager(new Regira.Office.PDF.MsPlaywright.PlaywrightPdfConfig { Timeout = Timeout })));

    public static Task Puppeteer() => PuppeteerRender.Value;
    public static Task Playwright() => PlaywrightRender.Value;

    private static async Task Render(IHtmlToPdfService backend)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                using var pdf = await backend.Create(new HtmlInput { HtmlContent = "<p>WARM-UP</p>" });
                return;
            }
            catch (Exception) when (attempt < Attempts)
            {
                // a start that failed or took too long is tried again: the next one finds the browser's files already read
            }
        }
    }
}
