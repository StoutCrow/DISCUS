using System.Net.Sockets;
using System.Text.Json;
using DiscusDesktop.Core;
using DiscusDesktop.Core.Subsonic;
using DiscusDesktop.Core.Sync;

namespace DiscusDesktop.Tests;

/// <summary>A test that needs the throwaway Navidrome servers: skipped when nothing listens on their ports.</summary>
public sealed class NavidromeFactAttribute : FactAttribute
{
    private static readonly bool Running = Listening(NavidromeTests.PortA) && Listening(NavidromeTests.PortB);

    public NavidromeFactAttribute()
    {
        if (!Running)
            Skip = @"Test Navidrome is not running. Start it with: .\tools\navidrome-test.ps1 start";
    }

    private static bool Listening(int port)
    {
        try
        {
            using var tcp = new TcpClient();
            tcp.Connect("127.0.0.1", port);
            return true;
        }
        catch (SocketException)
        {
            return false;
        }
    }
}

/// <summary>The app's server calls against a real Navidrome 0.65.0 (tools\navidrome-test.ps1). Every change is read back.
/// The addresses are fixed to this PC on purpose: these tests write and delete.</summary>
[Collection("Navidrome")]
public sealed class NavidromeTests : IDisposable
{
    public const int PortA = 45331, PortB = 45332;
    private const string Password = "discus-test";
    private const int SongsA = 136;

    private static readonly HttpClient Http = new();
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "discus-tests-" + Guid.NewGuid().ToString("N"));
    private readonly string _mine = "nt-" + Guid.NewGuid().ToString("N")[..8]; // every playlist made here starts with this

    private static SubsonicClient Client(int port = PortA, string password = Password) => new(Http,
        new SubsonicCredentials { ServerUrl = $"http://127.0.0.1:{port}", Username = "admin", Password = password });

    private static LibraryService Service() => new() { Client = Client(), Timeout = TimeSpan.FromSeconds(10) };

    private static async Task<JsonElement> Raw(string call, int port = PortA)
    {
        var url = $"http://127.0.0.1:{port}/rest/{call}{(call.Contains('?') ? '&' : '?')}u=admin&p={Password}&v=1.16.1&c=tests&f=json";
        using var doc = JsonDocument.Parse(await Http.GetStringAsync(url));
        return doc.RootElement.GetProperty("subsonic-response").Clone();
    }

    private static async Task<Track> Song(string title, int port = PortA) =>
        (await Client(port).SearchSongsAsync(title, 0, 50)).First(t => t.Title == title);

    private static async Task<List<Track>> AllSongs() => (await Client().SearchSongsAsync("", 0, 500)).ToList();

    private static async Task<LibraryGroup> Playlist(LibraryService s, string name) =>
        (await s.PlaylistsAsync()).Groups.Single(g => g.Name == name);

    private static async Task<List<string>> Titles(LibraryService s, LibraryGroup g) =>
        (await s.PlaylistTracksAsync(g)).Tracks.Select(t => t.Title).ToList();

    [NavidromeFact]
    public async Task LikesAreTwoPrivatePlaylistsThatAHeartTakesTheSongOutOf()
    {
        var song = await Song("Song 011");
        var s = Service();
        async Task<List<JsonElement>> Lists() => (await Raw("getPlaylists")).GetProperty("playlists") is var all && all.TryGetProperty("playlist", out var list)
            ? list.EnumerateArray().Where(p => LibraryService.IsMarkList(p.GetProperty("name").GetString()!)).ToList()
            : [];
        try
        {
            Assert.Null(await s.SetMarkAsync(song, Mark.Liked));
            Assert.Null(await s.SetMarkAsync(song, Mark.Disliked));
            var lists = await Lists();
            Assert.Equal(2, lists.Count);
            Assert.All(lists, p => Assert.False(p.TryGetProperty("public", out var open) && open.GetBoolean()));
            Assert.All(lists, p => Assert.Equal("admin", p.GetProperty("owner").GetString()));

            var other = Service();
            await other.RefreshMarksAsync();
            Assert.Equal(Mark.Disliked, other.MarkOf(song));

            Assert.Null(await s.ToggleStarAsync(song));
            Assert.All(await Lists(), p => Assert.Equal(0, p.GetProperty("songCount").GetInt32()));
            Assert.Null(await s.ToggleStarAsync(song));
            await other.RefreshMarksAsync();
            Assert.Equal(Mark.None, other.MarkOf(song));
        }
        finally
        {
            foreach (var p in await Lists())
                await Client().DeletePlaylistAsync(p.GetProperty("id").GetString()!);
            await Client().UnstarAsync(song.Id);
        }
    }

    [NavidromeFact]
    public async Task SmartRules_ReadTheRatingPlayCountAndDateNavidromeSends()
    {
        var song = await Song("Song 007");
        await Client().SetRatingAsync(song.Id, 4);
        try
        {
            await Client().ScrobbleAsync(song.Id, submission: true);
            var back = await Song("Song 007");
            Assert.True(back.PlayCount > 0);
            Assert.InRange(back.Played!.Value, DateTime.Now.AddMinutes(-5), DateTime.Now.AddMinutes(5));

            var s = Service();
            s.Smart = new SmartPlaylists(Path.Combine(_dir, "smart-playlists.json"));
            var rules = new SmartPlaylist { Id = "x", Name = _mine, MinRating = 4, PlayedWithinMonths = 1 };
            s.Smart.Put(rules);
            Assert.Contains("Song 007", await Titles(s, await Playlist(s, _mine)));
            s.Smart.Put(rules with { PlayedWithinMonths = 0, NotPlayedMonths = 1 });
            Assert.DoesNotContain("Song 007", await Titles(s, await Playlist(s, _mine)));
        }
        finally
        {
            await Client().SetRatingAsync(song.Id, 0);
        }
    }

    public void Dispose()
    {
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, true);
        foreach (var port in new[] { PortA, PortB })
        {
            try
            {
                var client = Client(port);
                foreach (var p in client.GetPlaylistsAsync().Result.Where(p => p.Name.StartsWith(_mine)))
                    client.DeletePlaylistAsync(p.Id).Wait();
            }
            catch (AggregateException)
            {
                // the servers are not running (the test was skipped or already failed)
            }
        }
    }

    [NavidromeFact]
    public async Task Ping_IsTheExpectedServer_AndAWrongPasswordSaysSo()
    {
        Assert.True(await Client().PingAsync());
        var ping = await Raw("ping.view");
        Assert.Equal("navidrome", ping.GetProperty("type").GetString());
        Assert.StartsWith("0.65.0", ping.GetProperty("serverVersion").GetString());
        var ex = await Assert.ThrowsAsync<SubsonicException>(() => Client(password: "wrong").PingAsync());
        Assert.NotEqual(SubsonicClient.NoApiMessage, ex.Message);
    }

    [NavidromeFact]
    public async Task Browse_SongsPageThroughTheWholeLibrary()
    {
        var s = Service();
        var seen = new HashSet<string>();
        var ids = new List<string>();
        for (var page = 0; ; page++)
        {
            var r = await s.SongsAsync(page, seen);
            Assert.Null(r.Message);
            ids.AddRange(r.Tracks.Select(t => t.Id));
            if (!r.HasMore)
                break;
        }
        Assert.Equal(SongsA, ids.Distinct().Count());
    }

    [NavidromeFact]
    public async Task Browse_ArtistsAlbumsGenresAndRandom()
    {
        var s = Service();
        var (artists, message) = await s.ArtistsAsync();
        Assert.Null(message);
        var echo = artists.Single(a => a.Name == "Echo");
        Assert.Equal(3, (await s.GroupTracksAsync(echo)).Tracks.Count);

        var albums = await s.AlbumsAsync();
        Assert.Null(albums.Message);
        var first = albums.Groups.Single(a => a.Name == "Album 01");
        Assert.Equal(10, (await s.GroupTracksAsync(first)).Tracks.Count);
        foreach (var order in new[] { AlbumOrder.Newest, AlbumOrder.Random })
            Assert.NotEmpty(await Client().GetAlbumsAsync(0, 500, order: order));

        var (genres, _) = await s.GenresAsync();
        Assert.Equal(130, genres.Single(g => g.Name == "Rock").Count);
        var rock = await s.GenreAsync("Rock", 1);
        Assert.Equal(LibraryService.PageSize, rock.Tracks.Count);
        Assert.Equal(10, (await Client().GetRandomSongsAsync(10)).Count);
    }

    [NavidromeFact]
    public async Task Search_HandlesAccentsAndPunctuation()
    {
        var client = Client();
        Assert.Contains(await client.SearchSongsAsync("cafe beyonce", 0, 10), t => t.Title == "Caf\u00e9 del Mar");
        Assert.Contains(await client.SearchSongsAsync("Don't Stop The Apostrophe's", 0, 10), t => t.Artist == "The Apostrophe's");
        Assert.Contains(await client.SearchSongsAsync("Duet Alpha", 0, 10), t => t.Artist == "Alpha & Beta");
    }

    [NavidromeFact]
    public async Task Songs_CarryIdsAndTags_AndStreamDownloadAndCoverWork()
    {
        var client = Client();
        var song = await Song("Identified");
        Assert.NotNull(song.ArtistId);
        Assert.NotNull(song.AlbumId);
        Assert.Equal("11111111-2222-3333-4444-555555555555", song.Mbid);
        Assert.Equal("GBAAA0000001", song.Isrc);
        Assert.True(song.Duration > TimeSpan.Zero);

        using var stream = await Http.GetAsync(song.PlaybackUri);
        Assert.StartsWith("audio/", stream.Content.Headers.ContentType!.MediaType);
        using var cover = await Http.GetAsync(client.BuildCoverArtUrl(song.CoverArtId!, 64));
        Assert.StartsWith("image/", cover.Content.Headers.ContentType!.MediaType);

        var cache = new OfflineCache(_dir);
        Assert.Equal(DownloadResult.Done, await cache.DownloadAsync(song, client.BuildDownloadUrl(song.Id), Http, "test"));
        Assert.True(File.Exists(cache.Resolve(song)));
    }

    [NavidromeFact]
    public async Task Lyrics_ComeSynced_AndSongsWithoutGiveNull()
    {
        var s = Service();
        var lyrics = await s.LyricsAsync(await Song("Caf\u00e9 del Mar"));
        Assert.True(lyrics!.Synced);
        Assert.Equal(["First line", "Second line"], lyrics.Lines.Select(l => l.Text));
        Assert.Equal(TimeSpan.FromSeconds(1), lyrics.Lines[1].Time);
        Assert.Null(await s.LyricsAsync(await Song("Identified")));
    }

    [NavidromeFact]
    public async Task Stars_OnSongsAlbumsAndArtists_ReadBack()
    {
        var s = Service();
        var song = await Song("Identified");
        try
        {
            Assert.Null(await s.ToggleStarAsync(song));
            Assert.Contains((await s.StarredAsync()).Tracks, t => t.Id == song.Id);
            Assert.Null(await s.ToggleStarAsync(song));
            Assert.DoesNotContain((await s.StarredAsync()).Tracks, t => t.Id == song.Id);

            await Client().StarGroupAsync(GroupKind.Album, song.AlbumId!, true);
            await Client().StarGroupAsync(GroupKind.Artist, song.ArtistId!, true);
            Assert.Contains(await Client().GetAlbumsAsync(0, 500, order: AlbumOrder.Starred), a => a.Id == song.AlbumId);
            Assert.True((await s.ArtistsAsync()).Groups.Single(a => a.ServerId == song.ArtistId).Starred);
        }
        finally
        {
            await Client().UnstarAsync(song.Id);
            await Client().StarGroupAsync(GroupKind.Album, song.AlbumId!, false);
            await Client().StarGroupAsync(GroupKind.Artist, song.ArtistId!, false);
        }
        await Client().StarAsync("no-such-song"); // Navidrome accepts an unknown id without complaint
    }

    [NavidromeFact]
    public async Task Rating_IsSetReadBackAndCleared()
    {
        var song = await Song("Identified");
        await Client().SetRatingAsync(song.Id, 4);
        Assert.Equal(4, (await Song("Identified")).Rating);
        await Client().SetRatingAsync(song.Id, 0);
        Assert.Equal(0, (await Song("Identified")).Rating);
        await Assert.ThrowsAsync<SubsonicException>(() => Client().SetRatingAsync("no-such-song", 3));
    }

    [NavidromeFact]
    public async Task Plays_AreCountedByTheServer()
    {
        var song = await Song("Song 003");
        async Task<int> Count() => (await Raw($"getSong.view?id={song.Id}")).GetProperty("song") is var s
            && s.TryGetProperty("playCount", out var n) ? n.GetInt32() : 0;
        var before = await Count();
        var scrobbler = new Scrobbler(new ScrobbleQueue(Path.Combine(_dir, "q.json"))) { Client = Client() };
        await scrobbler.NowPlayingAsync(song);
        Assert.Equal(before, await Count()); // "now playing" is not a play
        await scrobbler.SubmitAsync(song, DateTimeOffset.UtcNow);
        Assert.Equal(0, scrobbler.Pending);
        Assert.Equal(before + 1, await Count());
        Assert.Contains(await Client().GetAlbumsAsync(0, 500, order: AlbumOrder.RecentlyPlayed), a => a.Id == song.AlbumId);
    }

    [NavidromeFact]
    public async Task Mix_WorksWithoutExternalServices()
    {
        var seed = await Song("Identified");
        var mix = await Service().MixAsync(new MixRequest([seed]) { Exclude = new HashSet<string> { SongMix.SongKey(seed) } });
        Assert.NotEmpty(mix);
        Assert.DoesNotContain(mix, p => p.Track.Id == seed.Id);
    }

    [NavidromeFact]
    public async Task Playlists_CreateOpenRenameAddRemoveDelete()
    {
        var s = Service();
        var one = await Song("Song 001");
        var two = await Song("Song 002");
        Assert.Null(await s.CreatePlaylistAsync(_mine, [one]));
        var list = await Playlist(s, _mine);
        Assert.Equal(["Song 001"], await Titles(s, list));
        Assert.Null(await s.AddToPlaylistAsync(list, two));
        Assert.Equal(["Song 001", "Song 002"], await Titles(s, list));
        Assert.Null(await s.RemoveFromPlaylistAsync(list, 0));
        Assert.Equal(["Song 002"], await Titles(s, list));
        Assert.Null(await s.RenamePlaylistAsync(list, _mine + " renamed"));
        var renamed = await Playlist(s, _mine + " renamed");
        Assert.Null(await s.DeletePlaylistAsync(renamed));
        Assert.DoesNotContain((await s.PlaylistsAsync()).Groups, g => g.Name.StartsWith(_mine));
    }

    [NavidromeFact]
    public async Task Playlists_LongOnesKeepEverySongInOrder()
    {
        var s = Service();
        var ids = (await AllSongs()).Select(t => t.Id).ToList();
        var id = (await Client().CreatePlaylistAsync(_mine, ids))!;
        async Task<List<string>> Now() => (await Client().GetPlaylistTracksAsync(id)).Select(t => t.Id).ToList();
        Assert.Equal(ids, await Now());
        ids.Reverse();
        await Client().ReplacePlaylistAsync(id, ids);
        Assert.Equal(ids, await Now());
        await Client().EditPlaylistAsync(id, Enumerable.Range(0, 110).ToList(), [ids[0]]);
        Assert.Equal([.. ids.Skip(110), ids[0]], await Now());
    }

    [NavidromeFact]
    public async Task Playlists_MoveRemoveAndUndo()
    {
        var s = Service();
        Assert.Null(await s.CreatePlaylistAsync(_mine, [await Song("Song 001"), await Song("Song 002"), await Song("Song 003")]));
        var list = await Playlist(s, _mine);
        var editor = new PlaylistEditor(s);
        async Task<IReadOnlyList<Track>> Shown() => (await s.PlaylistTracksAsync(list)).Tracks;

        Assert.Null(await editor.MoveAsync(list, await Shown(), 0, 1));
        Assert.Equal(["Song 002", "Song 001", "Song 003"], await Titles(s, list));
        Assert.Null(await editor.UndoAsync(list));
        Assert.Equal(["Song 001", "Song 002", "Song 003"], await Titles(s, list));
        Assert.Null(await editor.RemoveAsync(list, await Shown(), 1));
        Assert.Equal(["Song 001", "Song 003"], await Titles(s, list));
        Assert.Null(await editor.UndoAsync(list));
        Assert.Equal(["Song 001", "Song 002", "Song 003"], await Titles(s, list));
    }

    [NavidromeFact]
    public async Task Playlists_ReplacingWithNothingKeepsTheSongs_AndUnknownIdsAreDropped()
    {
        // two habits of the real server that the mock copies; no screen in the app sends either today
        var id = (await Client().CreatePlaylistAsync(_mine, [(await Song("Song 001")).Id, "no-such-song"]))!;
        Assert.Single(await Client().GetPlaylistTracksAsync(id));
        await Client().ReplacePlaylistAsync(id, []);
        Assert.Single(await Client().GetPlaylistTracksAsync(id));
    }

    [NavidromeFact]
    public async Task Playlists_SmartOnesOpen_AndRefuseSongChangesPlainly()
    {
        var s = Service();
        var smart = await Playlist(s, "Smart Jazz");
        Assert.True(smart.ReadOnly);
        Assert.Equal(6, (await s.PlaylistTracksAsync(smart)).Tracks.Count);
        var song = await Song("Song 001");
        Assert.Equal(LibraryService.ServerReadOnlyMessage, await s.AddToPlaylistAsync(smart, song));
        Assert.Equal(LibraryService.ServerReadOnlyMessage, await s.RemoveFromPlaylistAsync(smart, 0));
        Assert.Equal(LibraryService.ServerReadOnlyMessage, await s.ReplacePlaylistAsync(smart, [song.Id]));
        // the keyboard goes through the editor: it must refuse before it remembers anything to undo
        var editor = new PlaylistEditor(s);
        var shown = (await s.PlaylistTracksAsync(smart)).Tracks;
        Assert.Equal(LibraryService.ServerReadOnlyMessage, await editor.MoveAsync(smart, shown, 1, -1));
        Assert.Equal(LibraryService.ServerReadOnlyMessage, await editor.RemoveAsync(smart, shown, 0));
        Assert.False(editor.CanUndo(smart));
        // and the server really does refuse
        await Assert.ThrowsAsync<SubsonicException>(() => Client().AddToPlaylistAsync(smart.ServerId!, song.Id));
    }

    /// <summary>Savepoint for the shared-queue work: what 0.65.0 keeps. The app has no calls for this yet.</summary>
    [NavidromeFact]
    public async Task SavedQueue_KeepsOrderCurrentPositionAndClient()
    {
        var a = (await Song("Song 001")).Id;
        var b = (await Song("Song 002")).Id;
        await Raw($"savePlayQueue.view?id={b}&id={a}&id={b}&current={a}&position=1234");
        var queue = (await Raw("getPlayQueue.view")).GetProperty("playQueue");
        Assert.Equal([b, a, b], queue.GetProperty("entry").EnumerateArray().Select(e => e.GetProperty("id").GetString()));
        Assert.Equal(a, queue.GetProperty("current").GetString());
        Assert.Equal(1234, queue.GetProperty("position").GetInt64());
        Assert.Equal("tests", queue.GetProperty("changedBy").GetString());
        Assert.True(queue.GetProperty("changed").GetDateTimeOffset() > DateTimeOffset.UtcNow.AddMinutes(-1));

        await Raw("savePlayQueue.view"); // no ids clears it: playQueue stays, without entry or current
        queue = (await Raw("getPlayQueue.view")).GetProperty("playQueue");
        Assert.False(queue.TryGetProperty("entry", out _));
        Assert.False(queue.TryGetProperty("current", out _));
    }

    [NavidromeFact]
    public async Task Sync_BetweenTwoServers_AddsByTheTargetsOwnIds_AndRemovesOnlyWhatIsTicked()
    {
        string[] wanted = ["Song 002", "Song 001", "Caf\u00e9 del Mar", "Identified", "Don't Stop (Live) [2011]", "Duet feat. Someone", "Song 004"];
        var sourceIds = new List<string>();
        foreach (var title in wanted)
            sourceIds.Add((await Song(title)).Id);
        await Client().CreatePlaylistAsync(_mine, sourceIds);
        var extra = await Song("Song 100", PortB);
        await Client(PortB).CreatePlaylistAsync(_mine, [extra.Id]);

        var source = new SubsonicPlaylists(Client());
        var target = new SubsonicPlaylists(Client(PortB));
        var from = (await source.PlaylistsAsync()).Single(p => p.Name == _mine);
        var songs = await source.SongsAsync(from.Id);
        var plan = await PlaylistSync.PlanAsync(songs, target, _mine);

        Assert.Equal("Song 001", Assert.Single(plan.Rows, r => r.Match == SyncMatch.Missing).Source.Title); // B has even numbers only
        var add = plan.Rows.Where(r => r.Match == SyncMatch.Add).ToList();
        Assert.Equal(wanted.Where(t => t != "Song 001"), add.Select(r => r.Found!.Title));
        Assert.All(add, r => Assert.NotEqual(r.Source.Id, r.Found!.Id));
        Assert.Equal(extra.Id, Assert.Single(plan.Extras).Song.Id);

        Assert.Equal((6, 0), await PlaylistSync.ApplyAsync(plan, target, add, []));
        var to = (await target.PlaylistsAsync()).Single(p => p.Name == _mine);
        Assert.Equal(["Song 100", .. wanted.Where(t => t != "Song 001")], (await target.SongsAsync(to.Id)).Select(t => t.Title));

        var again = await PlaylistSync.PlanAsync(songs, target, _mine);
        Assert.Equal(6, again.Rows.Count(r => r.Match == SyncMatch.Present));
        Assert.Equal((0, 1), await PlaylistSync.ApplyAsync(again, target, [], [again.Extras.Single().Index]));
        Assert.Equal(wanted.Where(t => t != "Song 001"), (await target.SongsAsync(to.Id)).Select(t => t.Title));
    }

    [NavidromeFact]
    public async Task Sync_NewPlaylistOnTheOtherServer()
    {
        var songs = new[] { SyncSong.From(await Song("Song 006")), SyncSong.From(await Song("Song 008")) };
        var target = new SubsonicPlaylists(Client(PortB));
        var plan = await PlaylistSync.PlanAsync(songs, target, _mine);
        Assert.Null(plan.TargetId);
        await PlaylistSync.ApplyAsync(plan, target, plan.Rows, []);
        var made = (await target.PlaylistsAsync()).Single(p => p.Name == _mine);
        Assert.Equal(["Song 006", "Song 008"], (await target.SongsAsync(made.Id)).Select(t => t.Title));
    }
}
