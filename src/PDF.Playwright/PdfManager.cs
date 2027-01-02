using Regira.IO.Abstractions;
using Regira.Office.PDF.Abstractions;
using Regira.Office.PDF.Internal;
using Regira.Office.PDF.Models;
using Microsoft.Playwright;
using Regira.IO.Extensions;
using Regira.Office.MimeTypes;

namespace Regira.Office.PDF.MsPlaywright;

/// <summary>
/// Renders HTML to PDF in headless Chromium. Every <see cref="HtmlInput"/> setting is applied: the page size and
/// orientation, the margins, and the header and footer, which Chromium draws in a band inside the top and bottom margin.
/// What the page may run and load is set by <see cref="PlaywrightPdfConfig"/>: by default no script runs and the browser
/// connects nowhere.
/// </summary>
public class PdfManager(PlaywrightPdfConfig config) : IHtmlToPdfService
{
    private const int MaxRedirects = 10;
    private static readonly SemaphoreSlim InstallLock = new(1, 1);
    private static bool _browserInstalled;
    private readonly PlaywrightPdfConfig _config = config ?? throw new ArgumentNullException(nameof(config));

    /// <summary>With the defaults of <see cref="PlaywrightPdfConfig"/>: no scripts, no requests, 30 seconds.</summary>
    public PdfManager()
        : this(new PlaywrightPdfConfig())
    {
    }

    public async Task<IMemoryFile> Create(HtmlInput template, CancellationToken cancellationToken = default)
    {
        await InstallLock.WaitAsync(cancellationToken);
        try
        {
            if (!_browserInstalled)
            {
                var exitCode = Program.Main(["install", "chromium"]);
                if (exitCode != 0)
                {
                    throw new InvalidOperationException($"Playwright browser installation failed with exit code {exitCode}");
                }
                _browserInstalled = true;
            }
        }
        finally
        {
            InstallLock.Release();
        }

        // the browser's start and the render together, so a browser that does not start in time is stopped as well;
        // closing the browser afterwards is not counted, so an answer the render gave is not turned into a timeout
        using var stop = new CancellationTokenSource();
        var outcome = new TaskCompletionSource<IMemoryFile>(TaskCreationOptions.RunContinuationsAsynchronously);
        var running = LaunchAndRender(template, outcome, stop.Token);
        try
        {
            var pdf = await outcome.Task.WaitAsync(_config.Timeout, cancellationToken);
            await Closed(running, cancellationToken);
            return pdf;
        }
        catch (Exception ex) when (ex is TimeoutException or OperationCanceledException && !outcome.Task.IsCompleted)
        {
            // closes the browser, which ends the render still running; what the render still reports is not waited for
            await stop.CancelAsync();
            _ = running.ContinueWith(t => t.Exception, TaskScheduler.Default);
            _ = outcome.Task.ContinueWith(t => t.Exception, TaskScheduler.Default);
            if (ex is TimeoutException)
            {
                throw new TimeoutException($"The PDF was not rendered within {_config.Timeout}.", ex);
            }
            throw;
        }
        catch
        {
            await Closed(running, cancellationToken);
            throw;
        }
    }

    // waits for the browser to close, as long again as a render may take, or until the caller cancels: either way the
    // outcome already reached stands, and a browser still closing finishes on its own
    private async Task Closed(Task running, CancellationToken cancellationToken)
    {
        try
        {
            await running.WaitAsync(_config.Timeout, cancellationToken);
        }
        catch (Exception ex) when (ex is TimeoutException or OperationCanceledException)
        {
            _ = running.ContinueWith(t => t.Exception, TaskScheduler.Default);
        }
    }

    // sets the outcome as soon as the render has one, then closes the browser
    private async Task LaunchAndRender(HtmlInput template, TaskCompletionSource<IMemoryFile> outcome, CancellationToken stop)
    {
        try
        {
            // every connection the browser makes goes through the gate, which admits only what AllowRequest allows
            await using var gate = ChromiumNetworkGate.Start(_config.AllowRequest);
            using var playwright = await Playwright.CreateAsync();
            await using var browser = await Launch(playwright, new BrowserTypeLaunchOptions
            {
                Headless = true,
                ChromiumSandbox = _config.ChromiumSandbox,
                Args = gate.BrowserArguments()
            }, stop);
            await using var closing = stop.Register(() => _ = browser.CloseAsync());
            stop.ThrowIfCancellationRequested();
            try
            {
                outcome.TrySetResult(await Render(browser, template));
            }
            catch (Exception ex)
            {
                outcome.TrySetException(ex);
            }
        }
        catch (Exception ex)
        {
            // the launch failed, or closing failed after the outcome was set (then this changes nothing)
            outcome.TrySetException(ex);
        }
    }

    // starts the browser; a stop that comes before it has started ends Playwright, since there is no browser to close yet
    internal static async Task<IBrowser> Launch(IPlaywright playwright, BrowserTypeLaunchOptions options, CancellationToken stop)
    {
        // no limit of Playwright's own (3 minutes): the render's Timeout covers the start, and stops it too
        options.Timeout = 0;
        // Playwright's driver asks the browser to close as it ends, and kills it after 30 seconds without an answer; not
        // waited for, so the stop returns at once
        await using (stop.Register(() => _ = Task.Run(playwright.Dispose)))
        {
            return await playwright.Chromium.LaunchAsync(options);
        }
    }

    private async Task<IMemoryFile> Render(IBrowser browser, HtmlInput template)
    {
        var page = await browser.NewPageAsync(new BrowserNewPageOptions { JavaScriptEnabled = _config.EnableJavaScript });
        // no limit of Playwright's own (30 seconds) on a step of the page or a request it makes: the render's Timeout is the
        // limit, and may be infinite
        page.Context.SetDefaultTimeout(0);
        // set once the page navigates itself to an address that is refused: the render ends there, since a page whose
        // navigation was stopped may never finish loading, and would otherwise run into the timeout
        var refused = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        await page.RouteAsync("**/*", route => Route(route, url =>
        {
            if (route.Request.IsNavigationRequest && route.Request.Frame == page.MainFrame)
            {
                refused.TrySetResult(url);
            }
        }));

        var printing = Print(page, template);
        if (await Task.WhenAny(printing, refused.Task) != printing)
        {
            // the browser is closed on the way out, which ends the print still running
            _ = printing.ContinueWith(t => t.Exception, TaskScheduler.Default);
            throw RefusedNavigation(await refused.Task);
        }
        byte[] bytes;
        try
        {
            bytes = await printing;
        }
        catch (PlaywrightException) when (refused.Task.IsCompleted)
        {
            throw RefusedNavigation(refused.Task.Result);
        }
        // a page that navigated itself away gives a blank page or the browser's error page, never the HTML asked for
        if (refused.Task.IsCompleted)
        {
            throw RefusedNavigation(refused.Task.Result);
        }
        return bytes.ToMemoryFile(ContentTypes.PDF);
    }

    private static async Task<byte[]> Print(IPage page, HtmlInput template)
    {
        await page.SetContentAsync(template.HtmlContent ?? string.Empty);
        return await page.PdfAsync(Options(ChromiumPdfLayout.From(template)));
    }

    private static InvalidOperationException RefusedNavigation(string url) =>
        new($"The page navigated itself to {url}, which AllowRequest does not allow: the PDF is not rendered.");

    private static PagePdfOptions Options(ChromiumPdfLayout layout) =>
        new()
        {
            Width = layout.Width,
            Height = layout.Height,
            Margin = new Margin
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

    // Playwright routes only the first request of a redirect chain, so an allowed request is fetched here, its
    // redirects followed one at a time and each hop checked, and the final response handed to the page
    private async Task Route(IRoute route, Action<string> refused)
    {
        try
        {
            var url = route.Request.Url;
            if (!IsAllowed(url))
            {
                refused(url);
                await route.AbortAsync("blockedbyclient");
                return;
            }
            if (url.StartsWith("data:", StringComparison.OrdinalIgnoreCase) || url.StartsWith("about:", StringComparison.OrdinalIgnoreCase))
            {
                await route.ContinueAsync();
                return;
            }
            for (var hop = 0; hop <= MaxRedirects; hop++)
            {
                var response = await route.FetchAsync(new RouteFetchOptions { Url = url, MaxRedirects = 0 });
                if (response.Status is >= 300 and < 400 && response.Headers.TryGetValue("location", out var location))
                {
                    url = new Uri(new Uri(url), location).AbsoluteUri;
                    if (!IsAllowed(url))
                    {
                        refused(url);
                        await route.AbortAsync("blockedbyclient");
                        return;
                    }
                    continue;
                }
                await route.FulfillAsync(new RouteFulfillOptions { Response = response });
                return;
            }
            await route.AbortAsync("failed");
        }
        catch (Exception)
        {
            // the page or the browser closed meanwhile, or the fetch failed: the request ends refused, never left paused
            try
            {
                await route.AbortAsync("failed");
            }
            catch (Exception)
            {
            }
        }
    }

    private bool IsAllowed(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            return false;
        }
        // content the page holds itself, never fetched: a blob: URL is made by the page's own script from what it has
        if (uri.Scheme is "data" or "about" or "blob")
        {
            return true;
        }
        try
        {
            return _config.AllowRequest?.Invoke(uri) == true;
        }
        catch (Exception)
        {
            // a predicate that fails refuses, as the network gate does
            return false;
        }
    }
}
