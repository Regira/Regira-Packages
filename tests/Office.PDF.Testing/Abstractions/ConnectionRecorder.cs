using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Office.PDF.Testing.Abstractions;

/// <summary>
/// A raw listener on 127.0.0.1 that records every TCP connection accepted, whether or not a request follows (a
/// preconnect sends none), the first line of every request, and every UDP datagram sent to <see cref="UdpPort"/>, with
/// its sender's port and its bytes, so a STUN request can be told from a stray packet. It answers a request as
/// <see cref="RecordingServer"/> does, and <c>/slow.png</c> after <see cref="SlowAnswer"/>. No other host is contacted.
/// </summary>
public sealed class ConnectionRecorder : IDisposable
{
    private static readonly byte[] Pixel = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==");
    /// <summary>How long <c>/slow.png</c> waits for its answer: a page that shows it loads no sooner.</summary>
    public static readonly TimeSpan SlowAnswer = TimeSpan.FromSeconds(3);
    private readonly TcpListener _tcp = new(IPAddress.Loopback, 0);
    private readonly UdpClient _udp;
    private readonly CancellationTokenSource _stop = new();
    private int _connections;
    private readonly ConcurrentQueue<Datagram> _datagrams = new();

    public ConnectionRecorder()
    {
        _tcp.Start();
        Port = ((IPEndPoint)_tcp.LocalEndpoint).Port;
        _udp = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        UdpPort = ((IPEndPoint)_udp.Client.LocalEndPoint!).Port;
        BaseUrl = $"http://127.0.0.1:{Port}";
        _ = Task.Run(AcceptTcp);
        _ = Task.Run(ReceiveUdp);
    }

    public int Port { get; }
    public int UdpPort { get; }
    public string BaseUrl { get; }
    public int Connections => _connections;
    public Datagram[] Datagrams => _datagrams.ToArray();
    public ConcurrentQueue<string> RequestLines { get; } = new();
    public string[] Paths => RequestLines.Select(line => line.Split(' ') is { Length: >= 2 } parts ? parts[1] : line).ToArray();

    private async Task AcceptTcp()
    {
        while (!_stop.IsCancellationRequested)
        {
            Socket socket;
            try
            {
                socket = await _tcp.AcceptSocketAsync(_stop.Token);
            }
            catch (Exception)
            {
                return;
            }
            Interlocked.Increment(ref _connections);
            _ = Task.Run(() => Answer(socket));
        }
    }

    private async Task Answer(Socket socket)
    {
        using var _ = socket;
        try
        {
            var buffer = new byte[16 * 1024];
            var length = 0;
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            while (length < buffer.Length)
            {
                var read = await socket.ReceiveAsync(buffer.AsMemory(length), SocketFlags.None, timeout.Token);
                if (read == 0)
                {
                    return;
                }
                length += read;
                if (buffer.AsSpan(0, length).IndexOf("\r\n\r\n"u8) >= 0)
                {
                    break;
                }
            }
            var head = Encoding.Latin1.GetString(buffer, 0, length);
            var line = head.Split("\r\n")[0];
            RequestLines.Enqueue(line);
            var path = line.Split(' ') is { Length: >= 2 } parts ? parts[1] : "/";
            if (path == "/slow.png")
            {
                await Task.Delay(SlowAnswer, timeout.Token);
            }
            var (status, type, body, extra) = path switch
            {
                "/redirect" => ("302 Found", "text/plain", Array.Empty<byte>(), $"Location: {BaseUrl}/secret.png\r\n"),
                "/redirect-page" => ("302 Found", "text/plain", Array.Empty<byte>(), $"Location: {BaseUrl}/final\r\n"),
                _ when path.EndsWith(".png") => ("200 OK", "image/png", Pixel, ""),
                _ when path.EndsWith(".css") => ("200 OK", "text/css", "body::after{content:'CSS-LOADED'}"u8.ToArray(), ""),
                _ => ("200 OK", "text/html", "<p>REMOTE-LOADED</p>"u8.ToArray(), "")
            };
            var response = Encoding.Latin1.GetBytes($"HTTP/1.1 {status}\r\nContent-Type: {type}\r\nContent-Length: {body.Length}\r\n{extra}Connection: close\r\n\r\n");
            await socket.SendAsync(response.Concat(body).ToArray(), SocketFlags.None, timeout.Token);
        }
        catch (Exception)
        {
            // the client went away, or sent nothing
        }
    }

    private async Task ReceiveUdp()
    {
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                var received = await _udp.ReceiveAsync(_stop.Token);
                _datagrams.Enqueue(new Datagram(received.RemoteEndPoint.Port, received.Buffer));
            }
            catch (Exception)
            {
                return;
            }
        }
    }

    public void Dispose()
    {
        _stop.Cancel();
        _tcp.Stop();
        _udp.Dispose();
        _stop.Dispose();
    }

    /// <summary>A UDP datagram as it arrived. Its text, which an assertion shows, names the sender and the contents.</summary>
    public sealed record Datagram(int SenderPort, byte[] Bytes)
    {
        private const uint StunMagicCookie = 0x2112A442;

        /// <summary>Whether bytes 4-7 hold the magic cookie every STUN message carries after its type and length.</summary>
        public bool IsStun => Bytes.Length >= 20 && BinaryPrimitives.ReadUInt32BigEndian(Bytes.AsSpan(4)) == StunMagicCookie;

        public override string ToString() =>
            $"{(IsStun ? "STUN" : "not STUN")} from 127.0.0.1:{SenderPort}, {Bytes.Length} bytes: {Convert.ToHexString(Bytes)}";
    }
}
