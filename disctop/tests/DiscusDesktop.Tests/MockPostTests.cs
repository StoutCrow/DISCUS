using System.Text.Json;

namespace DiscusDesktop.Tests;

/// <summary>The mock answers Subsonic calls as a GET query and as a form-encoded POST (OpenSubsonic formPost), like the Android client sends them.</summary>
[Collection("MockStars")] // one at a time: they read and change the mock server's stars
public class MockPostTests
{
    private static readonly HttpClient Http = new();
    private const string Base = "http://localhost:5216/rest/";

    private static async Task<JsonElement> Post(string call, params (string, string)[] form)
    {
        var fields = form.Append(("u", "test")).Append(("f", "json")).Select(p => new KeyValuePair<string, string>(p.Item1, p.Item2));
        var resp = await Http.PostAsync($"{Base}{call}.view", new FormUrlEncodedContent(fields));
        Assert.True(resp.IsSuccessStatusCode, $"POST {call}: HTTP {(int)resp.StatusCode}");
        return JsonDocument.Parse(await resp.Content.ReadAsStringAsync()).RootElement.GetProperty("subsonic-response").Clone();
    }

    private static async Task<JsonElement> Get(string call)
    {
        var json = await Http.GetStringAsync($"{Base}{call}{(call.Contains('?') ? "&" : "?")}u=test&f=json");
        return JsonDocument.Parse(json).RootElement.GetProperty("subsonic-response").Clone();
    }

    [Fact]
    public async Task LongPlaylist_IsSavedWhole()
    {
        var client = new DiscusDesktop.Core.Subsonic.SubsonicClient(new HttpClient(),
            new DiscusDesktop.Core.Subsonic.SubsonicCredentials { ServerUrl = "http://localhost:5216", Username = "test", Password = "test" });
        var id = (await client.CreatePlaylistAsync("Long", Enumerable.Repeat("sg-1", 510)))!;
        try
        {
            Assert.Equal(510, (await Get($"getPlaylist.view?id={id}")).GetProperty("playlist").GetProperty("songCount").GetInt32());
        }
        finally
        {
            await client.DeletePlaylistAsync(id);
        }
    }

    [Fact]
    public async Task PlaylistCrud_WorksOverFormPost_WithRepeatedParameters()
    {
        var made = await Post("createPlaylist", ("name", "Posted"), ("songId", "sg-1"), ("songId", "sg-3"));
        Assert.Equal("ok", made.GetProperty("status").GetString());
        var id = made.GetProperty("playlist").GetProperty("id").GetString()!;
        try
        {
            Assert.Equal(2, made.GetProperty("playlist").GetProperty("songCount").GetInt32());
            Assert.Equal("ok", (await Post("updatePlaylist", ("playlistId", id), ("name", "Renamed"), ("songIdToAdd", "sg-2"))).GetProperty("status").GetString());
            var got = (await Get($"getPlaylist.view?id={id}")).GetProperty("playlist");
            Assert.Equal("Renamed", got.GetProperty("name").GetString());
            Assert.Equal(3, got.GetProperty("songCount").GetInt32());
        }
        finally
        {
            Assert.Equal("ok", (await Post("deletePlaylist", ("id", id))).GetProperty("status").GetString());
        }
        Assert.Equal("failed", (await Get($"getPlaylist.view?id={id}")).GetProperty("status").GetString());
    }

    [Fact]
    public async Task StarScrobbleAndQueryStayWorking_OverPost()
    {
        Assert.Equal("ok", (await Post("unstar", ("id", "sg-1"))).GetProperty("status").GetString());
        var songs = (await Get("getStarred2.view")).GetProperty("starred2");
        Assert.False(songs.TryGetProperty("song", out var s) && s.GetArrayLength() > 0 && s.EnumerateArray().Any(x => x.GetProperty("id").GetString() == "sg-1"));
        Assert.Equal("ok", (await Post("star", ("id", "sg-1"))).GetProperty("status").GetString());
        Assert.Equal("ok", (await Post("scrobble", ("id", "sg-1"), ("submission", "false"))).GetProperty("status").GetString());
        // a query string on a POST still counts
        var resp = await Http.PostAsync($"{Base}ping.view?u=test&f=json", new FormUrlEncodedContent([]));
        Assert.True(resp.IsSuccessStatusCode);
    }

    [Fact]
    public async Task SetRating_ShowsAsUserRating_OnSongsAlbumsAndArtists_AndClears()
    {
        foreach (var (id, read) in new (string, Func<Task<JsonElement>>)[]
        {
            ("sg-2", async () => (await Get("getAlbum.view?id=al-1")).GetProperty("album").GetProperty("song").EnumerateArray().First(x => x.GetProperty("id").GetString() == "sg-2")),
            ("al-2", async () => (await Get("getAlbum.view?id=al-2")).GetProperty("album")),
            ("ar-2", async () => (await Get("getArtist.view?id=ar-2")).GetProperty("artist")),
        })
        {
            Assert.Equal("ok", (await Post("setRating", ("id", id), ("rating", "4"))).GetProperty("status").GetString());
            Assert.Equal(4, (await read()).GetProperty("userRating").GetInt32());
            Assert.Equal("ok", (await Get($"setRating.view?id={id}&rating=0")).GetProperty("status").GetString());
            var cleared = await read();
            Assert.True(!cleared.TryGetProperty("userRating", out var r) || r.ValueKind == JsonValueKind.Null);
        }
        Assert.Equal("failed", (await Get("setRating.view?id=sg-1&rating=9")).GetProperty("status").GetString());
    }

    [Fact]
    public async Task MusicBrainzIds_AreStableGuids_OnSongsAlbumsAndArtists()
    {
        var album = (await Get("getAlbum.view?id=al-1")).GetProperty("album");
        var song = album.GetProperty("song")[0];
        Assert.True(Guid.TryParse(song.GetProperty("musicBrainzId").GetString(), out var a));
        Assert.True(Guid.TryParse(album.GetProperty("musicBrainzId").GetString(), out _));
        var again = (await Get("getAlbum.view?id=al-1")).GetProperty("album").GetProperty("song")[0];
        Assert.Equal(a, Guid.Parse(again.GetProperty("musicBrainzId").GetString()!));
        Assert.True(Guid.TryParse((await Get("getArtist.view?id=ar-1")).GetProperty("artist").GetProperty("musicBrainzId").GetString(), out _));
    }

    [Fact]
    public async Task OpenSubsonicExtensions_DeclareLyricsAndFormPost()
    {
        var ext = (await Get("getOpenSubsonicExtensions.view")).GetProperty("openSubsonicExtensions");
        var names = ext.EnumerateArray().Select(e => e.GetProperty("name").GetString()).ToList();
        Assert.Contains("songLyrics", names);
        Assert.Contains("formPost", names);
        Assert.All(ext.EnumerateArray(), e => Assert.True(e.GetProperty("versions").GetArrayLength() > 0));
    }
}
