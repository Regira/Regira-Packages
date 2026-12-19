using PuppeteerSharp;
using PuppeteerSharp.Media;
using Regira.IO.Abstractions;
using Regira.IO.Extensions;
using Regira.Office.MimeTypes;
using Regira.Office.PDF.Abstractions;
using Regira.Office.PDF.Internal;
using Regira.Office.PDF.Models;

namespace Regira.Office.PDF.Puppeteer;

/// <summary>
/// Renders HTML to PDF in headless Chromium. Every <see cref="HtmlInput"/> setting is applied: the page size and
/// orientation, the margins, and the header and footer, which Chromium draws in a band inside the top and bottom margin.
/// What the page may run and load is set by <see cref="PuppeteerPdfConfig"/>: by default no script runs and the browser
/// connects nowhere.
/// </summary>
public class PdfManager(PuppeteerPdfConfig config) : IHtmlToPdfService
{
    private static readonly SemaphoreSlim DownloadLock = new(1, 1);
    private static volatile bool _browserDownloaded;
    private readonly PuppeteerPdfConfig _config = config ?? throw new ArgumentNullException(nameof(config));

    /// <summary>With the defaults of <see cref="PuppeteerPdfConfig"/>: no scripts, no requests, 30 seconds.</summary>
    public PdfManager()
        : this(new PuppeteerPdfConfig())
    {
    }

    public async Task<IMemoryFile> Create(HtmlInput template, CancellationToken cancellationToken = default)
    {
        // once downloaded, renders no longer queue behind the lock
        if (!_browserDownloaded)
        {
            await DownloadLock.WaitAsync(cancellationToken);
            try
            {
                if (!_browserDownloaded)
                {
                    await new BrowserFetcher().DownloadAsync();
                    _browserDownloaded = true;
                }
            }
            finally
            {
                DownloadLock.Release();
            }
        }

        // the browser's start and the render together, so a browser that does not start in time is stopped as well;
        // closing the browser afterwards is not counted, so an answer the render gave is not turned into a timeout
        using var stop = new CancellationTokenSource();
        var outcome = new TaskCompletionSource<IMemoryFile>(TaskCreationOptions.RunContinuationsAsynchronously);
        var running = LaunchAndRender(template, outcome, stop.Token);
        try
        {
            var pdf = await outcome.Task.WaitAsync(_config.Timeout, cancellationToken);
            await Closed(running);
            return pdf;
        }
        catch (Exception ex) when (ex is TimeoutException or OperationCanceledException && !outcome.Task.IsCompleted)
        {
            // closes the browser, which ends the render still running
            await stop.CancelAsync();
            _ = running.ContinueWith(t => t.Exception, TaskScheduler.Default);
            if (ex is TimeoutException)
            {
                throw new TimeoutException($"The PDF was not rendered within {_config.Timeout}.", ex);
            }
            throw;
        }
        catch
        {
            await Closed(running);
            throw;
        }
    }

    // waits for the browser to close, as long again as a render may take; one that takes longer closes on its own
    private async Task Closed(Task running)
    {
        try
        {
            await running.WaitAsync(_config.Timeout);
        }
        catch (TimeoutException)
        {
            _ = running.ContinueWith(t => t.Exception, TaskScheduler.Default);
        }
    }

    // sets the outcome as soon as the render has one, then closes the page and the browser
    private async Task LaunchAndRender(HtmlInput template, TaskCompletionSource<IMemoryFile> outcome, CancellationToken stop)
    {
        try
        {
            // every connection the browser makes goes through the gate, which admits only what AllowRequest allows
            await using var gate = ChromiumNetworkGate.Start(_config.AllowRequest);
            // Dispose the browser (and page) before returning: PdfStreamAsync buffers the whole PDF
            // into a self-contained MemoryStream, so it stays readable once the browser is gone.
            // Without this, every call leaks a chrome.exe process tree that keeps chrome.dll locked.
            await using var browser = await PuppeteerSharp.Puppeteer.LaunchAsync(new LaunchOptions
            {
                Headless = true,
                Args = gate.BrowserArguments(commandLine: true)
            });
            await using var closing = stop.Register(() => _ = browser.CloseAsync());
            stop.ThrowIfCancellationRequested();
            await Render(browser, template, outcome);
        }
        catch (Exception ex)
        {
            // the launch failed, or closing failed after the outcome was set (then this changes nothing)
            outcome.TrySetException(ex);
        }
    }

    private async Task Render(IBrowser browser, HtmlInput template, TaskCompletionSource<IMemoryFile> outcome)
    {
        await using var page = await browser.NewPageAsync();
        try
        {
            outcome.TrySetResult(await Render(page, template));
        }
        catch (Exception ex)
        {
            outcome.TrySetException(ex);
        }
    }

    private async Task<IMemoryFile> Render(IPage page, HtmlInput template)
    {
        page.DefaultTimeout = (int)Math.Min(int.MaxValue, _config.Timeout.TotalMilliseconds);
        await page.SetJavaScriptEnabledAsync(_config.EnableJavaScript);
        // every request pauses here, each hop of a redirect included, and goes on only when allowed
        await page.SetRequestInterceptionAsync(true);
        // set once the page navigates itself to an address that is refused: the render ends there, since a page whose
        // navigation was stopped may never finish loading, and would otherwise run into the timeout
        var refused = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        page.Request += async (_, e) =>
        {
            try
            {
                if (IsAllowed(e.Request.Url))
                {
                    await e.Request.ContinueAsync();
                }
                else
                {
                    var ownNavigation = e.Request.IsNavigationRequest && e.Request.Frame == page.MainFrame;
                    try
                    {
                        await e.Request.AbortAsync(RequestAbortErrorCode.BlockedByClient);
                    }
                    finally
                    {
                        if (ownNavigation)
                        {
                            refused.TrySetResult(e.Request.Url);
                        }
                    }
                }
            }
            catch (PuppeteerException)
            {
                // the page or the browser closed meanwhile
            }
        };
        // the page asking to navigate itself, reported before any request: Chromium may start that navigation before
        // the content is set or the print begins, and then hand its request to the interception above only late or
        // never, while the step under way waits as well, so the request alone could leave the render to the timeout
        page.Client.MessageReceived += (_, e) =>
        {
            if (e.MessageID == "Page.frameRequestedNavigation"
                && e.MessageData.TryGetProperty("frameId", out var frameId) && frameId.GetString() == page.MainFrame.Id
                && e.MessageData.TryGetProperty("url", out var url) && url.GetString() is { } address
                && !IsAllowed(address))
            {
                refused.TrySetResult(address);
            }
        };

        var printing = Print(page, template);
        if (await Task.WhenAny(printing, refused.Task) != printing)
        {
            // the page is disposed on the way out, which ends the print still running
            _ = printing.ContinueWith(t =>
            {
                if (t.IsCompletedSuccessfully)
                {
                    t.Result.Dispose();
                }
                else
                {
                    _ = t.Exception;
                }
            }, TaskScheduler.Default);
            throw RefusedNavigation(await refused.Task);
        }
        Stream pdfStream;
        try
        {
            pdfStream = await printing;
        }
        catch (PuppeteerException) when (refused.Task.IsCompleted)
        {
            throw RefusedNavigation(refused.Task.Result);
        }
        // a page that navigated itself away gives a blank page or the browser's error page, never the HTML asked for
        if (refused.Task.IsCompleted)
        {
            await pdfStream.DisposeAsync();
            throw RefusedNavigation(refused.Task.Result);
        }

        return pdfStream.ToMemoryFile(ContentTypes.PDF);
    }

    private static async Task<Stream> Print(IPage page, HtmlInput template)
    {
        await page.SetContentAsync(template.HtmlContent ?? string.Empty);
        return await page.PdfStreamAsync(Options(ChromiumPdfLayout.From(template)));
    }

    private static InvalidOperationException RefusedNavigation(string url) =>
        new($"The page navigated itself to {url}, which AllowRequest does not allow: the PDF is not rendered.");

    private static PdfOptions Options(ChromiumPdfLayout layout) =>
        new()
        {
            Width = layout.Width,
            Height = layout.Height,
            MarginOptions = new MarginOptions
            {
                Top = layout.MarginTop,
                Right = layout.MarginRight,
                Bottom = layout.MarginBottom,
                Left = layout.MarginLeft
            },
            DisplayHeaderFooter = layout.DisplayHeaderFooter,
            HeaderTemplate = layout.HeaderTemplate,
            FooterTemplate = layout.FooterTemplate
        };

    private bool IsAllowed(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            return false;
        }
        if (uri.Scheme is "data" or "about")
        {
            return true;
        }
        return _config.AllowRequest?.Invoke(uri) == true;
    }
}
