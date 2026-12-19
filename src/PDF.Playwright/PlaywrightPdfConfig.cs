namespace Regira.Office.PDF.MsPlaywright;

/// <summary>
/// Configuration for <see cref="PdfManager"/>.
/// <para>
/// The defaults treat the HTML as untrusted: no scripts, a browser that connects nowhere (only <c>data:</c> URLs load),
/// and 30 seconds for a render. Open a setting only for HTML the application trusts, such as its own templates, and
/// never for HTML a caller sends: its scripts and URLs would run and load with the network access of the converting
/// process.
/// </para>
/// </summary>
public class PlaywrightPdfConfig
{
    /// <summary>
    /// Runs the page's scripts. <c>false</c> by default. Only for HTML the application trusts: a script keeps a render
    /// busy until <see cref="Timeout"/>, and can reach every address <see cref="AllowRequest"/> allows. Every connection
    /// a script opens still goes through the same gate: a <c>fetch</c>, an <c>XMLHttpRequest</c>, an
    /// <c>EventSource</c>, a WebSocket, a window it opens or a form it posts to one, and WebRTC, which sends no UDP and
    /// reaches only what the gate admits.
    /// </summary>
    public bool EnableJavaScript { get; set; }

    /// <summary>
    /// Decides whether the browser may reach a URL. Every connection the browser makes, for the page, a frame, a
    /// window the page opens, a prefetch or preconnect, a WebSocket or its own background traffic, goes through a proxy
    /// on 127.0.0.1 that lives for the render and asks this: a plain <c>http:</c> request by its full URL, each hop of a
    /// redirect again; a tunnel (<c>https:</c>, <c>wss:</c>, <c>ws:</c>) by its host and port alone, asked as
    /// <c>https://host:port/</c>, as the proxy cannot see inside it. The page's own requests are asked by their full URL
    /// before they leave the page as well. An allowed page request is fetched by Playwright itself, from this process and
    /// outside the proxy, its redirects followed one at a time and each hop asked again, and handed to the page. The
    /// browser resolves no host name itself; the proxy (or, for a page request, Playwright) resolves an allowed one and connects to that address, so allowing a name trusts what it resolves to: allow only names the
    /// application controls. Not set (default), every connection is refused and only <c>data:</c> URLs load. Allow by
    /// scheme and host, such as <c>uri =&gt; uri.Scheme == "https" &amp;&amp; uri.Host == "cdn.example.com"</c>. One that
    /// throws refuses, as <c>false</c> does. <c>data:</c>, <c>about:</c> and <c>blob:</c> URLs hold content the page has
    /// itself: they are never fetched and never asked about. A refused address is never contacted and never rendered:
    /// when the page navigates itself, by a meta refresh or a script, and that is seen before the print ends, the
    /// render throws <see cref="InvalidOperationException"/>; when the print ends first, the PDF holds the page's own
    /// content.
    /// </summary>
    public Func<Uri, bool>? AllowRequest { get; set; }

    /// <summary>
    /// The longest a render may take, the browser's start included; past it the render throws
    /// <see cref="TimeoutException"/> and the browser is closed. 30 seconds by default. The one-time download or
    /// installation of the browser, on the first render of a process, is not counted, nor is closing the browser once
    /// the render has its outcome: that is awaited for up to this long again, or until the caller's cancellation token
    /// is cancelled. Either way the outcome already reached is returned or thrown, and a browser still closing is left to
    /// finish.
    /// </summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Runs Chromium inside its sandbox, which confines a compromised renderer process. <c>false</c> by default, as
    /// Playwright has it: Playwright starts Chromium with <c>--no-sandbox</c> because the sandbox needs support from the
    /// system it runs on. Recommended wherever that support is there, and always before
    /// <see cref="EnableJavaScript"/> is turned on for HTML a caller sends:
    /// <list type="bullet">
    /// <item>Windows: works for an ordinary user account, nothing to set up.</item>
    /// <item>Linux: the process must not run as root, and the kernel must let it create user namespaces (some
    /// distributions restrict them, Ubuntu 23.10 and later through AppArmor).</item>
    /// <item>Containers: run as a non-root user; where the runtime's default seccomp profile blocks user namespaces, give
    /// the container a profile that allows them (Playwright's documentation has one) rather than root or
    /// <c>--no-sandbox</c>.</item>
    /// </list>
    /// Where the support is missing, the browser fails to start, so the render fails rather than run unsandboxed.
    /// </summary>
    public bool ChromiumSandbox { get; set; }
}
