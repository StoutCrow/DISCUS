using DiscusDesktop.Core;
using DiscusDesktop.Core.Subsonic;

namespace DiscusDesktop.Tests;

/// <summary>Exercises SubsonicClient against the local DiscusDesktop.MockServer (tools\DiscusDesktop.MockServer, run on :5216).</summary>
[Collection("MockStars")] // one at a time: they read and change the mock server's stars
public class SubsonicClientTests
{
    private static SubsonicClient CreateClient() => new(
        new HttpClient(),
        new SubsonicCredentials { ServerUrl = "http://localhost:5216", Username = "test", Password = "test" });

    [Fact]
    public async Task Ping_ReturnsOk()
    {
        var client = CreateClient();
        var ok = await client.PingAsync();
        Assert.True(ok);
    }

    [Theory]
    [InlineData("music.example.com", "https://music.example.com")]
    [InlineData("  host:4533/music/ ", "https://host:4533/music")]
    [InlineData("http://localhost:5216//", "http://localhost:5216")]
    [InlineData("https://h/base", "https://h/base")]
    [InlineData("", "")]
    public void NormalizeUrl_AddsHttpsAndTrimsSlashes(string input, string expected) =>
        Assert.Equal(expected, SubsonicClient.NormalizeUrl(input));

    [Fact]
    public async Task Ping_WithoutScheme_OrTrailingSlash_StillBuildsTheRightUrls()
    {
        var client = new SubsonicClient(new HttpClient(),
            new SubsonicCredentials { ServerUrl = "http://localhost:5216/music/", Username = "test", Password = "test" });
        Assert.True(await client.PingAsync());
        Assert.StartsWith("http://localhost:5216/music/rest/stream.view?", client.BuildStreamUrl("sg-1"));
        Assert.StartsWith("https://example.org/rest/",
            new SubsonicClient(new HttpClient(), new SubsonicCredentials { ServerUrl = "example.org/", Username = "u", Password = "p" })
                .BuildStreamUrl("x"));
    }

    [Fact]
    public async Task Ping_WrongLogin_ThrowsTheServersOwnMessage()
    {
        var client = new SubsonicClient(new HttpClient(),
            new SubsonicCredentials { ServerUrl = "http://localhost:5216", Username = "baduser", Password = "x" });
        var ex = await Assert.ThrowsAsync<SubsonicException>(() => client.PingAsync());
        Assert.Equal("Wrong username or password", ex.Message);
    }

    [Theory]
    [InlineData("http://localhost:5216/nothing-here")] // 404
    [InlineData("http://localhost:5216/html")]         // 200 with a web page
    public async Task Ping_NotAnApi_SuggestsABasePath(string url)
    {
        var client = new SubsonicClient(new HttpClient(),
            new SubsonicCredentials { ServerUrl = url, Username = "test", Password = "test" });
        var ex = await Assert.ThrowsAsync<SubsonicException>(() => client.PingAsync());
        Assert.Equal("No Subsonic API found. Does your server use a base path such as /music?", ex.Message);
    }

    [Fact]
    public async Task GetArtists_ReturnsFixtureArtist()
    {
        var client = CreateClient();
        var artists = await client.GetArtistsAsync();
        Assert.Equal(["Test Artist", "Second Artist"], artists.Select(a => a.Name));
        Assert.All(artists, a => Assert.Equal(TrackSource.Server, a.Source));
    }

    [Fact]
    public async Task GetArtistAlbums_ReturnsFixtureAlbum()
    {
        var client = CreateClient();
        var artists = await client.GetArtistsAsync();
        var albums = await client.GetArtistAlbumsAsync(artists[0].Id);
        var album = Assert.Single(albums);
        Assert.Equal("Test Album", album.Name);
    }

    [Fact]
    public async Task GetAlbumTracks_ReturnsFixtureSongsWithStreamUrls()
    {
        var client = CreateClient();
        var artists = await client.GetArtistsAsync();
        var albums = await client.GetArtistAlbumsAsync(artists[0].Id);
        var tracks = await client.GetAlbumTracksAsync(albums[0].Id);

        Assert.Equal(2, tracks.Count);
        Assert.Equal("Mock Song One", tracks[0].Title);
        Assert.Equal(TimeSpan.FromSeconds(4), tracks[0].Duration);
        Assert.Equal("Rock", tracks[0].Genre);
        Assert.True(tracks[0].Starred);
        Assert.False(tracks[1].Starred);
        Assert.Equal("cv-1", tracks[0].CoverArtId);
        Assert.StartsWith("http://localhost:5216/rest/stream.view?id=sg-1", tracks[0].PlaybackUri);
    }
}

