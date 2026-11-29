using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace ScanPilot.Import;

/// <summary>
/// "Phone as scanner": a tiny web server on the local network. The phone opens the page (via QR code),
/// takes photos with its camera, and they arrive here. Only someone with the secret link can upload,
/// and the server only runs while the pairing window is open.
/// </summary>
public sealed class PhoneUploadServer : IAsyncDisposable
{
    public const long MaxUploadBytes = 60L * 1024 * 1024;

    private readonly string _inbox;
    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _stop = new();
    private readonly string _token = Convert.ToHexString(RandomNumberGenerator.GetBytes(12)).ToLowerInvariant();
    private int _received;

    /// <param name="inboxFolder">Where uploaded files are written.</param>
    /// <param name="address">Address to listen on and to put in the link (null = this PC's LAN address).</param>
    public PhoneUploadServer(string inboxFolder, IPAddress? address = null, int port = 0)
    {
        _inbox = inboxFolder;
        Directory.CreateDirectory(inboxFolder);
        Address = address ?? LanAddress() ?? IPAddress.Loopback;
        _listener = new TcpListener(Address, port);
    }

    /// <summary>Raised (on a background thread) with the path of every received file.</summary>
    public event EventHandler<string>? FileReceived;

    public IPAddress Address { get; }

    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    /// <summary>The link for the QR code.</summary>
    public Uri Url => new($"http://{Address}:{Port}/{_token}/");

    public int Received => _received;

    public void Start()
    {
        _listener.Start();
        _ = AcceptLoopAsync();
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync().ConfigureAwait(false);
        _listener.Stop();
        _stop.Dispose();
    }

    /// <summary>The IPv4 address of the network adapter that has a gateway (the Wi-Fi/LAN the phone is on).</summary>
    public static IPAddress? LanAddress() =>
        NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up
                && n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel))
            .Select(n => n.GetIPProperties())
            .Where(p => p.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any)))
            .SelectMany(p => p.UnicastAddresses)
            .Select(u => u.Address)
            .FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a));

    private async Task AcceptLoopAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await _listener.AcceptTcpClientAsync(_stop.Token).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or SocketException)
            {
                return;
            }

            _ = Task.Run(() => HandleAsync(client));
        }
    }

    private async Task HandleAsync(TcpClient client)
    {
        using var _ = client;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        timeout.CancelAfter(TimeSpan.FromMinutes(3));
        var ct = timeout.Token;
        try
        {
            var stream = client.GetStream();
            var (request, leftover) = await ReadHeadAsync(stream, ct).ConfigureAwait(false);
            if (request is null)
            {
                return;
            }

            var prefix = $"/{_token}/";
            if (!request.Path.StartsWith(prefix, StringComparison.Ordinal))
            {
                await RespondAsync(stream, 404, "text/plain", "Not found"u8.ToArray(), ct).ConfigureAwait(false);
                return;
            }

            var rest = request.Path[prefix.Length..];
            if (request.Method == "GET" && (rest.Length == 0 || rest.StartsWith('?')))
            {
                await RespondAsync(stream, 200, "text/html; charset=utf-8", Encoding.UTF8.GetBytes(PhonePage.Html), ct).ConfigureAwait(false);
                return;
            }

            if (request.Method == "POST" && rest.StartsWith("upload", StringComparison.Ordinal))
            {
                await ReceiveUploadAsync(stream, request, leftover, ct).ConfigureAwait(false);
                return;
            }

            await RespondAsync(stream, 404, "text/plain", "Not found"u8.ToArray(), ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException)
        {
            // Phone went to sleep / left the Wi-Fi: nothing to do.
        }
    }

    private async Task ReceiveUploadAsync(NetworkStream stream, Request request, byte[] leftover, CancellationToken ct)
    {
        if (!long.TryParse(request.Header("content-length"), out var length) || length <= 0)
        {
            await RespondAsync(stream, 411, "application/json", "{\"ok\":false}"u8.ToArray(), ct).ConfigureAwait(false);
            return;
        }

        if (length > MaxUploadBytes)
        {
            await RespondAsync(stream, 413, "application/json", "{\"ok\":false,\"error\":\"too big\"}"u8.ToArray(), ct).ConfigureAwait(false);
            return;
        }

        var extension = ExtensionFor(request.Header("content-type"));
        if (extension is null)
        {
            await RespondAsync(stream, 415, "application/json", "{\"ok\":false,\"error\":\"photos or PDF only\"}"u8.ToArray(), ct).ConfigureAwait(false);
            return;
        }

        var number = Interlocked.Increment(ref _received);
        var path = Path.Combine(_inbox, $"phone_{DateTime.Now:HHmmss}_{number:D3}{extension}");
        var partial = path + ".part";
        await using (var file = File.Create(partial))
        {
            await file.WriteAsync(leftover, ct).ConfigureAwait(false);
            var remaining = length - leftover.Length;
            var buffer = new byte[81920];
            while (remaining > 0)
            {
                var read = await stream.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, remaining)), ct).ConfigureAwait(false);
                if (read == 0)
                {
                    throw new IOException("Upload interrupted");
                }

                await file.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                remaining -= read;
            }
        }

        File.Move(partial, path);
        await RespondAsync(stream, 200, "application/json", "{\"ok\":true}"u8.ToArray(), ct).ConfigureAwait(false);
        FileReceived?.Invoke(this, path);
    }

    internal static string? ExtensionFor(string? contentType) => contentType?.Split(';')[0].Trim().ToLowerInvariant() switch
    {
        "image/jpeg" or "image/jpg" => ".jpg",
        "image/png" => ".png",
        "image/heic" or "image/heif" => ".heic",
        "image/webp" => ".webp",
        "application/pdf" => ".pdf",
        _ => null,
    };

    private sealed record Request(string Method, string Path, Dictionary<string, string> Headers)
    {
        public string? Header(string name) => Headers.GetValueOrDefault(name);
    }

    /// <summary>Reads the request line and headers; returns any body bytes that came in the same read.</summary>
    private static async Task<(Request? Request, byte[] Leftover)> ReadHeadAsync(NetworkStream stream, CancellationToken ct)
    {
        var buffer = new byte[16 * 1024];
        var filled = 0;
        while (true)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(filled), ct).ConfigureAwait(false);
            if (read == 0)
            {
                return (null, []);
            }

            filled += read;
            var end = buffer.AsSpan(0, filled).IndexOf("\r\n\r\n"u8);
            if (end >= 0)
            {
                var head = Encoding.ASCII.GetString(buffer, 0, end).Split("\r\n");
                var first = head[0].Split(' ');
                if (first.Length < 2)
                {
                    return (null, []);
                }

                var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var line in head.Skip(1))
                {
                    var colon = line.IndexOf(':');
                    if (colon > 0)
                    {
                        headers[line[..colon].Trim().ToLowerInvariant()] = line[(colon + 1)..].Trim();
                    }
                }

                var leftover = buffer.AsSpan(end + 4, filled - end - 4).ToArray();
                return (new Request(first[0], first[1], headers), leftover);
            }

            if (filled == buffer.Length)
            {
                return (null, []); // headers too large
            }
        }
    }

    private static async Task RespondAsync(NetworkStream stream, int status, string contentType, byte[] body, CancellationToken ct)
    {
        var reason = status switch
        {
            200 => "OK",
            404 => "Not Found",
            411 => "Length Required",
            413 => "Payload Too Large",
            415 => "Unsupported Media Type",
            _ => "Error",
        };
        var head = $"HTTP/1.1 {status} {reason}\r\nContent-Type: {contentType}\r\nContent-Length: {body.Length}\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(head), ct).ConfigureAwait(false);
        await stream.WriteAsync(body, ct).ConfigureAwait(false);
    }
}
