using System.Net;
using System.Net.Sockets;
using System.Security;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;

namespace DiscusDesktop.Core;

/// <summary>A TV or speaker on the network that will play a file it is pointed at (DLNA "media renderer").</summary>
public sealed record DlnaDevice(string Name, Uri Control);

public static class Dlna
{
    private const string Transport = "urn:schemas-upnp-org:service:AVTransport:1";

    /// <summary>Asks the network who can play, and waits a few seconds for answers.</summary>
    public static async Task<IReadOnlyList<DlnaDevice>> Find(HttpClient http, CancellationToken ct)
    {
        var found = new Dictionary<Uri, IPAddress>();
        var ask = Encoding.ASCII.GetBytes($"M-SEARCH * HTTP/1.1\r\nHOST: 239.255.255.250:1900\r\nMAN: \"ssdp:discover\"\r\nMX: 2\r\nST: {Transport}\r\n\r\n");
        var sockets = LocalAddresses().Select(a => new UdpClient(new IPEndPoint(a, 0))).ToList();
        try
        {
            using var wait = CancellationTokenSource.CreateLinkedTokenSource(ct);
            wait.CancelAfter(TimeSpan.FromSeconds(3));
            await Task.WhenAll(sockets.Select(async socket =>
            {
                try
                {
                    await socket.SendAsync(ask, new IPEndPoint(IPAddress.Parse("239.255.255.250"), 1900), wait.Token);
                    while (true)
                    {
                        var answer = await socket.ReceiveAsync(wait.Token);
                        if (Location(Encoding.ASCII.GetString(answer.Buffer), answer.RemoteEndPoint.Address) is { } at)
                            lock (found)
                                found[at] = answer.RemoteEndPoint.Address;
                    }
                }
                catch (Exception ex) when (ex is OperationCanceledException or SocketException) { } // time is up
            }));
        }
        finally
        {
            sockets.ForEach(s => s.Dispose());
        }
        ct.ThrowIfCancellationRequested();
        var devices = new List<DlnaDevice>();
        foreach (var at in found.Keys)
            try
            {
                if (Describe(await http.GetStringAsync(at, ct), at) is { } device)
                    devices.Add(device);
            }
            catch (Exception ex) when (ex is HttpRequestException or System.Xml.XmlException) { } // not one we can use
        return devices;
    }

    private static IEnumerable<IPAddress> LocalAddresses() =>
        System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == System.Net.NetworkInformation.OperationalStatus.Up && n.NetworkInterfaceType != System.Net.NetworkInformation.NetworkInterfaceType.Loopback)
            .SelectMany(n => n.GetIPProperties().UnicastAddresses)
            .Select(a => a.Address).Where(a => a.AddressFamily == AddressFamily.InterNetwork);

    /// <summary>The address of a device's description, only if it is on the machine that answered: no one can send us elsewhere.</summary>
    public static Uri? Location(string answer, IPAddress from)
    {
        var line = answer.Split('\n').FirstOrDefault(l => l.StartsWith("LOCATION:", StringComparison.OrdinalIgnoreCase));
        return line is not null && Uri.TryCreate(line[9..].Trim(), UriKind.Absolute, out var at) && at.Scheme == Uri.UriSchemeHttp
            && IPAddress.TryParse(at.Host, out var host) && host.Equals(from) ? at : null;
    }

    public static DlnaDevice? Describe(string xml, Uri at)
    {
        var document = XDocument.Parse(xml);
        var service = document.Descendants().Where(e => e.Name.LocalName == "service")
            .FirstOrDefault(s => s.Elements().Any(e => e.Name.LocalName == "serviceType" && e.Value.Trim() == Transport));
        var path = service?.Elements().FirstOrDefault(e => e.Name.LocalName == "controlURL")?.Value.Trim();
        var name = document.Descendants().FirstOrDefault(e => e.Name.LocalName == "friendlyName")?.Value.Trim();
        return path is not null && Uri.TryCreate(at, path, out var control) && control.Host == at.Host && control.Scheme == Uri.UriSchemeHttp
            ? new DlnaDevice(name is { Length: > 0 } ? name : at.Host, control) : null;
    }

    public static async Task Play(HttpClient http, DlnaDevice device, Uri file, CancellationToken ct)
    {
        await Send(http, device, "SetAVTransportURI", $"<CurrentURI>{SecurityElement.Escape(file.AbsoluteUri)}</CurrentURI><CurrentURIMetaData></CurrentURIMetaData>", ct);
        await Send(http, device, "Play", "<Speed>1</Speed>", ct);
    }

    public static Task Stop(HttpClient http, DlnaDevice device, CancellationToken ct) => Send(http, device, "Stop", "", ct);

    private static async Task Send(HttpClient http, DlnaDevice device, string action, string values, CancellationToken ct)
    {
        var body = $"<?xml version=\"1.0\"?><s:Envelope xmlns:s=\"http://schemas.xmlsoap.org/soap/envelope/\" s:encodingStyle=\"http://schemas.xmlsoap.org/soap/encoding/\"><s:Body><u:{action} xmlns:u=\"{Transport}\"><InstanceID>0</InstanceID>{values}</u:{action}></s:Body></s:Envelope>";
        using var request = new HttpRequestMessage(HttpMethod.Post, device.Control) { Content = new StringContent(body, Encoding.UTF8, "text/xml") };
        request.Headers.TryAddWithoutValidation("SOAPACTION", $"\"{Transport}#{action}\"");
        using var reply = await http.SendAsync(request, ct);
        reply.EnsureSuccessStatusCode();
    }
}

/// <summary>Hands one file to one device: only its address may connect, and only under a name made up for this once.</summary>
public sealed class CastServer : IDisposable
{
    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _stop = new();
    private readonly string _file, _path, _type;
    private readonly IPAddress _device;

    public Uri Address { get; }

    public CastServer(string file, IPAddress device, IPAddress? local = null)
    {
        (_file, _device) = (file, device);
        var extension = Path.GetExtension(file).ToLowerInvariant();
        _type = extension switch
        {
            ".mp4" or ".m4v" => "video/mp4", ".mkv" => "video/x-matroska", ".mov" => "video/quicktime", ".avi" => "video/x-msvideo", ".webm" => "video/webm",
            ".mp3" => "audio/mpeg", ".flac" => "audio/flac", ".m4a" => "audio/mp4", ".wav" => "audio/wav", ".ogg" or ".opus" => "audio/ogg",
            ".jpg" or ".jpeg" => "image/jpeg", ".png" => "image/png", _ => "application/octet-stream",
        };
        if (local is null)
        {
            using var probe = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            probe.Connect(device, 9); // sends nothing; picks the address of ours that faces the device
            local = ((IPEndPoint)probe.LocalEndPoint!).Address;
        }
        _listener = new TcpListener(local, 0);
        _listener.Start();
        _path = $"/{Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16))}{extension}";
        Address = new Uri($"http://{local}:{((IPEndPoint)_listener.LocalEndpoint).Port}{_path}");
        _ = Accept();
    }

    private async Task Accept()
    {
        try
        {
            while (true)
                _ = Serve(await _listener.AcceptTcpClientAsync(_stop.Token));
        }
        catch (Exception ex) when (ex is OperationCanceledException or SocketException or ObjectDisposedException) { }
    }

    private async Task Serve(TcpClient client)
    {
        try
        {
            using (client)
            {
                if (!((IPEndPoint)client.Client.RemoteEndPoint!).Address.Equals(_device))
                    return;
                var stream = client.GetStream();
                var head = new byte[8192];
                var length = 0;
                while (Encoding.ASCII.GetString(head, 0, length).IndexOf("\r\n\r\n", StringComparison.Ordinal) < 0)
                {
                    var read = await stream.ReadAsync(head.AsMemory(length), _stop.Token);
                    if (read == 0 || (length += read) == head.Length)
                        return;
                }
                var lines = Encoding.ASCII.GetString(head, 0, length).Split("\r\n");
                var request = lines[0].Split(' ');
                if (request.Length < 2 || request[0] is not ("GET" or "HEAD") || request[1] != _path)
                {
                    await Reply("HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
                    return;
                }
                await using var file = new FileStream(_file, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, true);
                var range = lines.FirstOrDefault(l => l.StartsWith("Range:", StringComparison.OrdinalIgnoreCase))?[6..].Trim();
                var (from, to) = Range(range, file.Length);
                if (from > to)
                {
                    await Reply($"HTTP/1.1 416 Range Not Satisfiable\r\nContent-Range: bytes */{file.Length}\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
                    return;
                }
                await Reply($"HTTP/1.1 {(range is null ? "200 OK" : "206 Partial Content")}\r\nContent-Type: {_type}\r\nContent-Length: {to - from + 1}\r\nAccept-Ranges: bytes\r\n"
                    + (range is null ? "" : $"Content-Range: bytes {from}-{to}/{file.Length}\r\n") + "transferMode.dlna.org: Streaming\r\nConnection: close\r\n\r\n");
                if (request[0] == "HEAD")
                    return;
                file.Position = from;
                var block = new byte[1 << 16];
                for (var left = to - from + 1; left > 0;)
                {
                    var read = await file.ReadAsync(block.AsMemory(0, (int)Math.Min(block.Length, left)), _stop.Token);
                    if (read == 0)
                        break;
                    await stream.WriteAsync(block.AsMemory(0, read), _stop.Token);
                    left -= read;
                }

                async Task Reply(string text) => await stream.WriteAsync(Encoding.ASCII.GetBytes(text), _stop.Token);
            }
        }
        catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException or ObjectDisposedException or UnauthorizedAccessException) { } // the TV hung up
    }

    /// <summary>The bytes asked for, both ends included; from past to for a range that cannot be given.</summary>
    public static (long From, long To) Range(string? header, long length)
    {
        if (header is null || !header.StartsWith("bytes=", StringComparison.Ordinal))
            return (0, length - 1);
        var ends = header[6..].Split(',')[0].Split('-');
        if (ends.Length != 2)
            return (0, length - 1);
        if (ends[0].Length == 0)
            return long.TryParse(ends[1], out var last) && last > 0 ? (Math.Max(0, length - last), length - 1) : (1, 0);
        if (!long.TryParse(ends[0], out var from) || from < 0 || from >= length)
            return (1, 0);
        return (from, long.TryParse(ends[1], out var to) ? Math.Min(to, length - 1) : length - 1);
    }

    public void Dispose()
    {
        _stop.Cancel();
        _listener.Stop();
    }
}
