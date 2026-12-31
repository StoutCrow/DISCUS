using System.Security.Cryptography;
using System.Text.Json.Nodes;
using DiscusDesktop.Core.Flick;

namespace DiscusDesktop.Tests;

/// <summary>Pairing a TV by comparing a number.</summary>
public sealed partial class FlickTests
{
    private readonly List<string> _tvNumbers = [];

    private static readonly byte[] TvNonce = [.. Enumerable.Range(1, 16).Select(i => (byte)i)];

    private (FlickServer Server, FlickStore Store) StartForTv(TimeSpan? window = null)
    {
        var store = Store("tv");
        var server = new FlickServer(store, "Test PC", System.Net.IPAddress.Loopback)
        {
            ConfirmPair = _ => Task.FromResult(false),
            ConfirmTv = (name, number) =>
            {
                lock (_tvNumbers)
                    _tvNumbers.Add(number);
                return _ask(name);
            },
            Received = (_, _, _) => Task.FromResult(new FlickResult(true)),
            InviteLife = window ?? TimeSpan.FromMinutes(2),
        };
        server.Start();
        _open.Add(server);
        return (server, store);
    }

    private static JsonObject Ask(byte[] nonce, string name = "Living room") => new()
    {
        ["type"] = "pair-ask", ["v"] = 1, ["id"] = "a1", ["device"] = "tv-1", ["name"] = name,
        ["commit"] = FlickStore.Base64Url(SHA256.HashData(nonce)),
    };

    private static JsonObject Reveal(byte[] nonce) =>
        new() { ["type"] = "pair-reveal", ["v"] = 1, ["id"] = "a1", ["nonce"] = FlickStore.Base64Url(nonce) };

    private static byte[] FromBase64Url(string text) =>
        Convert.FromBase64String(text.Replace('-', '+').Replace('_', '/').PadRight((text.Length + 3) / 4 * 4, '='));

    [Fact]
    public async Task A_tv_pairs_when_both_screens_show_the_same_number()
    {
        var (server, store) = StartForTv();
        server.OpenTvPairing();
        using var tv = await Connect(server, store);
        await tv.SendAsync(Ask(TvNonce));
        var theirs = await tv.ReadAsync();
        Assert.Equal("pair-nonce", (string?)theirs!["type"]);
        await tv.SendAsync(Reveal(TvNonce));
        var paired = await tv.ReadAsync();
        Assert.Equal("paired", (string?)paired!["type"]);
        var shown = FlickServer.TvNumber(store.Certificate.RawData, FromBase64Url((string)theirs["nonce"]!), TvNonce, "tv-1", "Living room");
        Assert.Equal(shown, Assert.Single(_tvNumbers));
        Assert.NotNull(store.Check("tv-1", (string)paired["token"]!));
    }

    [Fact]
    public void A_machine_in_the_middle_makes_the_screens_differ()
    {
        // the TV sees the middle machine's certificate, the PC uses its own
        var pc = Store("pc-a");
        var middle = Store("pc-b");
        var nonce = new byte[16];
        var onPc = FlickServer.TvNumber(pc.Certificate.RawData, nonce, TvNonce, "tv-1", "Living room");
        Assert.NotEqual(onPc, FlickServer.TvNumber(middle.Certificate.RawData, nonce, TvNonce, "tv-1", "Living room"));
        // and it cannot pass the TV off under another name
        Assert.NotEqual(onPc, FlickServer.TvNumber(pc.Certificate.RawData, nonce, TvNonce, "tv-1", "Kitchen"));
        Assert.NotEqual(onPc, FlickServer.TvNumber(pc.Certificate.RawData, nonce, TvNonce, "tv-2", "Living room"));
    }

    [Fact]
    public async Task A_reveal_that_was_not_promised_ends_the_window()
    {
        var (server, store) = StartForTv();
        server.OpenTvPairing();
        using var tv = await Connect(server, store);
        await tv.SendAsync(Ask(TvNonce));
        await tv.ReadAsync();
        await tv.SendAsync(Reveal(new byte[16])); // chosen after seeing the PC's
        Assert.Equal("pair-refused", (string?)(await tv.ReadAsync())!["type"]);
        Assert.Empty(_tvNumbers);
        using var again = await Connect(server, store);
        await again.SendAsync(Ask(TvNonce));
        Assert.Equal("expired", (string?)(await again.ReadAsync())!["reason"]);
    }

    [Fact]
    public async Task A_refusal_ends_the_window()
    {
        _ask = _ => Task.FromResult(false);
        var (server, store) = StartForTv();
        server.OpenTvPairing();
        using var tv = await Connect(server, store);
        await tv.SendAsync(Ask(TvNonce));
        await tv.ReadAsync();
        await tv.SendAsync(Reveal(TvNonce));
        Assert.Equal("declined", (string?)(await tv.ReadAsync())!["reason"]);
        using var again = await Connect(server, store);
        await again.SendAsync(Ask(TvNonce));
        Assert.Equal("expired", (string?)(await again.ReadAsync())!["reason"]);
        Assert.Empty(store.Phones);
    }

    [Fact]
    public async Task No_tv_is_heard_outside_the_window()
    {
        var (server, store) = StartForTv(window: TimeSpan.FromMilliseconds(50));
        using (var early = await Connect(server, store))
        {
            await early.SendAsync(Ask(TvNonce));
            Assert.Equal("expired", (string?)(await early.ReadAsync())!["reason"]);
        }
        server.OpenTvPairing();
        await Task.Delay(200);
        using var late = await Connect(server, store);
        await late.SendAsync(Ask(TvNonce));
        Assert.Equal("expired", (string?)(await late.ReadAsync())!["reason"]);
        Assert.Empty(_tvNumbers);
    }
}
