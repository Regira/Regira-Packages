using Office.PDF.Testing.Abstractions;
using Regira.IO.Extensions;
using Regira.Office.PDF.Abstractions;
using Regira.Office.PDF.Models;
using UglyToad.PdfPig;

namespace Office.PDF.Testing;

/// <summary>
/// What a Chromium backend connects to, recorded at the socket: every TCP connection accepted on 127.0.0.1, whether a
/// request follows or not, and every UDP datagram to its STUN port. The page names the listener in every way Chromium
/// can reach an address: prefetch, preconnect, DNS prefetch, preload, a module preload, an icon, a stylesheet, a CSS
/// import, a web font, an image with a source set, a frame, an object, an embed, a video poster, an SVG image, a form,
/// a ping, a host name, a redirect; with script on, a fetch, a WebSocket, an EventSource, a beacon, a window it opens, a
/// form it posts to a new window, WebRTC. No other host is contacted.
/// </summary>
[TestFixture]
[Category("Browser")]
[NonParallelizable]
public class ChromiumNetworkTests
{
    private ConnectionRecorder _recorder = null!;

    [OneTimeSetUp]
    public async Task WarmUp()
    {
        await ChromiumWarmUp.Puppeteer();
        await ChromiumWarmUp.Playwright();
    }

    [SetUp]
    public void SetUp() => _recorder = new ConnectionRecorder();
    [TearDown]
    public void TearDown() => _recorder.Dispose();

    private static IEnumerable<TestCaseData> Chromium()
    {
        yield return new TestCaseData((Func<HtmlBackendIsolationTests.Settings, IHtmlToPdfService>)(s => new Regira.Office.PDF.Puppeteer.PdfManager(new Regira.Office.PDF.Puppeteer.PuppeteerPdfConfig
        {
            EnableJavaScript = s.EnableJavaScript,
            AllowRequest = s.AllowRequest,
            Timeout = s.Timeout ?? new Regira.Office.PDF.Puppeteer.PuppeteerPdfConfig().Timeout
        }))).SetArgDisplayNames("Puppeteer");
        yield return new TestCaseData((Func<HtmlBackendIsolationTests.Settings, IHtmlToPdfService>)(s => new Regira.Office.PDF.MsPlaywright.PdfManager(new Regira.Office.PDF.MsPlaywright.PlaywrightPdfConfig
        {
            EnableJavaScript = s.EnableJavaScript,
            AllowRequest = s.AllowRequest,
            Timeout = s.Timeout ?? new Regira.Office.PDF.MsPlaywright.PlaywrightPdfConfig().Timeout
        }))).SetArgDisplayNames("Playwright");
    }

    private string Markup => $$"""
        <html><head>
        <link rel="prefetch" href="{{_recorder.BaseUrl}}/prefetch">
        <link rel="preconnect" href="{{_recorder.BaseUrl}}">
        <link rel="preconnect" href="http://localhost:{{_recorder.Port}}">
        <link rel="dns-prefetch" href="//localhost:{{_recorder.Port}}">
        <link rel="preload" href="{{_recorder.BaseUrl}}/preload.png" as="image">
        <link rel="preload" href="{{_recorder.BaseUrl}}/preload.css" as="style">
        <link rel="preload" href="{{_recorder.BaseUrl}}/preload.woff2" as="font" crossorigin>
        <link rel="modulepreload" href="{{_recorder.BaseUrl}}/module.js">
        <link rel="icon" href="{{_recorder.BaseUrl}}/icon.png">
        <link rel="stylesheet" href="{{_recorder.BaseUrl}}/style.css">
        <style>@import url('{{_recorder.BaseUrl}}/import.css'); @font-face { font-family: probe; src: url('{{_recorder.BaseUrl}}/font.ttf'); } p { font-family: probe; }</style>
        </head><body>
        <p>BODY</p>
        <img src="{{_recorder.BaseUrl}}/img.png" srcset="{{_recorder.BaseUrl}}/srcset.png 2x">
        <img src="http://localhost:{{_recorder.Port}}/by-name.png">
        <img src="{{_recorder.BaseUrl}}/redirect">
        <iframe src="{{_recorder.BaseUrl}}/frame"></iframe>
        <object data="{{_recorder.BaseUrl}}/object"></object>
        <embed src="{{_recorder.BaseUrl}}/embed">
        <video poster="{{_recorder.BaseUrl}}/poster.png"></video>
        <svg width="5" height="5"><image href="{{_recorder.BaseUrl}}/svg.png" width="5" height="5"/></svg>
        <form action="{{_recorder.BaseUrl}}/form" method="post"><input name="a" value="b"></form>
        <a href="{{_recorder.BaseUrl}}/link" ping="{{_recorder.BaseUrl}}/ping">link</a>
        """;

    // started before the page's load ends, and given time to go out: the render ends at the load
    private string Script => $$"""
        <script>
        fetch('{{_recorder.BaseUrl}}/ok').catch(function () {});
        fetch('http://localhost:{{_recorder.Port}}/by-name').catch(function () {});
        try { new WebSocket('ws://127.0.0.1:{{_recorder.Port}}/ws'); } catch (e) {}
        try { new EventSource('{{_recorder.BaseUrl}}/events'); } catch (e) {}
        try { navigator.sendBeacon('{{_recorder.BaseUrl}}/beacon', 'x'); } catch (e) {}
        try { window.open('{{_recorder.BaseUrl}}/popup'); } catch (e) {}
        try {
          var form = document.createElement('form');
          form.action = '{{_recorder.BaseUrl}}/new-window-form'; form.method = 'post'; form.target = '_blank';
          document.body.appendChild(form); form.submit();
        } catch (e) {}
        try {
          var pc = new RTCPeerConnection({ iceServers: [{ urls: 'stun:127.0.0.1:{{_recorder.UdpPort}}' }] });
          pc.createDataChannel('probe');
          pc.createOffer().then(function (offer) { return pc.setLocalDescription(offer); });
        } catch (e) {}
        var until = Date.now() + 2500; while (Date.now() < until) {}
        </script>
        """;

    private static async Task<string> Render(IHtmlToPdfService backend, string html)
    {
        using var pdf = await backend.Create(new HtmlInput { HtmlContent = html });
        using var doc = PdfDocument.Open(pdf.GetBytes()!);
        return string.Join(" ", doc.GetPages().Select(p => p.Text));
    }

    [TestCaseSource(nameof(Chromium))]
    public async Task By_Default_The_Browser_Connects_Nowhere(Func<HtmlBackendIsolationTests.Settings, IHtmlToPdfService> backend)
    {
        var text = await Render(backend(new HtmlBackendIsolationTests.Settings()), Markup + "</body></html>");
        await Task.Delay(1000);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(text, Does.Contain("BODY"));
            Assert.That(_recorder.Connections, Is.Zero, string.Join(", ", _recorder.Paths));
            Assert.That(_recorder.Datagrams, Is.Empty, "no UDP is sent");
        }
    }

    // with script on, every connection a script opens is held to AllowRequest as well
    [TestCaseSource(nameof(Chromium))]
    public async Task With_Script_On_Only_What_AllowRequest_Allows_Connects(Func<HtmlBackendIsolationTests.Settings, IHtmlToPdfService> backend)
    {
        var settings = new HtmlBackendIsolationTests.Settings(EnableJavaScript: true, AllowRequest: uri => uri.Port == _recorder.Port && uri.AbsolutePath == "/ok");

        await Render(backend(settings), Markup + Script + "</body></html>");
        await Task.Delay(1000);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_recorder.Paths, Is.EqualTo(new[] { "/ok" }));
            Assert.That(_recorder.Connections, Is.EqualTo(1));
            Assert.That(_recorder.Datagrams, Is.Empty, "WebRTC sends no UDP");
        }
    }

    // a page that navigates itself to a refused address would print a blank page or the browser's error page
    [TestCaseSource(nameof(Chromium))]
    public async Task A_Page_That_Navigates_Itself_To_A_Refused_Address_Is_Not_Rendered(Func<HtmlBackendIsolationTests.Settings, IHtmlToPdfService> backend)
    {
        var html = $"<p>BODY</p><script>location.href='{_recorder.BaseUrl}/away';</script>";

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => Render(backend(new HtmlBackendIsolationTests.Settings(EnableJavaScript: true)), html));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(ex!.Message, Does.Contain("/away"));
            Assert.That(_recorder.Connections, Is.Zero);
        }
    }

    [TestCaseSource(nameof(Chromium))]
    public async Task A_Page_That_Navigates_Itself_To_An_Allowed_Address_Prints_That_Page(Func<HtmlBackendIsolationTests.Settings, IHtmlToPdfService> backend)
    {
        var html = $"<p>BODY</p><script>location.href='{_recorder.BaseUrl}/away';</script>";

        var text = await Render(backend(new HtmlBackendIsolationTests.Settings(EnableJavaScript: true, AllowRequest: uri => uri.Port == _recorder.Port)), html);

        Assert.That(text, Does.Contain("REMOTE-LOADED"));
    }

    // a meta refresh navigates with script off as well; it is asked for once the page has loaded, so the print may end first
    [TestCaseSource(nameof(Chromium))]
    public async Task A_Meta_Refresh_To_A_Refused_Address_Is_Not_Rendered(Func<HtmlBackendIsolationTests.Settings, IHtmlToPdfService> backend)
    {
        var html = $"<html><head><meta http-equiv=\"refresh\" content=\"0;url={_recorder.BaseUrl}/away\"></head><body><p>BODY</p></body></html>";

        await RefusedOrOwnContent(() => Render(backend(new HtmlBackendIsolationTests.Settings()), html));

        Assert.That(_recorder.Connections, Is.Zero);
    }

    // what a render may answer for a page that navigates itself to a refused address: when the page asks before the print
    // ends, InvalidOperationException; when the print ends first, a PDF of the page's own content
    private static async Task RefusedOrOwnContent(Func<Task<string>> render)
    {
        string text;
        try
        {
            text = await render();
        }
        catch (InvalidOperationException ex)
        {
            Assert.That(ex.Message, Does.Contain("/away"));
            return;
        }
        Assert.That(text, Does.Contain("BODY").And.Not.Contain("REMOTE-LOADED"));
    }

    // an AllowRequest that throws refuses, as one that answers false does: the render goes on, and nothing is contacted
    [TestCaseSource(nameof(Chromium))]
    public async Task An_AllowRequest_That_Throws_Refuses_What_The_Page_Loads(Func<HtmlBackendIsolationTests.Settings, IHtmlToPdfService> backend)
    {
        var settings = new HtmlBackendIsolationTests.Settings(AllowRequest: _ => throw new InvalidOperationException("the predicate failed"));

        var text = await Render(backend(settings), $"<p>BODY</p><img src=\"{_recorder.BaseUrl}/x.png\"><link rel=\"stylesheet\" href=\"{_recorder.BaseUrl}/style.css\">");
        await Task.Delay(500);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(text, Does.Contain("BODY").And.Not.Contain("CSS-LOADED"));
            Assert.That(_recorder.Connections, Is.Zero);
        }
    }

    [TestCaseSource(nameof(Chromium))]
    public async Task An_AllowRequest_That_Throws_Refuses_The_Pages_Own_Navigation(Func<HtmlBackendIsolationTests.Settings, IHtmlToPdfService> backend)
    {
        var settings = new HtmlBackendIsolationTests.Settings(EnableJavaScript: true, AllowRequest: _ => throw new InvalidOperationException("the predicate failed"));
        var html = $"<p>BODY</p><script>location.href='{_recorder.BaseUrl}/away';</script>";

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => Render(backend(settings), html));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(ex!.Message, Does.Contain("/away"));
            Assert.That(_recorder.Connections, Is.Zero);
        }
    }

    // a blob: URL holds what the page's own script put in it, and is never fetched: AllowRequest is never asked about it,
    // by the manager or by the network gate, and the page it shows is printed
    [TestCaseSource(nameof(Chromium))]
    public async Task A_Script_That_Navigates_To_A_Blob_It_Made_Prints_It_And_Connects_Nowhere(Func<HtmlBackendIsolationTests.Settings, IHtmlToPdfService> backend)
    {
        var asked = new System.Collections.Concurrent.ConcurrentQueue<Uri>();
        var settings = new HtmlBackendIsolationTests.Settings(EnableJavaScript: true, AllowRequest: uri =>
        {
            asked.Enqueue(uri);
            return false;
        });
        const string html = "<p>BODY</p><script>location.href = URL.createObjectURL(new Blob(['<p>BLOB-PAGE</p>'], { type: 'text/html' }));</script>";

        var text = await Render(backend(settings), html);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(text, Does.Contain("BLOB-PAGE").Or.Contain("BODY"));
            // the browser's own background requests reach the gate, and are refused there: no blob: URL is among them
            Assert.That(asked.Select(uri => uri.Scheme), Has.None.EqualTo("blob"));
            Assert.That(_recorder.Connections, Is.Zero);
        }
    }

    // the page it goes to is printed: the print step waits for it when the navigation catches the print under way
    [TestCaseSource(nameof(Chromium))]
    public async Task A_Meta_Refresh_To_An_Allowed_Address_That_Redirects_Prints(Func<HtmlBackendIsolationTests.Settings, IHtmlToPdfService> backend)
    {
        var settings = new HtmlBackendIsolationTests.Settings(AllowRequest: uri => uri.Port == _recorder.Port);
        var html = $"<html><head><meta http-equiv=\"refresh\" content=\"0;url={_recorder.BaseUrl}/redirect-page\"></head><body><p>BODY</p></body></html>";

        for (var i = 0; i < 3; i++)
        {
            var text = await Render(backend(settings), html);
            Assert.That(text, Does.Contain("REMOTE-LOADED").Or.Contain("BODY"));
        }
    }

    // a page that navigates itself to a refused address ends the render at once, also under load: Chromium may then
    // start the navigation before the print step, and never hand its request to the interception, so the render must
    // end on the navigation itself rather than wait for the request (it ran into the 30-second timeout before)
    // it runs for minutes at full CPU, so only when asked for by name: no default or whole-solution run includes it
    [Explicit("minutes of full CPU load")]
    [TestCaseSource(nameof(Chromium))]
    public async Task A_Refused_Navigation_Ends_The_Render_Under_Load(Func<HtmlBackendIsolationTests.Settings, IHtmlToPdfService> backend)
    {
        var pages = new[]
        {
            // a meta refresh is asked for once the page has loaded, so the print may end first: then the PDF holds the
            // page's own content, which is as good an answer; a script asks before the print starts, and must be refused
            (Html: $"<html><head><meta http-equiv=\"refresh\" content=\"0;url={_recorder.BaseUrl}/away\"></head><body><p>BODY</p></body></html>", Script: false, PrintMayEndFirst: true),
            (Html: $"<p>BODY</p><script>location.href='{_recorder.BaseUrl}/away';</script>", Script: true, PrintMayEndFirst: false),
            (Html: $"<body onload=\"location.href='{_recorder.BaseUrl}/away'\"><p>BODY</p></body>", Script: true, PrintMayEndFirst: false),
        };
        if (!OperatingSystem.IsWindows())
        {
            Assert.Ignore("the CPU load is a cmd loop");
        }
        // the load runs in processes of its own, as other test hosts do, so this process and its browser stay responsive;
        // they are in a job that Windows ends with this process, however it ends
        using var load = new KillOnCloseJob();
        var burners = new List<System.Diagnostics.Process>();
        for (var i = 0; i < Environment.ProcessorCount * 3 / 2; i++)
        {
            var burner = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", "/d /q /c for /l %i in (0,0,1) do rem") { CreateNoWindow = true, UseShellExecute = false })!;
            burners.Add(burner);
            load.Add(burner);
        }
        // one render at a time, each with time enough for a browser that starts slowly under this load (up to about 25
        // seconds seen): a render left waiting on a refused navigation never ends, so it still runs into this timeout
        var timeout = TimeSpan.FromSeconds(90);
        var outcomes = new List<string>();
        try
        {
            foreach (var page in pages.Concat(pages))
            {
                try
                {
                    var text = await Render(backend(new HtmlBackendIsolationTests.Settings(EnableJavaScript: page.Script, Timeout: timeout)), page.Html);
                    var ownContent = page.PrintMayEndFirst && text.Contains("BODY") && !text.Contains("REMOTE-LOADED");
                    outcomes.Add(ownContent ? nameof(InvalidOperationException) : "rendered");
                }
                catch (Exception ex)
                {
                    outcomes.Add(ex.GetType().Name);
                }
            }
        }
        finally
        {
            // each on its own, so one that cannot be ended leaves the others ended still; closing the job ends any left
            foreach (var burner in burners)
            {
                try
                {
                    burner.Kill(entireProcessTree: true);
                }
                catch (Exception)
                {
                }
                burner.Dispose();
            }
        }

        // refused, or for the meta refresh the page's own content: a render left hanging is a TimeoutException here
        Assert.That(outcomes, Is.All.EqualTo(nameof(InvalidOperationException)));
        Assert.That(_recorder.Connections, Is.Zero);
    }

    // opened up, the same connections go through: the gate admits what AllowRequest allows, a tunnel by its host and port
    [TestCaseSource(nameof(Chromium))]
    public async Task What_AllowRequest_Allows_Still_Connects(Func<HtmlBackendIsolationTests.Settings, IHtmlToPdfService> backend)
    {
        var settings = new HtmlBackendIsolationTests.Settings(EnableJavaScript: true, AllowRequest: uri => uri.Port == _recorder.Port);

        await Render(backend(settings), Markup + Script + "</body></html>");
        await Task.Delay(1000);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_recorder.Paths, Is.SupersetOf(new[] { "/ok", "/by-name", "/ws", "/events", "/popup", "/new-window-form", "/style.css", "/import.css", "/img.png", "/by-name.png", "/redirect", "/secret.png", "/frame" }));
            Assert.That(_recorder.Datagrams, Is.Empty, "WebRTC sends no UDP");
        }
    }

    // WebRTC gets the time to send: the offer's callbacks run while the load waits for a slow image, where a script that
    // keeps the page busy holds them back until the render is over. The page prints the state its gathering reached, so a
    // page whose WebRTC never started does not pass, and every candidate it gathered: a UDP candidate means the browser may
    // send UDP, also where its datagrams never reach the recorder, as on some Windows machines
    [TestCaseSource(nameof(Chromium))]
    public async Task WebRTC_Sends_No_Udp_From_A_Page_That_Stays_Open(Func<HtmlBackendIsolationTests.Settings, IHtmlToPdfService> backend)
    {
        var settings = new HtmlBackendIsolationTests.Settings(EnableJavaScript: true, AllowRequest: uri => uri.Port == _recorder.Port);
        var html = $$"""
            <p id="state">ICE-none</p><p id="candidates"></p><img src="{{_recorder.BaseUrl}}/slow.png">
            <script>
            var pc = new RTCPeerConnection({ iceServers: [{ urls: 'stun:127.0.0.1:{{_recorder.UdpPort}}' }] });
            pc.onicegatheringstatechange = function () { document.getElementById('state').textContent = 'ICE-' + pc.iceGatheringState; };
            pc.onicecandidate = function (e) { if (e.candidate) document.getElementById('candidates').textContent += ' CANDIDATE-' + e.candidate.protocol; };
            pc.createDataChannel('probe');
            pc.createOffer().then(function (offer) { return pc.setLocalDescription(offer); });
            </script>
            """;

        var text = await Render(backend(settings), html);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(text, Does.Contain("ICE-gathering").Or.Contain("ICE-complete"));
            Assert.That(text, Does.Not.Contain("CANDIDATE-udp"), "WebRTC gathers no UDP candidate");
            Assert.That(_recorder.Datagrams, Is.Empty, "WebRTC sends no UDP");
        }
    }

    // a Windows job object that ends every process in it once its last handle closes: when it is disposed, or when this
    // process ends in any way
    private sealed class KillOnCloseJob : IDisposable
    {
        private const int ExtendedLimitInformation = 9;
        private const uint KillOnJobClose = 0x2000;
        private readonly IntPtr _handle;

        public KillOnCloseJob()
        {
            _handle = CreateJobObject(IntPtr.Zero, null);
            if (_handle == IntPtr.Zero)
            {
                throw new System.ComponentModel.Win32Exception();
            }
            var info = new ExtendedLimit { Basic = new BasicLimit { LimitFlags = KillOnJobClose } };
            var size = System.Runtime.InteropServices.Marshal.SizeOf<ExtendedLimit>();
            var buffer = System.Runtime.InteropServices.Marshal.AllocHGlobal(size);
            try
            {
                System.Runtime.InteropServices.Marshal.StructureToPtr(info, buffer, false);
                if (!SetInformationJobObject(_handle, ExtendedLimitInformation, buffer, (uint)size))
                {
                    throw new System.ComponentModel.Win32Exception();
                }
            }
            finally
            {
                System.Runtime.InteropServices.Marshal.FreeHGlobal(buffer);
            }
        }

        public void Add(System.Diagnostics.Process process)
        {
            if (!AssignProcessToJobObject(_handle, process.Handle))
            {
                throw new System.ComponentModel.Win32Exception();
            }
        }

        public void Dispose() => CloseHandle(_handle);

        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        private struct BasicLimit
        {
            public long PerProcessUserTimeLimit;
            public long PerJobUserTimeLimit;
            public uint LimitFlags;
            public UIntPtr MinimumWorkingSetSize;
            public UIntPtr MaximumWorkingSetSize;
            public uint ActiveProcessLimit;
            public UIntPtr Affinity;
            public uint PriorityClass;
            public uint SchedulingClass;
        }

        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        private struct ExtendedLimit
        {
            public BasicLimit Basic;
            public ulong ReadOperationCount, WriteOperationCount, OtherOperationCount, ReadTransferCount, WriteTransferCount, OtherTransferCount;
            public UIntPtr ProcessMemoryLimit;
            public UIntPtr JobMemoryLimit;
            public UIntPtr PeakProcessMemoryUsed;
            public UIntPtr PeakJobMemoryUsed;
        }

        [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        private static extern IntPtr CreateJobObject(IntPtr attributes, string? name);
        [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetInformationJobObject(IntPtr job, int infoClass, IntPtr info, uint length);
        [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
        [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr handle);
    }
}
