using System.Net;
using DiscusDesktop.Core;
using Xunit;

namespace DiscusDesktop.Tests;

public sealed class SteamTests : IDisposable
{
    private const string Key = "0123456789ABCDEF0123456789ABCDEF", Id = "76561197960287930";
    private readonly string _dir = Directory.CreateTempSubdirectory("steam-").FullName;

    public SteamTests() => Directory.CreateDirectory(Path.Combine(_dir, "synced"));

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private sealed class Answers(HttpStatusCode code, string body) : HttpMessageHandler
    {
        public List<(string Address, string? Key)> Asked { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Asked.Add((request.RequestUri!.ToString(), request.Headers.TryGetValues("x-webapi-key", out var k) ? k.Single() : null));
            return Task.FromResult(new HttpResponseMessage(code) { Content = new StringContent(body) });
        }
    }

    private static (SteamClient Client, Answers Asked) Steam(string body, HttpStatusCode code = HttpStatusCode.OK)
    {
        var answers = new Answers(code, body);
        return (new SteamClient(new HttpClient(answers), Key), answers);
    }

    [Fact]
    public async Task GamesAreReadWithTheKeyInTheHeaderOnly()
    {
        var (steam, asked) = Steam("""{"response":{"game_count":3,"games":[{"appid":620,"name":"Portal 2","playtime_forever":99},{"appid":70,"name":"Half-Life"},{"appid":5}]}}""");
        var games = await steam.GamesAsync(Id);
        Assert.Equal([new SteamGame(70, "Half-Life"), new SteamGame(620, "Portal 2", 99)], games);
        var (address, key) = Assert.Single(asked.Asked);
        Assert.Equal(Key, key);
        Assert.DoesNotContain(Key, address);
        Assert.StartsWith("https://", address);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, "did not accept the key")]
    [InlineData(HttpStatusCode.Forbidden, "did not accept the key")]
    [InlineData(HttpStatusCode.TooManyRequests, "too many requests")]
    [InlineData(HttpStatusCode.Redirect, "could not answer")]
    [InlineData(HttpStatusCode.BadGateway, "could not answer")]
    public async Task ErrorsAreSaidWithoutTheKey(HttpStatusCode code, string says)
    {
        var error = await Assert.ThrowsAsync<SteamException>(() => Steam("<html>", code).Client.GamesAsync(Id));
        Assert.Contains(says, error.Message);
        Assert.DoesNotContain(Key, error.ToString());
    }

    [Fact]
    public async Task AHiddenAccountIsNotAnEmptyOne()
    {
        Assert.Contains("Privacy", (await Assert.ThrowsAsync<SteamException>(() => Steam("""{"response":{}}""").Client.GamesAsync(Id))).Message);
        Assert.Empty(await Steam("""{"response":{"game_count":0}}""").Client.GamesAsync(Id));
        foreach (var odd in new[] { "not json", "[]", """{"response":[]}""" })
            await Assert.ThrowsAsync<SteamException>(() => Steam(odd).Client.GamesAsync(Id));
    }

    [Theory]
    [InlineData(Id)]
    [InlineData(" https://steamcommunity.com/profiles/76561197960287930/ ")]
    [InlineData("steamcommunity.com/profiles/76561197960287930")]
    public async Task ANumberOrProfileLinkNeedsNoQuestion(string typed)
    {
        var (steam, asked) = Steam("");
        Assert.Equal(Id, await steam.FindIdAsync(typed));
        Assert.Empty(asked.Asked);
    }

    [Fact]
    public async Task AProfileNameIsLookedUp()
    {
        var (steam, asked) = Steam("""{"response":{"steamid":"ID","success":1}}""".Replace("ID", Id));
        Assert.Equal(Id, await steam.FindIdAsync("https://steamcommunity.com/id/some_name/"));
        Assert.EndsWith("vanityurl=some_name", Assert.Single(asked.Asked).Address);
        await Assert.ThrowsAsync<SteamException>(() => Steam("""{"response":{"success":42,"message":"No match"}}""").Client.FindIdAsync("nobody"));
        await Assert.ThrowsAsync<SteamException>(() => Steam("").Client.FindIdAsync("https://example.com/id/x"));
    }

    [Fact]
    public void TheListIsKeptSharedAndForgotten()
    {
        var synced = Path.Combine(_dir, "synced");
        string[] Shared() => Directory.GetFiles(synced, "*", SearchOption.AllDirectories);
        var settings = Path.Combine(_dir, "pc");
        var list = new SteamList(settings, synced, share: true);
        Assert.Empty(Shared());
        list.Keep([new SteamGame(620, "Portal 2", 754)], share: true);
        Assert.Equal("Portal 2", Assert.Single(new SteamList(settings, synced, share: true).Games).Title);

        var lines = File.ReadAllLines(Assert.Single(Shared()));
        Assert.StartsWith("""{"type":"discus-steam","version":1,""", lines[0]);
        Assert.Equal("""{"appId":620,"title":"Portal 2","minutes":754}""", lines[1]);

        Assert.True(list.Share(false));
        Assert.Empty(Shared());
        Assert.Single(list.Games); // still here on the PC
        list.Share(true);
        Assert.True(list.Forget());
        Assert.Empty(Shared());
        Assert.Empty(new SteamList(settings, synced, share: true).Games);
        Assert.Empty(Shared());
    }

    [Fact]
    public void OnlyARealKeyIsTaken()
    {
        Assert.True(SteamClient.IsKey(Key));
        Assert.False(SteamClient.IsKey(Key + "0"));
        Assert.False(SteamClient.IsKey("my password"));
    }
}
