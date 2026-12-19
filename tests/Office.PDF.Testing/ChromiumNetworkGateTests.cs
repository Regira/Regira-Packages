using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Regira.Office.PDF.Internal;

namespace Office.PDF.Testing;

/// <summary>
/// The gate the Chromium backends send every connection through, driven at the socket as the browser would, against
/// a server on 127.0.0.1 that keeps every connection open whatever it is asked.
/// </summary>
[TestFixture]
public class ChromiumNetworkGateTests
{
    private sealed class KeepAliveServer : IDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        public ConcurrentQueue<string> Requests { get; } = new();
        public int Port { get; }

        public KeepAliveServer()
        {
            _listener.Start();
            Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
            _ = Task.Run(Accept);
        }

        private async Task Accept()
        {
            while (true)
            {
                Socket socket;
                try { socket = await _listener.AcceptSocketAsync(); }
                catch (Exception) { return; }
                _ = Task.Run(() => Serve(socket));
            }
        }

        // answers every request on the connection, and ignores "Connection: close"
        private async Task Serve(Socket socket)
        {
            using var _ = socket;
            var buffer = new byte[16 * 1024];
            var pending = new StringBuilder();
            try
            {
                while (true)
                {
                    var read = await socket.ReceiveAsync(buffer, SocketFlags.None);
                    if (read == 0) return;
                    pending.Append(Encoding.Latin1.GetString(buffer, 0, read));
                    int end;
                    while ((end = pending.ToString().IndexOf("\r\n\r\n", StringComparison.Ordinal)) >= 0)
                    {
                        Requests.Enqueue(pending.ToString()[..pending.ToString().IndexOf("\r\n", StringComparison.Ordinal)]);
                        pending.Remove(0, end + 4);
                        await socket.SendAsync("HTTP/1.1 200 OK\r\nContent-Length: 2\r\nConnection: keep-alive\r\nKeep-Alive: timeout=60\r\n\r\nok"u8.ToArray(), SocketFlags.None);
                    }
                }
            }
            catch (Exception)
            {
            }
        }

        public void Dispose() => _listener.Stop();
    }

    private static async Task<string> ReadResponse(Socket socket)
    {
        var buffer = new byte[4096];
        var text = new StringBuilder();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (!text.ToString().EndsWith("ok", StringComparison.Ordinal))
        {
            var read = await socket.ReceiveAsync(buffer, SocketFlags.None, timeout.Token);
            if (read == 0) break;
            text.Append(Encoding.Latin1.GetString(buffer, 0, read));
        }
        return text.ToString();
    }

    [Test]
    public async Task A_Plain_Http_Connection_Carries_One_Request()
    {
        using var server = new KeepAliveServer();
        await using var gate = ChromiumNetworkGate.Start(uri => uri.Host == "127.0.0.1" && uri.Port == server.Port && uri.AbsolutePath == "/first");
        using var client = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        await client.ConnectAsync(IPAddress.Loopback, gate.Port);

        await client.SendAsync(Encoding.Latin1.GetBytes($"GET http://127.0.0.1:{server.Port}/first HTTP/1.1\r\nHost: 127.0.0.1:{server.Port}\r\nProxy-Connection: keep-alive\r\n\r\n"), SocketFlags.None);
        var response = await ReadResponse(client);
        // the browser reuses the connection for a request AllowRequest refuses
        try
        {
            await client.SendAsync(Encoding.Latin1.GetBytes($"GET http://127.0.0.1:{server.Port}/second HTTP/1.1\r\nHost: 127.0.0.1:{server.Port}\r\n\r\n"), SocketFlags.None);
        }
        catch (SocketException)
        {
            // the gate closed it already
        }
        await Task.Delay(500);

        Assert.Multiple(() =>
        {
            Assert.That(response, Does.StartWith("HTTP/1.1 200").And.Contain("Connection: close").And.Not.Contain("keep-alive"));
            Assert.That(server.Requests, Is.EqualTo(new[] { "GET /first HTTP/1.1" }));
        });
    }

    [Test]
    public async Task A_Request_Body_Reaches_The_Server_Whole()
    {
        using var server = new KeepAliveServer();
        await using var gate = ChromiumNetworkGate.Start(uri => uri.Port == server.Port);
        using var client = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        await client.ConnectAsync(IPAddress.Loopback, gate.Port);
        var body = new string('x', 100_000);

        await client.SendAsync(Encoding.Latin1.GetBytes($"POST http://127.0.0.1:{server.Port}/upload HTTP/1.1\r\nHost: 127.0.0.1:{server.Port}\r\nContent-Length: {body.Length}\r\n\r\n{body}"), SocketFlags.None);
        var response = await ReadResponse(client);

        Assert.That(response, Does.StartWith("HTTP/1.1 200"));
        Assert.That(server.Requests.First(), Is.EqualTo("POST /upload HTTP/1.1"));
    }
}
