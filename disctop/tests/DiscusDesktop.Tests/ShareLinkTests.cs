using System.Net;
using System.Text;
using DiscusDesktop.Core.Subsonic;

namespace DiscusDesktop.Tests;

public class ShareLinkTests
{
    private sealed class Fake(string body, HttpStatusCode code = HttpStatusCode.OK) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(code) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
    }

    private static SubsonicClient Client(string url, HttpStatusCode code = HttpStatusCode.OK) => new(
        new HttpClient(new Fake("""{"subsonic-response":{"status":"ok","shares":{"share":[{"url":"URL"}]}}}""".Replace("URL", url), code)),
        new SubsonicCredentials { ServerUrl = "https://music.example", Username = "me", Password = "secret" });

    [Fact]
    public async Task GivesTheServersLink() =>
        Assert.Equal("https://music.example/share/abc", await Client("https://music.example/share/abc").CreateShareAsync("1"));

    [Theory]
    [InlineData("https://me:secret@music.example/share/abc")]
    [InlineData("https://music.example/rest/stream?u=me&t=abc&s=def")]
    [InlineData("file:///c:/x")]
    public async Task RefusesALinkThatCarriesTheLogin(string url) =>
        await Assert.ThrowsAsync<SubsonicException>(() => Client(url).CreateShareAsync("1"));

    [Fact]
    public async Task SaysSoWhenSharingIsOff() =>
        Assert.Contains("turned off", (await Assert.ThrowsAsync<SubsonicException>(
            () => Client("", HttpStatusCode.NotImplemented).CreateShareAsync("1"))).Message);
}
