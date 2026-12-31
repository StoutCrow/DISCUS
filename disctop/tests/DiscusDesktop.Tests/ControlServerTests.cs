using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using DiscusDesktop.Core;

namespace DiscusDesktop.Tests;

public sealed class ControlServerTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"discus-control-{Guid.NewGuid():N}", "control.json");
    private readonly List<ControlRequest> _asked = [];
    private readonly ControlServer _server;

    public ControlServerTests() => _server = new ControlServer(_path, r =>
    {
        _asked.Add(r);
        return r.Cmd == "star" ? throw new InvalidOperationException("secret path C:\\music") : Task.FromResult(new JsonObject { ["ok"] = true });
    }, TimeSpan.FromMilliseconds(500));

    public void Dispose()
    {
        _server.Dispose();
        Directory.Delete(Path.GetDirectoryName(_path)!, true);
    }

    private sealed class Client : IDisposable
    {
        private readonly TcpClient _tcp;
        private readonly StreamReader _reader;

        public Client(int port)
        {
            _tcp = new TcpClient();
            _tcp.Connect(IPAddress.Loopback, port);
            _reader = new StreamReader(_tcp.GetStream());
        }

        public void Send(string line) => _tcp.GetStream().Write(Encoding.UTF8.GetBytes(line + "\n"));

        /// <summary>The next line, or null when the server has closed the connection.</summary>
        public async Task<string?> ReadAsync()
        {
            try
            {
                return await _reader.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(5));
            }
            catch (IOException)
            {
                return null;
            }
        }

        public void Dispose() => _tcp.Dispose();
    }

    private string Token => (string)JsonNode.Parse(File.ReadAllText(_path))!["token"]!;

    private async Task<Client> SignedInAsync()
    {
        var client = new Client(_server.EndPoint.Port);
        client.Send($"{{\"token\":\"{Token}\"}}");
        Assert.Equal("{\"ok\":true}", await client.ReadAsync());
        return client;
    }

    [Fact]
    public void ListensOnThisPcOnly() => Assert.Equal(IPAddress.Loopback, _server.EndPoint.Address);

    [Theory]
    [InlineData("{\"token\":\"wrong\"}")]
    [InlineData("{\"cmd\":\"next\"}")]
    [InlineData("not json")]
    public async Task WithoutTheSecretNothingRuns(string first)
    {
        using var client = new Client(_server.EndPoint.Port);
        client.Send(first);
        client.Send("{\"cmd\":\"next\"}");
        Assert.Null(await client.ReadAsync());
        Assert.Empty(_asked);
    }

    [Fact]
    public async Task ASilentClientIsDropped()
    {
        using var client = new Client(_server.EndPoint.Port);
        Assert.Null(await client.ReadAsync());
    }

    [Fact]
    public async Task AnEndlessLineIsDropped()
    {
        using var client = await SignedInAsync();
        client.Send(new string('x', 10_000));
        Assert.Null(await client.ReadAsync());
    }

    [Fact]
    public async Task OnlyPlayerCommandsReachTheApp()
    {
        using var client = await SignedInAsync();
        client.Send("{\"id\":1,\"cmd\":\"deleteEverything\"}");
        Assert.Equal("{\"ok\":false,\"reply\":1}", await client.ReadAsync());
        client.Send("{\"id\":2,\"cmd\":\"volume\",\"delta\":-5000}");
        Assert.Equal("{\"ok\":true,\"reply\":2}", await client.ReadAsync());
        Assert.Equal(new ControlRequest("volume", -100), Assert.Single(_asked));
    }

    [Fact]
    public async Task AFailureDoesNotSayWhy()
    {
        using var client = await SignedInAsync();
        client.Send("{\"id\":3,\"cmd\":\"star\"}");
        Assert.Equal("{\"ok\":false,\"reply\":3}", await client.ReadAsync());
    }

    [Fact]
    public async Task StateReachesEarlyAndLateClients()
    {
        using var early = await SignedInAsync();
        _server.Publish(new JsonObject { ["playing"] = true });
        Assert.Equal("{\"state\":{\"playing\":true}}", await early.ReadAsync());
        using var late = await SignedInAsync();
        Assert.Equal("{\"state\":{\"playing\":true}}", await late.ReadAsync());
    }

    [Fact]
    public void ClosingRemovesItsOwnFileOnly()
    {
        File.WriteAllText(_path, "{\"port\":1,\"token\":\"another copy\"}");
        _server.Dispose();
        Assert.True(File.Exists(_path));
    }
}
