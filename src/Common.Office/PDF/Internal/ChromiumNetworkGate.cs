using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Regira.Office.PDF.Internal;

/// <summary>
/// The only way out of a headless Chromium: a forward proxy on 127.0.0.1, for one render, that every connection the
/// browser makes goes through and that admits only what <c>AllowRequest</c> allows. Request interception in the page
/// sees a page's own requests; it never sees a prefetch, a preconnect, a WebSocket, a popup's first request, the
/// browser's own background traffic or WebRTC. The proxy and <see cref="BrowserArguments"/> cover all of those: the
/// browser sends every connection, loopback included, to the proxy, resolves no host name itself and sends no UDP.
/// </summary>
/// <remarks>
/// A plain HTTP request is admitted by its full URL, one request per connection, so each hop of a redirect is asked
/// again: the gate forwards that request's head and body (by its <c>Content-Length</c>; a <c>Transfer-Encoding</c>
/// body is refused), tells both sides <c>Connection: close</c>, and ends the connection when the browser sends anything
/// more, so a server that keeps the connection open never receives a second request through it. A tunnel (HTTPS, and a WebSocket) is admitted by host and port alone, asked as <c>https://host:port/</c>: the
/// proxy cannot see what travels inside it. The proxy resolves an admitted host name once per connection and connects
/// to that address. Without <c>AllowRequest</c>, every connection is refused and nothing is resolved.
/// </remarks>
internal sealed class ChromiumNetworkGate : IAsyncDisposable
{
    private const int MaxHeadLength = 64 * 1024;
    private static readonly byte[] Refused = "HTTP/1.1 403 Forbidden\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"u8.ToArray();
    private static readonly byte[] Established = "HTTP/1.1 200 Connection Established\r\n\r\n"u8.ToArray();
    private readonly Func<Uri, bool>? _allow;
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stop = new();
    private readonly ConcurrentDictionary<Socket, byte> _open = new();
    private readonly Task _accepting;

    private ChromiumNetworkGate(Func<Uri, bool>? allow)
    {
        _allow = allow;
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _accepting = Task.Run(Accept);
    }

    /// <summary>Starts a gate that admits what <paramref name="allow"/> allows, and nothing without it.</summary>
    public static ChromiumNetworkGate Start(Func<Uri, bool>? allow) => new(allow);

    public int Port { get; }

    /// <summary>
    /// The browser's launch arguments: every connection through the proxy, loopback included (Chromium bypasses a
    /// proxy for loopback unless told not to); no host name resolved by the browser, so no DNS lookup or prefetch
    /// leaves it; WebRTC limited to what goes through the proxy, which refuses UDP; no background networking.
    /// </summary>
    /// <param name="commandLine">For a launcher that joins the arguments into one command line, as PuppeteerSharp does:
    /// a value with spaces is quoted. A launcher that passes them as a list, as Playwright does, takes them as they are.</param>
    public string[] BrowserArguments(bool commandLine = false)
    {
        // the proxy's own address excepted, which the rule would otherwise make unreachable too
        const string rules = "MAP * ~NOTFOUND , EXCLUDE 127.0.0.1";
        var resolverRules = commandLine ? $"\"{rules}\"" : rules;
        return
        [
            $"--proxy-server=http://127.0.0.1:{Port}",
            "--proxy-bypass-list=<-loopback>",
            $"--host-resolver-rules={resolverRules}",
            // one policy under two names, each ignored by the other build: the headless shell, which Playwright starts,
            // reads the first; Chrome, which Puppeteer starts, the second
            "--force-webrtc-ip-handling-policy=disable_non_proxied_udp",
            "--webrtc-ip-handling-policy=disable_non_proxied_udp",
            "--disable-background-networking"
        ];
    }

    private async Task Accept()
    {
        while (!_stop.IsCancellationRequested)
        {
            Socket client;
            try
            {
                client = await _listener.AcceptSocketAsync(_stop.Token);
            }
            catch (Exception) when (_stop.IsCancellationRequested)
            {
                return;
            }
            catch (SocketException)
            {
                return;
            }
            _ = Task.Run(() => Serve(client));
        }
    }

    private async Task Serve(Socket client)
    {
        Socket? upstream = null;
        _open.TryAdd(client, 0);
        try
        {
            var (head, rest) = await ReadHead(client);
            if (head == null || !TryParse(head, out var method, out var target, out var lines))
            {
                await client.SendAsync(Refused, SocketFlags.None, _stop.Token);
                return;
            }
            if (method == "CONNECT")
            {
                if (!TryTunnelTarget(target, out var host, out var port) || !Allows(new UriBuilder(Uri.UriSchemeHttps, host, port).Uri)
                    || (upstream = await Connect(host, port)) == null)
                {
                    await client.SendAsync(Refused, SocketFlags.None, _stop.Token);
                    return;
                }
                _open.TryAdd(upstream, 0);
                await client.SendAsync(Established, SocketFlags.None, _stop.Token);
            }
            else
            {
                if (!Uri.TryCreate(target, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttp || !Allows(uri)
                    || BodyLength(lines) is not { } bodyLength
                    || (upstream = await Connect(uri.IdnHost, uri.Port)) == null)
                {
                    await client.SendAsync(Refused, SocketFlags.None, _stop.Token);
                    return;
                }
                _open.TryAdd(upstream, 0);
                await upstream.SendAsync(Forwarded(method, uri, lines), SocketFlags.None, _stop.Token);
                // one request: its body and nothing after it
                var first = (int)Math.Min(rest.Length, bodyLength);
                if (first > 0)
                {
                    await upstream.SendAsync(rest.AsMemory(0, first), SocketFlags.None, _stop.Token);
                }
                if (rest.Length > first)
                {
                    // a second request already sent on this connection is never forwarded
                    await FirstOf(Task.Delay(Timeout.Infinite, _stop.Token), Respond(upstream, client));
                    return;
                }
                await FirstOf(ForwardBody(client, upstream, bodyLength - first), Respond(upstream, client));
                return;
            }
            if (rest.Length > 0)
            {
                await upstream.SendAsync(rest, SocketFlags.None, _stop.Token);
            }
            await FirstOf(Pipe(client, upstream), Pipe(upstream, client));
        }
        catch (Exception ex) when (ex is SocketException or IOException or OperationCanceledException or ObjectDisposedException or UriFormatException)
        {
            // either side went away
        }
        finally
        {
            Close(upstream);
            Close(client);
        }
    }

    // the first of two to end; the other fails later, once its socket is closed, and that failure is observed here
    private static async Task FirstOf(Task first, Task second)
    {
        await Task.WhenAny(first, second);
        _ = first.ContinueWith(t => t.Exception, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously);
        _ = second.ContinueWith(t => t.Exception, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously);
    }

    private bool Allows(Uri uri)
    {
        try
        {
            return _allow?.Invoke(uri) == true;
        }
        catch (Exception)
        {
            // a predicate that fails refuses
            return false;
        }
    }

    private async Task<Socket?> Connect(string host, int port)
    {
        try
        {
            // resolved once, and connected to that address: what was allowed is where the connection goes
            var addresses = await Dns.GetHostAddressesAsync(host, _stop.Token);
            foreach (var address in addresses)
            {
                var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
                try
                {
                    await socket.ConnectAsync(address, port, _stop.Token);
                    return socket;
                }
                catch (SocketException)
                {
                    socket.Dispose();
                }
            }
        }
        catch (SocketException)
        {
        }
        return null;
    }

    private async Task<(string? Head, byte[] Body)> ReadHead(Socket client)
    {
        var buffer = new byte[MaxHeadLength];
        var length = 0;
        while (length < buffer.Length)
        {
            var read = await client.ReceiveAsync(buffer.AsMemory(length), SocketFlags.None, _stop.Token);
            if (read == 0)
            {
                return (null, []);
            }
            length += read;
            var end = buffer.AsSpan(0, length).IndexOf("\r\n\r\n"u8);
            if (end >= 0)
            {
                return (Encoding.Latin1.GetString(buffer, 0, end), buffer.AsSpan(end + 4, length - end - 4).ToArray());
            }
        }
        return (null, []);
    }

    private static bool TryParse(string head, out string method, out string target, out string[] lines)
    {
        lines = head.Split("\r\n");
        var parts = lines[0].Split(' ');
        method = parts.Length == 3 ? parts[0] : string.Empty;
        target = parts.Length == 3 ? parts[1] : string.Empty;
        return parts.Length == 3 && parts[2].StartsWith("HTTP/1.", StringComparison.Ordinal);
    }

    private static bool TryTunnelTarget(string target, out string host, out int port)
    {
        host = string.Empty;
        port = 0;
        var colon = target.LastIndexOf(':');
        if (colon <= 0 || !int.TryParse(target.AsSpan(colon + 1), out port) || port is <= 0 or > 65535)
        {
            return false;
        }
        host = target[..colon].Trim('[', ']');
        return host.Length > 0;
    }

    // the request in origin form, one per connection, without the proxy's own headers
    private static byte[] Forwarded(string method, Uri uri, string[] lines)
    {
        var head = new StringBuilder($"{method} {uri.PathAndQuery} HTTP/1.1\r\n");
        foreach (var line in lines.Skip(1))
        {
            var name = line.Split(':', 2)[0].Trim();
            if (name.StartsWith("Proxy-", StringComparison.OrdinalIgnoreCase) || name.Equals("Connection", StringComparison.OrdinalIgnoreCase)
                || name.Equals("Keep-Alive", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            head.Append(line).Append("\r\n");
        }
        head.Append("Connection: close\r\n\r\n");
        return Encoding.Latin1.GetBytes(head.ToString());
    }

    /// <summary>The length of the request's body: its <c>Content-Length</c>, 0 without; <c>null</c> to refuse (a
    /// <c>Transfer-Encoding</c>, or a length that does not parse), as the end of such a body is not known here.</summary>
    private static long? BodyLength(string[] lines)
    {
        long length = 0;
        foreach (var line in lines.Skip(1))
        {
            var parts = line.Split(':', 2);
            var name = parts[0].Trim();
            if (name.Equals("Transfer-Encoding", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }
            if (name.Equals("Content-Length", StringComparison.OrdinalIgnoreCase)
                && (parts.Length < 2 || !long.TryParse(parts[1].Trim(), out length) || length < 0))
            {
                return null;
            }
        }
        return length;
    }

    /// <summary>
    /// Sends the rest of the request's body upstream, then waits for the browser to close: anything more it sends is a
    /// further request on this connection, which ends it instead of reaching the server.
    /// </summary>
    private async Task ForwardBody(Socket client, Socket upstream, long remaining)
    {
        var buffer = new byte[16 * 1024];
        while (remaining > 0)
        {
            var read = await client.ReceiveAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, remaining)), SocketFlags.None, _stop.Token);
            if (read == 0)
            {
                return;
            }
            await upstream.SendAsync(buffer.AsMemory(0, read), SocketFlags.None, _stop.Token);
            remaining -= read;
        }
        await client.ReceiveAsync(buffer, SocketFlags.None, _stop.Token);
    }

    /// <summary>
    /// Passes the response on with <c>Connection: close</c> in its head, so the browser opens a new connection, and so
    /// asks the gate again, for its next request.
    /// </summary>
    private async Task Respond(Socket upstream, Socket client)
    {
        var buffer = new byte[MaxHeadLength];
        var length = 0;
        while (length < buffer.Length)
        {
            var read = await upstream.ReceiveAsync(buffer.AsMemory(length), SocketFlags.None, _stop.Token);
            if (read == 0)
            {
                return;
            }
            length += read;
            var end = buffer.AsSpan(0, length).IndexOf("\r\n\r\n"u8);
            if (end >= 0)
            {
                var head = new StringBuilder();
                foreach (var line in Encoding.Latin1.GetString(buffer, 0, end).Split("\r\n"))
                {
                    var name = line.Split(':', 2)[0].Trim();
                    if (!name.Equals("Connection", StringComparison.OrdinalIgnoreCase) && !name.Equals("Keep-Alive", StringComparison.OrdinalIgnoreCase)
                        && !name.Equals("Proxy-Connection", StringComparison.OrdinalIgnoreCase))
                    {
                        head.Append(line).Append("\r\n");
                    }
                }
                head.Append("Connection: close\r\n\r\n");
                await client.SendAsync(Encoding.Latin1.GetBytes(head.ToString()), SocketFlags.None, _stop.Token);
                await client.SendAsync(buffer.AsMemory(end + 4, length - end - 4), SocketFlags.None, _stop.Token);
                await Pipe(upstream, client);
                return;
            }
        }
        // a response head longer than any the gate reads: not passed on
    }

    private async Task Pipe(Socket from, Socket to)
    {
        var buffer = new byte[16 * 1024];
        while (true)
        {
            var read = await from.ReceiveAsync(buffer, SocketFlags.None, _stop.Token);
            if (read == 0)
            {
                return;
            }
            await to.SendAsync(buffer.AsMemory(0, read), SocketFlags.None, _stop.Token);
        }
    }

    private void Close(Socket? socket)
    {
        if (socket == null)
        {
            return;
        }
        _open.TryRemove(socket, out _);
        try
        {
            socket.Shutdown(SocketShutdown.Both);
        }
        catch (Exception)
        {
        }
        socket.Dispose();
    }

    public async ValueTask DisposeAsync()
    {
        _stop.Cancel();
        _listener.Stop();
        foreach (var socket in _open.Keys)
        {
            Close(socket);
        }
        try
        {
            await _accepting;
        }
        catch (Exception)
        {
        }
        _stop.Dispose();
    }
}
