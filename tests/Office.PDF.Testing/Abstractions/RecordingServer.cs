using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;

namespace Office.PDF.Testing.Abstractions;

/// <summary>
/// An HTTP listener on 127.0.0.1 that records every path a renderer requests. It answers <c>/redirect</c> with a
/// redirect to <c>/secret</c>, a <c>.png</c> path with a one-pixel image, a <c>.css</c> path with a stylesheet that sets
/// a marker, and anything else with a short text holding a marker. No other host is contacted.
/// </summary>
public sealed class RecordingServer : IDisposable
{
    // a valid 1×1 PNG
    private static readonly byte[] Pixel = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==");
    private readonly HttpListener _listener = new();
    private readonly CancellationTokenSource _stop = new();

    public RecordingServer()
    {
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        Port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        BaseUrl = $"http://127.0.0.1:{Port}";
        _listener.Prefixes.Add(BaseUrl + "/");
        _listener.Start();
        _ = Task.Run(Serve);
    }

    public int Port { get; }
    public string BaseUrl { get; }
    public ConcurrentQueue<string> Requests { get; } = new();
    public string[] Paths => Requests.ToArray();

    private async Task Serve()
    {
        while (!_stop.IsCancellationRequested)
        {
            HttpListenerContext context;
            try
            {
                context = await _listener.GetContextAsync();
            }
            catch (Exception) when (_stop.IsCancellationRequested)
            {
                return;
            }
            catch (HttpListenerException)
            {
                return;
            }
            var path = context.Request.Url!.AbsolutePath;
            Requests.Enqueue(path);
            var response = context.Response;
            try
            {
                if (path == "/redirect")
                {
                    response.StatusCode = 302;
                    response.RedirectLocation = BaseUrl + "/secret.png";
                }
                else if (path.EndsWith(".png"))
                {
                    response.ContentType = "image/png";
                    await response.OutputStream.WriteAsync(Pixel);
                }
                else if (path.EndsWith(".css"))
                {
                    response.ContentType = "text/css";
                    await response.OutputStream.WriteAsync("body::after{content:'CSS-LOADED'}"u8.ToArray());
                }
                else
                {
                    response.ContentType = "text/html";
                    await response.OutputStream.WriteAsync("<p>REMOTE-LOADED</p>"u8.ToArray());
                }
                response.Close();
            }
            catch (Exception)
            {
                // the renderer went away
            }
        }
    }

    public void Dispose()
    {
        _stop.Cancel();
        _listener.Close();
        _stop.Dispose();
    }
}
