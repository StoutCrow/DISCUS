using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Runtime.Versioning;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace DiscusDesktop.Core.Flick;

/// <param name="Rooms">It can play along with this PC (see <see cref="Flick.Rooms"/>).</param>
public sealed record FlickPhone(string Device, string Name, bool Rooms = false);

/// <summary>The PC's side of "flick to send": a WebSocket over TLS that paired phones connect to, used both ways.
/// Nothing is accepted before a phone has paired (with the one-time secret and a yes here) or shown its token.</summary>
[SupportedOSPlatform("windows")]
public sealed class FlickServer : IDisposable
{
    private const int MaxConnections = 8;
    private const int MaxHeader = 8192;
    private const int FailuresAllowed = 5;
    private const WebSocketCloseStatus UnknownToken = (WebSocketCloseStatus)4001;

    private readonly FlickStore _store;
    private readonly string _name;
    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _stop = new();
    private readonly object _gate = new();
    private readonly Dictionary<string, Connection> _connected = []; // by device
    private readonly Dictionary<IPAddress, (int Count, DateTime Until)> _failures = [];
    private readonly ConcurrentDictionary<string, (string Device, TaskCompletionSource<FlickResult> Answer)> _sent = new();
    private readonly Dictionary<string, FlickResult?> _handled = []; // the answer given; null while under way or cancelled
    private readonly Queue<string> _handledOrder = new();
    private (byte[] Secret, DateTime Until)? _invite;
    private DateTime _tvUntil; // until when one TV may ask to pair
    private (string Id, CancellationTokenSource Cancel)? _incoming;
    private int _connections;

    public TimeSpan FirstMessageTimeout { get; init; } = TimeSpan.FromSeconds(10);
    public TimeSpan SendTimeout { get; init; } = TimeSpan.FromSeconds(15);
    public TimeSpan Pause { get; init; } = TimeSpan.FromMinutes(1);
    public TimeSpan InviteLife { get; init; } = TimeSpan.FromMinutes(2);

    /// <summary>Whether a connection from the first address to the second (this PC's) is taken. When not set: from any private one.</summary>
    public Func<IPAddress, IPAddress, bool>? Admits { get; init; }

    /// <summary>"Pair with this phone?" The token is made only after a yes.</summary>
    public required Func<string, Task<bool>> ConfirmPair { get; init; }

    /// <summary>"Pair with this TV?" with the number both screens must show: (name, six digits). Not set: refused.</summary>
    public Func<string, string, Task<bool>>? ConfirmTv { get; init; }

    /// <summary>Plays (or loads) a queue a phone sent. Cancelling means the phone gave up before an answer: throw
    /// <see cref="OperationCanceledException"/> and leave things as they were.</summary>
    public required Func<FlickPhone, FlickHandoff, CancellationToken, Task<FlickResult>> Received { get; init; }

    /// <summary>Returns the current manifest bundle for <c>GET /sync/manifests</c>.</summary>
    public Func<FlickPhone, CancellationToken, Task<ManifestBundle>>? GetManifests { get; init; }

    /// <summary>Merges an incoming manifest bundle from <c>POST /sync/manifests</c> and returns the merged bundle.</summary>
    public Func<FlickPhone, ManifestBundle, CancellationToken, Task<ManifestBundle>>? MergeManifests { get; init; }

    /// <summary>A phone connected, left or paired.</summary>
    public event Action? Changed;

    /// <summary>An "ok" that came after the 15 seconds: (handoff id, result).</summary>
    public event Action<string, FlickResult>? LateResult;

    /// <summary>A device in the rooms said how it is doing, or someone pressed something on it: (device, message).</summary>
    public event Action<FlickPhone, JsonObject>? RoomSaid;

    /// <summary>A phone used as a remote asked for something (see <see cref="Remote"/>): (device, message).</summary>
    public event Action<FlickPhone, JsonObject>? RemoteSaid;

    /// <summary>Sends a room message when the device is connected; one that is lost is made good by the next.</summary>
    public void SendRoom(string device, JsonObject message) => Send(device, message);

    /// <summary>Sends a message when the device is connected, without waiting for it to arrive.</summary>
    public void Send(string device, JsonObject message)
    {
        Connection? to;
        lock (_gate)
            _connected.TryGetValue(device, out to);
        if (to is not null)
            _ = to.TrySendAsync(message);
    }

    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    public FlickServer(FlickStore store, string name, IPAddress address)
    {
        _store = store;
        _name = name;
        _listener = Listen(address, store.Port);
        store.Port = Port;
    }

    public void Start() => _ = AcceptAsync();

    /// <summary>The port used last time when it is still free, else one the system picks.</summary>
    private static TcpListener Listen(IPAddress address, int last)
    {
        if (last is > 0 and <= IPEndPoint.MaxPort)
        {
            // exclusive, so a port another program holds counts as taken rather than being shared with it
            var again = new TcpListener(address, last) { ExclusiveAddressUse = true };
            try
            {
                again.Start();
                return again;
            }
            catch (SocketException)
            {
                again.Stop();
            }
        }
        var listener = new TcpListener(address, 0) { ExclusiveAddressUse = true };
        listener.Start();
        return listener;
    }

    public IReadOnlyList<FlickPhone> ConnectedPhones
    {
        get
        {
            lock (_gate)
                return [.. _connected.Values.Select(c => c.Phone)];
        }
    }

    /// <summary>A link for one phone to pair with, good for two minutes and once. A new one replaces the old.</summary>
    public string Invite(string host)
    {
        var secret = RandomNumberGenerator.GetBytes(16);
        lock (_gate)
            _invite = (secret, DateTime.UtcNow + InviteLife);
        return $"discus://pair?v=1&id={Uri.EscapeDataString(_store.Id)}&name={Uri.EscapeDataString(_name)}&host={Uri.EscapeDataString(host)}"
            + $"&port={Port.ToString(CultureInfo.InvariantCulture)}&fp={_store.Fingerprint}&secret={FlickStore.Base64Url(secret)}";
    }

    /// <summary>For two minutes, one TV may ask to pair by comparing a number (a TV cannot scan a code).</summary>
    public void OpenTvPairing()
    {
        lock (_gate)
            _tvUntil = DateTime.UtcNow + InviteLife;
    }

    /// <summary>The six digits both screens show. The PC's certificate, both sides' random bytes and what the TV calls
    /// itself all go in, so a machine in the middle cannot make two screens agree.</summary>
    public static string TvNumber(byte[] certificate, byte[] pcNonce, byte[] tvNonce, string device, string name)
    {
        using var all = new MemoryStream();
        foreach (var part in new[] { "discus-tv-pair-1"u8.ToArray(), SHA256.HashData(certificate), pcNonce, tvNonce, Encoding.UTF8.GetBytes(device), Encoding.UTF8.GetBytes(name) })
        {
            all.WriteByte((byte)(part.Length >> 8)); // each with its length, so no part can pass for another
            all.WriteByte((byte)part.Length);
            all.Write(part);
        }
        var hash = SHA256.HashData(all.ToArray());
        return (System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(hash) % 1_000_000).ToString("D6", CultureInfo.InvariantCulture);
    }

    public void CancelInvite()
    {
        lock (_gate)
            _invite = null;
    }

    public void Unpair(string device)
    {
        _store.Unpair(device);
        Connection? open;
        lock (_gate)
            _connected.TryGetValue(device, out open);
        open?.Abort();
        Changed?.Invoke();
    }

    /// <summary>Sends a queue to a connected phone and waits for its answer. Null: no answer in time (the phone is told to
    /// drop it, and an answer that still comes raises <see cref="LateResult"/>).</summary>
    public async Task<FlickResult?> SendAsync(string device, FlickHandoff handoff)
    {
        Connection? to;
        lock (_gate)
            _connected.TryGetValue(device, out to);
        if (to is null)
            return FlickResult.Failed("error");
        var message = FlickMessages.Handoff(handoff);
        if (Encoding.UTF8.GetByteCount(message.ToJsonString()) > FlickMessages.MaxBytes)
            return FlickResult.Failed("error");
        var answer = new TaskCompletionSource<FlickResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _sent[handoff.Id] = (device, answer);
        using var limit = new CancellationTokenSource(SendTimeout);
        try
        {
            await to.SendAsync(message, limit.Token);
            var result = await answer.Task.WaitAsync(limit.Token);
            _sent.TryRemove(handoff.Id, out _);
            return result;
        }
        catch (OperationCanceledException)
        {
            if (!answer.TrySetCanceled() && answer.Task.IsCompletedSuccessfully)
            {
                _sent.TryRemove(handoff.Id, out _); // it arrived just in time
                return answer.Task.Result;
            }
            await to.TrySendAsync(new JsonObject { ["type"] = "handoff-cancel", ["v"] = 1, ["id"] = handoff.Id });
            return null; // the id stays in _sent, so a late answer is still known
        }
        catch (Exception ex) when (IsGone(ex))
        {
            _sent.TryRemove(handoff.Id, out _);
            return FlickResult.Failed("error");
        }
    }

    private static bool IsGone(Exception ex) =>
        ex is IOException or SocketException or WebSocketException or ObjectDisposedException or AuthenticationException or InvalidDataException;

    /// <summary>Loopback, the three private ranges and link-local: a phone on the same network, never the internet.</summary>
    public static bool IsPrivate(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
            address = address.MapToIPv4();
        if (address.AddressFamily != AddressFamily.InterNetwork)
            return false;
        var b = address.GetAddressBytes();
        return b[0] == 10 || b[0] == 127 || (b[0] == 172 && b[1] is >= 16 and < 32) || (b[0] == 192 && b[1] == 168) || (b[0] == 169 && b[1] == 254);
    }

    private async Task AcceptAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                var client = await _listener.AcceptTcpClientAsync(_stop.Token);
                if (client.Client.RemoteEndPoint is not IPEndPoint from || client.Client.LocalEndPoint is not IPEndPoint to
                    || !(Admits?.Invoke(from.Address, to.Address) ?? IsPrivate(from.Address)) || Paused(from.Address)
                    || Interlocked.Increment(ref _connections) > MaxConnections)
                {
                    if (_connections > MaxConnections)
                        Interlocked.Decrement(ref _connections);
                    client.Dispose();
                }
                else
                    _ = ServeAsync(client, from.Address);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex) when (ex is SocketException or ObjectDisposedException)
            {
                if (_stop.IsCancellationRequested)
                    return;
                await Task.Delay(200);
            }
        }
    }

    private bool Paused(IPAddress from)
    {
        lock (_gate)
            return _failures.TryGetValue(from, out var f) && f.Count >= FailuresAllowed && DateTime.UtcNow < f.Until;
    }

    private void Failed(IPAddress from)
    {
        lock (_gate)
        {
            var (count, until) = _failures.GetValueOrDefault(from);
            if (count >= FailuresAllowed && DateTime.UtcNow >= until)
                count = 0; // the pause is over
            _failures[from] = (count + 1, DateTime.UtcNow + Pause);
        }
    }

    private async Task ServeAsync(TcpClient client, IPAddress from)
    {
        Connection? connection = null;
        try
        {
            using var _ = client;
            client.NoDelay = true;
            using var first = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
            first.CancelAfter(FirstMessageTimeout);
            await using var tls = new SslStream(client.GetStream());
            await tls.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
            {
                ServerCertificate = _store.Certificate,
                EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
            }, first.Token);
            if (await ReadHttpRequestAsync(tls, first.Token) is not { } request || request.Fields.ContainsKey("Origin"))
                return;
            if (!TryUpgradeWebSocket(request, out var accept))
            {
                if (PathOf(request.Target) == ManifestSync.Endpoint)
                    await ServeManifestsAsync(tls, request, from, first.Token);
                else
                    await WriteStatusAsync(tls, 404, "Not Found", first.Token);
                return;
            }
            await tls.WriteAsync(Encoding.ASCII.GetBytes(
                $"HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: {accept}\r\n\r\n"), first.Token);
            using var socket = WebSocket.CreateFromStream(tls, new WebSocketCreationOptions
            {
                IsServer = true,
                KeepAliveInterval = TimeSpan.FromSeconds(20),
                KeepAliveTimeout = TimeSpan.FromSeconds(20),
            });
            connection = new Connection(socket);
            // the first message must say who this is; nothing else is read as anything
            var hello = await connection.ReceiveAsync(first.Token);
            first.CancelAfter(Timeout.InfiniteTimeSpan);
            if (hello is null || !await SignInAsync(connection, hello, from))
                return;
            while (await connection.ReceiveAsync(_stop.Token) is { } message)
                Handle(connection, message);
            await connection.AnswerCloseAsync();
        }
        catch (Exception ex) when (IsGone(ex) || ex is OperationCanceledException)
        {
            // the phone went away, left the screen or sent nonsense: drop it
        }
        finally
        {
            Interlocked.Decrement(ref _connections);
            if (connection is { Phone: not null })
            {
                bool removed;
                lock (_gate)
                    removed = _connected.GetValueOrDefault(connection.Phone.Device) == connection && _connected.Remove(connection.Phone.Device);
                if (removed)
                    Changed?.Invoke();
            }
        }
    }

    private async Task<bool> SignInAsync(Connection connection, JsonObject message, IPAddress from)
    {
        var type = FlickMessages.Text(message, "type");
        var device = FlickMessages.Text(message, "device");
        if (device is not { Length: > 0 and <= 64 })
        {
            Failed(from);
            return false;
        }
        if (type == "hello")
        {
            if (FlickMessages.Text(message, "token") is not { } token || _store.Check(device, token) is not { } known)
            {
                Failed(from);
                await connection.CloseAsync(UnknownToken); // the phone then forgets this PC
                return false;
            }
            Admit(connection, new FlickPhone(device, known.Name, FlickMessages.Number(message, "rooms") >= Rooms.Version));
            await connection.SendAsync(new JsonObject { ["type"] = "welcome", ["v"] = 1, ["name"] = _name, ["rooms"] = Rooms.Version, ["remote"] = Remote.Version }, _stop.Token);
            Changed?.Invoke();
            return true;
        }
        if (type == "pair-ask")
            return await PairTvAsync(connection, message, device, from);
        if (type != "pair")
        {
            Failed(from);
            return false;
        }
        if (!TakeInvite(FlickMessages.Text(message, "secret")))
        {
            Failed(from);
            await RefuseAsync(connection, "expired");
            return false;
        }
        var name = CleanName(FlickMessages.Text(message, "name"));
        return await AskAndPairAsync(connection, device, name, ConfirmPair(name));
    }

    /// <summary>A TV promises its random bytes before it sees the PC's, then shows them (see rooms.md, "Pairing a TV").
    /// Whatever goes wrong, the window is used up.</summary>
    private async Task<bool> PairTvAsync(Connection connection, JsonObject ask, string device, IPAddress from)
    {
        bool open;
        lock (_gate)
        {
            open = ConfirmTv is not null && DateTime.UtcNow <= _tvUntil;
            _tvUntil = default; // one try
        }
        var asked = FlickMessages.Text(ask, "name");
        if (!open || asked is null || Bytes(FlickMessages.Text(ask, "commit"), 32) is not { } commit)
        {
            Failed(from);
            await RefuseAsync(connection, "expired");
            return false;
        }
        var mine = RandomNumberGenerator.GetBytes(16);
        await connection.SendAsync(new JsonObject { ["type"] = "pair-nonce", ["v"] = 1, ["nonce"] = FlickStore.Base64Url(mine) }, _stop.Token);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        limit.CancelAfter(FirstMessageTimeout);
        var reveal = await connection.ReceiveAsync(limit.Token);
        if (reveal is null || FlickMessages.Text(reveal, "type") != "pair-reveal" || Bytes(FlickMessages.Text(reveal, "nonce"), 16) is not { } theirs
            || !CryptographicOperations.FixedTimeEquals(SHA256.HashData(theirs), commit))
        {
            Failed(from);
            await RefuseAsync(connection, "declined");
            return false;
        }
        var number = TvNumber(_store.Certificate.RawData, mine, theirs, device, asked);
        var name = CleanName(asked);
        return await AskAndPairAsync(connection, device, name, ConfirmTv!(name, number));
    }

    private static byte[]? Bytes(string? base64Url, int length)
    {
        if (base64Url is null || base64Url.Length > 64)
            return null;
        var text = base64Url.TrimEnd('=').Replace('-', '+').Replace('_', '/');
        var bytes = new byte[64];
        return Convert.TryFromBase64String(text.PadRight((text.Length + 3) / 4 * 4, '='), bytes, out var got) && got == length ? bytes[..got] : null;
    }

    private async Task<bool> AskAndPairAsync(Connection connection, string device, string name, Task<bool> yes)
    {
        // keep reading while the question is on screen: a phone that leaves, or talks out of turn, is not paired
        var next = connection.ReceiveAsync(_stop.Token);
        if (await Task.WhenAny(yes, next) == next)
            return false;
        if (!await yes)
        {
            await RefuseAsync(connection, "declined");
            return false;
        }
        var made = FlickStore.Base64Url(RandomNumberGenerator.GetBytes(32));
        _store.Pair(device, name, made);
        Admit(connection, new FlickPhone(device, name));
        connection.Pending = next; // the receive already under way is the first of the signed-in phone
        await connection.SendAsync(new JsonObject { ["type"] = "paired", ["v"] = 1, ["token"] = made }, _stop.Token);
        Changed?.Invoke();
        return true;
    }

    private async Task RefuseAsync(Connection connection, string reason)
    {
        await connection.SendAsync(new JsonObject { ["type"] = "pair-refused", ["reason"] = reason }, _stop.Token);
        await connection.CloseAsync();
    }

    private bool TakeInvite(string? secret)
    {
        lock (_gate)
        {
            if (_invite is not { } invite || secret is null || DateTime.UtcNow > invite.Until
                || !CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(FlickStore.Base64Url(invite.Secret)), Encoding.UTF8.GetBytes(secret.TrimEnd('='))))
                return false;
            _invite = null; // used up, whatever the answer
            return true;
        }
    }

    /// <summary>A phone's name as it may be shown in a question: one short line, nothing invisible.</summary>
    private static string CleanName(string? name)
    {
        var clean = new string([.. (name ?? "").Where(c => char.GetUnicodeCategory(c)
            is not (UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator))]).Trim();
        return clean.Length == 0 ? "a phone" : clean.Length > 40 ? clean[..40] : clean;
    }

    private void Admit(Connection connection, FlickPhone phone)
    {
        connection.Phone = phone;
        Connection? old;
        lock (_gate)
        {
            _connected.TryGetValue(phone.Device, out old);
            _connected[phone.Device] = connection;
        }
        old?.Abort();
    }

    private void Handle(Connection connection, JsonObject message)
    {
        var arrived = Rooms.Now; // first: a device works out this PC's clock from it
        var id = FlickMessages.Text(message, "id");
        if (id is null)
            return;
        switch (FlickMessages.Text(message, "type"))
        {
            case "clock" when Rooms.Clock(message, id, arrived) is { } answer:
                _ = connection.TrySendAsync(answer);
                break;
            case "room-state" or "room-do":
                RoomSaid?.Invoke(connection.Phone, message);
                break;
            case "remote-open" or "remote-close" or "remote-list" or "remote-cover" or "remote-do":
                RemoteSaid?.Invoke(connection.Phone, message);
                break;
            case "handoff":
                _ = ReceiveHandoffAsync(connection, id, message);
                break;
            case "handoff-cancel":
                lock (_gate)
                    if (_incoming is { } current && current.Id == id)
                        current.Cancel.Cancel();
                break;
            case "handoff-result" when _sent.TryGetValue(id, out var sent) && sent.Device == connection.Phone.Device:
                var result = FlickMessages.ReadResult(message);
                // cancelled: SendAsync gave up on it, so this is a late answer
                if (!sent.Answer.TrySetResult(result) && sent.Answer.Task.IsCanceled && _sent.TryRemove(id, out _))
                    LateResult?.Invoke(id, result);
                break;
        }
    }

    private async Task ReceiveHandoffAsync(Connection connection, string id, JsonObject message)
    {
        CancellationTokenSource? cancel = null;
        FlickResult? refused = null;
        FlickHandoff? handoff = null;
        lock (_gate)
        {
            if (_handled.TryGetValue(id, out var before))
            {
                if (before is not null) // the same answer again, without playing again
                    _ = connection.TrySendAsync(FlickMessages.Result(id, before));
                return;
            }
            _handled[id] = null;
            _handledOrder.Enqueue(id);
            if (_handledOrder.Count > 200)
                _handled.Remove(_handledOrder.Dequeue());
            if (_incoming is not null)
                refused = FlickResult.Failed("busy");
            else if ((handoff = FlickMessages.ReadHandoff(message)) is null)
                refused = FlickResult.Failed("error");
            else
            {
                cancel = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
                _incoming = (id, cancel);
            }
        }
        if (refused is not null)
        {
            lock (_gate)
                _handled[id] = refused;
            await connection.TrySendAsync(FlickMessages.Result(id, refused));
            return;
        }
        FlickResult? result;
        try
        {
            result = await Received(connection.Phone, handoff!, cancel!.Token);
        }
        catch (OperationCanceledException)
        {
            result = null; // the phone gave up and keeps playing: no answer
        }
        catch (Exception)
        {
            result = FlickResult.Failed("error"); // the reason stays here: it may name the server or a file
        }
        finally
        {
            lock (_gate)
                _incoming = null;
            cancel!.Dispose();
        }
        lock (_gate)
            _handled[id] = result;
        if (result is not null)
            await connection.TrySendAsync(FlickMessages.Result(id, result));
    }

    private sealed record HttpRequest(string Method, string Target, string Version, Dictionary<string, string> Fields);

    /// <summary>Reads an HTTP/1.1 request header a byte at a time so nothing after it (such as WebSocket frames or a POST body) is consumed.</summary>
    private static async Task<HttpRequest?> ReadHttpRequestAsync(Stream stream, CancellationToken ct)
    {
        var header = new byte[MaxHeader];
        var length = 0;
        while (length < 4 || !header.AsSpan(length - 4, 4).SequenceEqual("\r\n\r\n"u8))
        {
            if (length == header.Length || await stream.ReadAsync(header.AsMemory(length, 1), ct) == 0)
                return null;
            length++;
        }
        var lines = Encoding.ASCII.GetString(header, 0, length).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length == 0)
            return null;
        var parts = lines[0].Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 3 || !parts[2].StartsWith("HTTP/1.", StringComparison.Ordinal))
            return null;
        var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in lines.Skip(1))
            if (line.IndexOf(':') is var colon and > 0)
                fields[line[..colon].Trim()] = line[(colon + 1)..].Trim();
        return new HttpRequest(parts[0].ToUpperInvariant(), parts[1], parts[2], fields);
    }

    private static bool TryUpgradeWebSocket(HttpRequest request, out string accept)
    {
        accept = "";
        if (request.Method != "GET" || request.Target != "/" || request.Version != "HTTP/1.1"
            || !request.Fields.TryGetValue("Sec-WebSocket-Key", out var key)
            || !string.Equals(request.Fields.GetValueOrDefault("Upgrade"), "websocket", StringComparison.OrdinalIgnoreCase))
            return false;
        accept = Convert.ToBase64String(SHA1.HashData(Encoding.ASCII.GetBytes(key + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11")));
        return true;
    }

    private static string PathOf(string target)
    {
        var query = target.IndexOf('?');
        return query >= 0 ? target[..query] : target;
    }

    private async Task ServeManifestsAsync(Stream stream, HttpRequest request, IPAddress from, CancellationToken ct)
    {
        var device = request.Fields.GetValueOrDefault("X-Discus-Device") ?? request.Fields.GetValueOrDefault("X-Device");
        var token = BearerToken(request.Fields.GetValueOrDefault("Authorization")) ?? request.Fields.GetValueOrDefault("X-Discus-Token");
        if (device is not { Length: > 0 and <= 64 } || token is not { Length: > 0 } || _store.Check(device, token) is not { } known)
        {
            Failed(from);
            await WriteStatusAsync(stream, 401, "Unauthorized", ct);
            return;
        }
        var phone = new FlickPhone(device, known.Name);
        if (request.Method == "GET")
        {
            var bundle = GetManifests is not null ? await GetManifests(phone, _stop.Token) : new ManifestBundle();
            await WriteJsonAsync(stream, 200, "OK", ManifestSync.SerializeBytes(bundle), _stop.Token);
            return;
        }
        if (request.Method != "POST")
        {
            await WriteStatusAsync(stream, 405, "Method Not Allowed", ct);
            return;
        }
        if (!request.Fields.TryGetValue("Content-Length", out var rawLength)
            || !int.TryParse(rawLength, NumberStyles.None, CultureInfo.InvariantCulture, out var contentLength))
        {
            await WriteStatusAsync(stream, 400, "Bad Request", ct);
            return;
        }
        if (contentLength > FlickMessages.MaxBytes)
        {
            await WriteStatusAsync(stream, 413, "Content Too Large", ct);
            return;
        }
        var body = new byte[contentLength];
        if (contentLength > 0)
            await stream.ReadExactlyAsync(body, ct);
        ManifestBundle? incoming;
        try
        {
            incoming = ManifestSync.Deserialize(body);
        }
        catch (JsonException)
        {
            await WriteStatusAsync(stream, 400, "Bad Request", ct);
            return;
        }
        if (incoming is null)
        {
            await WriteStatusAsync(stream, 400, "Bad Request", ct);
            return;
        }
        if (MergeManifests is null)
        {
            await WriteStatusAsync(stream, 501, "Not Implemented", ct);
            return;
        }
        var merged = await MergeManifests(phone, incoming, _stop.Token);
        await WriteJsonAsync(stream, 200, "OK", ManifestSync.SerializeBytes(merged), _stop.Token);
    }

    private static string? BearerToken(string? authorization) =>
        authorization is not null && authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)
            ? authorization[7..].Trim()
            : null;

    private static async Task WriteStatusAsync(Stream stream, int code, string reason, CancellationToken ct) =>
        await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {code} {reason}\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"), ct);

    private static async Task WriteJsonAsync(Stream stream, int code, string reason, byte[] body, CancellationToken ct)
    {
        var head = Encoding.ASCII.GetBytes(
            $"HTTP/1.1 {code} {reason}\r\nContent-Type: application/json; charset=utf-8\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n");
        await stream.WriteAsync(head, ct);
        if (body.Length > 0)
            await stream.WriteAsync(body, ct);
    }

    public void Dispose()
    {
        if (_stop.IsCancellationRequested)
            return;
        _stop.Cancel();
        _listener.Stop();
        Connection[] open;
        lock (_gate)
            open = [.. _connected.Values];
        foreach (var c in open)
            c.Abort();
    }

    private sealed class Connection(WebSocket socket)
    {
        private readonly SemaphoreSlim _writing = new(1, 1);

        public FlickPhone Phone { get; set; } = null!;

        /// <summary>A receive that was started early; the next ReceiveAsync gives its message.</summary>
        public Task<JsonObject?>? Pending { get; set; }

        /// <summary>The next message; null when the other side closed, or sent too much or something that is not JSON.</summary>
        public Task<JsonObject?> ReceiveAsync(CancellationToken ct)
        {
            if (Pending is not { } early)
                return ReadAsync(ct);
            Pending = null;
            return early;
        }

        private async Task<JsonObject?> ReadAsync(CancellationToken ct)
        {
            var buffer = new byte[8192];
            using var whole = new MemoryStream();
            while (true)
            {
                var part = await socket.ReceiveAsync(buffer.AsMemory(), ct);
                if (part.MessageType != WebSocketMessageType.Text)
                    return null;
                if (whole.Length + part.Count > FlickMessages.MaxBytes)
                {
                    socket.Abort();
                    return null;
                }
                whole.Write(buffer, 0, part.Count);
                if (part.EndOfMessage)
                    return FlickMessages.Parse(whole.GetBuffer().AsSpan(0, (int)whole.Length));
            }
        }

        public async Task SendAsync(JsonObject message, CancellationToken ct)
        {
            var bytes = Encoding.UTF8.GetBytes(message.ToJsonString());
            await _writing.WaitAsync(ct);
            try
            {
                await socket.SendAsync(bytes.AsMemory(), WebSocketMessageType.Text, true, ct);
            }
            finally
            {
                _writing.Release();
            }
        }

        public async Task TrySendAsync(JsonObject message)
        {
            try
            {
                using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                await SendAsync(message, limit.Token);
            }
            catch (Exception ex) when (IsGone(ex) || ex is OperationCanceledException)
            {
            }
        }

        public async Task CloseAsync(WebSocketCloseStatus status = WebSocketCloseStatus.NormalClosure)
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            await socket.CloseOutputAsync(status, null, limit.Token);
        }

        /// <summary>Answers a close the other side asked for (a phone closes right after pairing).</summary>
        public Task AnswerCloseAsync() => socket.State == WebSocketState.CloseReceived ? CloseAsync() : Task.CompletedTask;

        public void Abort() => socket.Abort();
    }
}
