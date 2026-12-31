using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;

namespace DiscusDesktop.Core;

/// <summary>One thing a control client may ask for. Anything outside <see cref="ControlServer.Commands"/> never gets here.</summary>
public sealed record ControlRequest(string Cmd, int Delta = 0, string? List = null);

/// <summary>The player controls offered to the Stream Deck plugin: newline-delimited JSON over a loopback socket.
/// The port and a secret made at each start are written to a file in the settings folder; the first line a client
/// sends must carry that secret. Only the player commands below exist.</summary>
public sealed class ControlServer : IDisposable
{
    public static readonly IReadOnlySet<string> Commands =
        new HashSet<string> { "playPause", "next", "previous", "volume", "shuffle", "repeat", "star", "lists", "play" };

    private const int MaxLine = 4096;
    private const int MaxClients = 8;

    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stop = new();
    private readonly Func<ControlRequest, Task<JsonObject>> _handle;
    private readonly TimeSpan _authTimeout;
    private readonly string _infoPath;
    private readonly string _token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    private readonly object _gate = new();
    private readonly HashSet<Channel<string>> _clients = [];
    private string? _state;
    private int _connections;

    public IPEndPoint EndPoint => (IPEndPoint)_listener.LocalEndpoint;

    public ControlServer(string infoPath, Func<ControlRequest, Task<JsonObject>> handle, TimeSpan? authTimeout = null)
    {
        _infoPath = infoPath;
        _handle = handle;
        _authTimeout = authTimeout ?? TimeSpan.FromSeconds(5);
        _listener.Start();
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(infoPath)!);
            File.WriteAllText(infoPath, new JsonObject { ["port"] = EndPoint.Port, ["token"] = _token }.ToJsonString());
        }
        catch
        {
            _listener.Stop();
            throw;
        }
        _ = AcceptAsync();
    }

    /// <summary>Sends the player's state to every signed-in client, and to each new one; an unchanged state is not sent again.</summary>
    public void Publish(JsonObject state)
    {
        var line = new JsonObject { ["state"] = state }.ToJsonString();
        lock (_gate)
        {
            if (line == _state)
                return;
            _state = line;
            foreach (var client in _clients)
                client.Writer.TryWrite(line);
        }
    }

    private async Task AcceptAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                var client = await _listener.AcceptTcpClientAsync(_stop.Token);
                if (Interlocked.Increment(ref _connections) > MaxClients)
                {
                    Interlocked.Decrement(ref _connections);
                    client.Dispose();
                }
                else
                    _ = ServeAsync(client);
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

    private async Task ServeAsync(TcpClient client)
    {
        // small and bounded: a client that stops reading loses old states, never grows the app's memory
        var outbox = Channel.CreateBounded<string>(new BoundedChannelOptions(16) { FullMode = BoundedChannelFullMode.DropOldest });
        using var gone = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        try
        {
            using var _ = client;
            var stream = client.GetStream();
            var reader = new LineReader(stream);
            using (var auth = CancellationTokenSource.CreateLinkedTokenSource(gone.Token))
            {
                auth.CancelAfter(_authTimeout);
                if (!IsToken(Parse(await reader.ReadAsync(auth.Token))?["token"]))
                    return;
            }
            outbox.Writer.TryWrite("{\"ok\":true}");
            lock (_gate)
            {
                if (_state is not null)
                    outbox.Writer.TryWrite(_state);
                _clients.Add(outbox);
            }
            var writing = WriteAsync(stream, outbox.Reader, gone.Token);
            while (await reader.ReadAsync(gone.Token) is { } line)
            {
                if (Parse(line) is not { } message)
                    break;
                outbox.Writer.TryWrite((await AnswerAsync(message)).ToJsonString());
            }
            gone.Cancel();
            await writing;
        }
        catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException or InvalidDataException or ObjectDisposedException)
        {
            // the client went away or sent nonsense: drop it
        }
        finally
        {
            gone.Cancel();
            lock (_gate)
                _clients.Remove(outbox);
            Interlocked.Decrement(ref _connections);
        }
    }

    private async Task<JsonObject> AnswerAsync(JsonObject message)
    {
        JsonObject reply;
        var cmd = message["cmd"] is JsonValue c && c.TryGetValue(out string? name) ? name : null;
        if (cmd is null || !Commands.Contains(cmd))
            reply = new() { ["ok"] = false };
        else
        {
            var delta = message["delta"] is JsonValue d && d.TryGetValue(out int by) ? Math.Clamp(by, -100, 100) : 0;
            var list = message["list"] is JsonValue l && l.TryGetValue(out string? id) ? id : null;
            try
            {
                reply = await _handle(new ControlRequest(cmd, delta, list));
            }
            catch (Exception)
            {
                reply = new() { ["ok"] = false }; // the reason stays in the app: it may name the server or a file
            }
        }
        reply["reply"] = message["id"] is JsonValue i && i.TryGetValue(out int number) ? number : 0;
        return reply;
    }

    private static async Task WriteAsync(Stream stream, ChannelReader<string> lines, CancellationToken ct)
    {
        try
        {
            await foreach (var line in lines.ReadAllAsync(ct))
                await stream.WriteAsync(Encoding.UTF8.GetBytes(line + "\n"), ct);
        }
        catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException or ObjectDisposedException)
        {
        }
    }

    private bool IsToken(JsonNode? sent) =>
        sent is JsonValue v && v.TryGetValue(out string? text)
        && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(text), Encoding.UTF8.GetBytes(_token));

    private static JsonObject? Parse(string? line)
    {
        try
        {
            return line is null ? null : JsonNode.Parse(line) as JsonObject;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public void Dispose()
    {
        if (_stop.IsCancellationRequested)
            return;
        _stop.Cancel();
        _listener.Stop();
        try
        {
            // another copy of the app may have written its own since: leave that one
            if (File.ReadAllText(_infoPath).Contains(_token, StringComparison.Ordinal))
                File.Delete(_infoPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>Lines with a length limit, which StreamReader does not have.</summary>
    private sealed class LineReader(Stream stream)
    {
        private readonly byte[] _buffer = new byte[MaxLine];
        private int _length;

        public async Task<string?> ReadAsync(CancellationToken ct)
        {
            while (true)
            {
                var end = Array.IndexOf(_buffer, (byte)'\n', 0, _length);
                if (end >= 0)
                {
                    var line = Encoding.UTF8.GetString(_buffer, 0, end);
                    _length -= end + 1;
                    Array.Copy(_buffer, end + 1, _buffer, 0, _length);
                    return line;
                }
                if (_length == _buffer.Length)
                    throw new InvalidDataException("Line too long.");
                var read = await stream.ReadAsync(_buffer.AsMemory(_length), ct);
                if (read == 0)
                    return null;
                _length += read;
            }
        }
    }
}
