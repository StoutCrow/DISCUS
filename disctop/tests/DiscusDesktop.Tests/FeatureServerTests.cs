using System.Net.Http.Json;
using DiscusDesktop.Core;
using DiscusDesktop.Core.Local;
using DiscusDesktop.Core.Subsonic;

namespace DiscusDesktop.Tests;

/// <summary>Round-2 features against the local mock server on :5216 (lyrics, playlists, scrobble, radio, replayGain, downloads).</summary>
[Collection("MockStars")] // one at a time: they read and change the mock server's stars and dislikes
public class FeatureServerTests : IDisposable
{
    private static readonly HttpClient Http = new();
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "discus-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, true);
    }

    private static SubsonicClient Client() => new(Http,
        new SubsonicCredentials { ServerUrl = "http://localhost:5216", Username = "test", Password = "test" });

    private static LibraryService Service() => new() { Client = Client(), Timeout = TimeSpan.FromSeconds(5) };

    private static Track Server(string id) => Client().GetAlbumTracksAsync(id.StartsWith("sg-3") ? "al-2" : "al-1").Result.First(t => t.Id == id);

    [Fact]
    public async Task Lyrics_SyncedUnsyncedAndNone()
    {
        var s = Service();
        var synced = await s.LyricsAsync(Server("sg-1"));
        Assert.True(synced!.Synced);
        Assert.Equal(8, synced.Lines.Count);
        Assert.Equal("Walking down the quiet road", synced.Lines[0].Text);
        Assert.Equal(TimeSpan.FromSeconds(1), synced.Lines[1].Time);

        var plain = await s.LyricsAsync(Server("sg-2"));
        Assert.False(plain!.Synced);
        Assert.Equal("A plain verse, no timing", plain.Lines[0].Text);

        Assert.Null(await s.LyricsAsync(Server("sg-3")));
    }

    [Fact]
    public async Task Lyrics_ForLocalTracks_ComeFromTheSiblingLrc()
    {
        Directory.CreateDirectory(_dir);
        var wav = Path.Combine(_dir, "song.wav");
        File.WriteAllBytes(wav, await Http.GetByteArrayAsync(Server("sg-1").PlaybackUri));
        File.WriteAllText(Path.Combine(_dir, "song.lrc"), "[00:02.00]local line");
        var local = new LocalLibraryScanner().Scan(_dir).Single();
        var l = await Service().LyricsAsync(local);
        Assert.Equal("local line", l!.Lines[0].Text);
        Assert.Null(await new LibraryService().LyricsAsync(Server("sg-3"))); // no server, no lyrics
    }

    [Fact]
    public async Task Songs_CarryArtistIds_AndServerReplayGain()
    {
        var one = Server("sg-1");
        Assert.Equal("ar-1", one.ArtistId);
        Assert.Equal(-6, one.Gain!.TrackGain);
        Assert.Equal(0.9, one.Gain.AlbumPeak);
        Assert.Null(Server("sg-2").Gain);
        await Task.CompletedTask;
    }

    [Fact]
    public async Task Playlists_ListOpenCreateRenameAddRemoveDelete()
    {
        var s = Service();
        var (groups, message) = await s.PlaylistsAsync();
        Assert.Null(message);
        var mix = groups.Single(g => g.Name == "Mock Mix");
        Assert.Equal(GroupKind.Playlist, mix.Kind);
        Assert.Equal(["Mock Song One", "Third Song"], (await s.PlaylistTracksAsync(mix)).Tracks.Select(t => t.Title));

        var name = "Test " + Guid.NewGuid().ToString("N")[..6];
        Assert.Null(await s.CreatePlaylistAsync(name, [Server("sg-1")]));
        var made = (await s.PlaylistsAsync()).Groups.Single(g => g.Name == name);
        Assert.Equal(1, made.Count);

        Assert.Null(await s.AddToPlaylistAsync(made, Server("sg-2")));
        Assert.Equal(["Mock Song One", "Mock Song Two"], (await s.PlaylistTracksAsync(made)).Tracks.Select(t => t.Title));
        Assert.Null(await s.RemoveFromPlaylistAsync(made, 0));
        Assert.Equal(["Mock Song Two"], (await s.PlaylistTracksAsync(made)).Tracks.Select(t => t.Title));

        Assert.Null(await s.RenamePlaylistAsync(made, name + " renamed"));
        var renamed = (await s.PlaylistsAsync()).Groups.Single(g => g.Name == name + " renamed");
        Assert.Null(await s.DeletePlaylistAsync(renamed));
        Assert.DoesNotContain((await s.PlaylistsAsync()).Groups, g => g.Name.StartsWith(name));
    }

    [Fact]
    public async Task Playlists_LocalM3uListsAreReadOnly_AndRefuseLocalSongsOnTheServer()
    {
        Directory.CreateDirectory(_dir);
        var wav = Path.Combine(_dir, "mine.wav");
        File.WriteAllBytes(wav, await Http.GetByteArrayAsync(Server("sg-1").PlaybackUri));
        File.WriteAllText(Path.Combine(_dir, "Road trip.m3u8"), "#EXTM3U\nmine.wav\nmissing.mp3\n");
        var scanner = new LocalLibraryScanner();
        var s = Service();
        s.SetLocal(scanner.Scan(_dir));
        s.SetLocalPlaylists(scanner.ScanPlaylists(_dir));

        var local = (await s.PlaylistsAsync()).Groups.Single(g => g.Name == "Road trip");
        Assert.Null(local.ServerId);
        Assert.Equal("Local", local.Artist);
        Assert.Equal("Road trip · Local (2)", local.Label);
        Assert.Single((await s.PlaylistTracksAsync(local)).Tracks); // the missing file is skipped

        Assert.Equal(LibraryService.ReadOnlyMessage, await s.RenamePlaylistAsync(local, "x"));
        Assert.Equal(LibraryService.ReadOnlyMessage, await s.DeletePlaylistAsync(local));
        var server = (await s.PlaylistsAsync()).Groups.Single(g => g.Name == "Mock Mix");
        Assert.Equal(LibraryService.LocalNotAddable, await s.AddToPlaylistAsync(server, scanner.Scan(_dir).Single()));
    }

    [Fact]
    public async Task EmptyLists_WithoutAServer_SayHowToFillThem()
    {
        var s = new LibraryService();
        Assert.Contains("genre tag", (await s.GenresAsync()).Message);
        Assert.Contains("heart", (await s.StarredAsync()).Message);
    }

    [Fact]
    public async Task Playlists_WithoutAServer_SayWhatToDo()
    {
        var s = new LibraryService();
        var (groups, message) = await s.PlaylistsAsync();
        Assert.Empty(groups);
        Assert.Contains("Not connected", message);
        Assert.Contains("Connect", (await s.CreatePlaylistAsync("x", []))!);
    }

    [Fact]
    public async Task Scrobble_NowPlayingThenSubmission_ReachTheServer()
    {
        var id = "sg-2";
        var when = DateTimeOffset.UtcNow.AddMinutes(-1);
        var s = new Scrobbler(new ScrobbleQueue(Path.Combine(_dir, "q.json"))) { Client = Client() };
        var before = (await Http.GetFromJsonAsync<List<System.Text.Json.JsonElement>>("http://localhost:5216/test/scrobbles"))!.Count;
        await s.NowPlayingAsync(Server(id));
        await s.SubmitAsync(Server(id), when);
        var all = await Http.GetFromJsonAsync<List<System.Text.Json.JsonElement>>("http://localhost:5216/test/scrobbles");
        // other tests scrobble to the same server at the same time: keep this test's two
        var mine = all!.Skip(before).Where(e => e.GetProperty("id").GetString() == id
            && (!e.GetProperty("submission").GetBoolean() || e.GetProperty("time").GetInt64() == when.ToUnixTimeMilliseconds())).ToList();
        Assert.Equal(2, mine.Count);
        Assert.False(mine[0].GetProperty("submission").GetBoolean());
        Assert.True(mine[1].GetProperty("submission").GetBoolean());
        Assert.Equal(when.ToUnixTimeMilliseconds(), mine[1].GetProperty("time").GetInt64());
        Assert.Equal(0, s.Pending);
    }

    [Fact]
    public async Task Scrobble_UnreachableServer_KeepsThePlayQueued()
    {
        var dead = new SubsonicClient(new HttpClient { Timeout = TimeSpan.FromSeconds(2) },
            new SubsonicCredentials { ServerUrl = "http://localhost:1", Username = "t", Password = "t" });
        var s = new Scrobbler(new ScrobbleQueue(Path.Combine(_dir, "q.json"))) { Client = dead };
        await s.SubmitAsync(Server("sg-1"), DateTimeOffset.UtcNow);
        Assert.Equal(1, s.Pending);
        s.Client = Client(); // back online: the next flush sends it
        await s.FlushAsync();
        Assert.Equal(0, s.Pending);
    }

    [Fact]
    public async Task Mix_TakesTheServersSimilarAndGenreSongs_AndLeavesOutStrangers()
    {
        var s = Service();
        Directory.CreateDirectory(_dir);
        File.WriteAllBytes(Path.Combine(_dir, "x.wav"), await Http.GetByteArrayAsync(Server("sg-1").PlaybackUri));
        s.SetLocal(new LocalLibraryScanner().Scan(_dir)); // a local "x" with no artist or genre: nothing ties it to the seed
        var seed = Server("sg-1");
        var mix = await s.MixAsync(new MixRequest([seed]) { Exclude = new HashSet<string> { SongMix.SongKey(seed) } });
        var ids = mix.Select(p => p.Track.Id).ToList();
        Assert.DoesNotContain("sg-1", ids);
        Assert.Contains("sg-2", ids); // same artist and genre
        Assert.Contains("sg-3", ids); // the server calls it similar
        Assert.All(mix, p => Assert.Equal(TrackSource.Server, p.Track.Source));
        Assert.All(mix, p => Assert.NotEmpty(p.Why));
        Assert.Equal(ids.Count, ids.Distinct().Count());
    }

    [Fact]
    public async Task ShuffleAll_MixesServerAndLocalSongs()
    {
        var s = Service();
        Directory.CreateDirectory(_dir);
        File.WriteAllBytes(Path.Combine(_dir, "Homemade.wav"), await Http.GetByteArrayAsync(Server("sg-1").PlaybackUri));
        s.SetLocal(new LocalLibraryScanner().Scan(_dir));
        var all = await s.ShuffleAllAsync();
        Assert.Equal(4, all.Count);
        Assert.Contains(all, t => t.Source == TrackSource.Local);
        Assert.Equal(3, all.Count(t => t.Source == TrackSource.Server));
    }

    [Fact]
    public async Task Offline_KeepsSongs_PlaysFromThem_RespectsTheLimit_AndReleases()
    {
        var client = Client();
        var cache = new OfflineCache(_dir);
        var tracks = await client.GetAlbumTracksAsync("al-1");
        foreach (var t in tracks)
            Assert.Equal(DownloadResult.Done, await cache.DownloadAsync(t, client.BuildDownloadUrl(t.Id), Http, "album:al-1"));
        Assert.True(tracks.All(t => t.IsOffline));
        Assert.Equal(2, cache.Count);
        var file = cache.Resolve(tracks[0])!;
        Assert.True(File.Exists(file));
        Assert.Equal(DownloadResult.AlreadyKept, await cache.DownloadAsync(tracks[0], client.BuildDownloadUrl(tracks[0].Id), Http, "playlist:pl-1"));

        var again = new OfflineCache(_dir); // survives a restart
        Assert.Equal(2, again.Count);
        Assert.Equal(["Mock Song One", "Mock Song Two"], again.Tracks().Select(t => t.Title).Order());

        again.Release("album:al-1"); // still kept by the playlist: sg-1 stays
        Assert.Equal(1, again.Count);
        again.Release("playlist:pl-1");
        Assert.Equal(0, again.Count);
        Assert.False(File.Exists(file));
    }

    [Fact]
    public async Task Offline_StorageLimit_RefusesMore()
    {
        var client = Client();
        var cache = new OfflineCache(_dir) { LimitBytes = 10_000 }; // the 4 s mock song is about 64 KB
        var t = (await client.GetAlbumTracksAsync("al-1"))[0];
        Assert.Equal(DownloadResult.LimitReached, await cache.DownloadAsync(t, client.BuildDownloadUrl(t.Id), Http, "x"));
        Assert.Equal(0, cache.Count);
        Assert.Empty(Directory.EnumerateFiles(_dir, "*.wav"));
    }

    [Fact]
    public async Task Offline_SongsStandInWhenTheServerIsUnreachable()
    {
        var client = Client();
        var cache = new OfflineCache(_dir);
        var t = (await client.GetAlbumTracksAsync("al-1"))[0];
        await cache.DownloadAsync(t, client.BuildDownloadUrl(t.Id), Http, "album:al-1");

        var dead = new LibraryService
        {
            Client = new SubsonicClient(new HttpClient { Timeout = TimeSpan.FromSeconds(2) },
                new SubsonicCredentials { ServerUrl = "http://localhost:1", Username = "t", Password = "t" }),
            Offline = cache,
            Timeout = TimeSpan.FromSeconds(3),
        };
        var r = await dead.SongsAsync();
        Assert.NotNull(r.Message); // says the server is down
        var song = Assert.Single(r.Tracks);
        Assert.True(song.IsOffline);
        Assert.Equal(cache.Resolve(t), song.PlaybackUri);
    }
}
