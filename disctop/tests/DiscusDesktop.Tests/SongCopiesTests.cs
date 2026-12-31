using DiscusDesktop.Core;
using DiscusDesktop.Core.Subsonic;

namespace DiscusDesktop.Tests;

/// <summary>Which songs of the server and this PC are one song.</summary>
public class SongCopiesTests
{
    private static Track Song(TrackSource source, string id, string title, string? artist = "Ann", string? album = "One", double seconds = 200, long size = 0, string? advisory = null) => new()
    {
        Id = id, Title = title, Artist = artist, Album = album, Duration = TimeSpan.FromSeconds(seconds), Source = source, PlaybackUri = id, Size = size, Advisory = advisory,
    };

    private static Track There(string title, string? artist = "Ann", string? album = "One", double seconds = 200, long size = 0, string? advisory = null, string id = "s1") =>
        Song(TrackSource.Server, id, title, artist, album, seconds, size, advisory);

    private static Track Here(string title, string? artist = "Ann", string? album = "One", double seconds = 200, long size = 0, string? advisory = null, string id = @"C:\m\a.mp3") =>
        Song(TrackSource.Local, id, title, artist, album, seconds, size, advisory);

    private static bool Joined(Track server, Track local) => new SongCopies([server], [local], null).Joined == 1;

    [Fact]
    public void SameTagsAndLength_IsOneSong()
    {
        Assert.True(Joined(There("Forwards", seconds: 191), Here("Forwards", seconds: 191.74)));
        Assert.True(Joined(There("Forwards!", "ANN", "one", 191), Here("Forwards", seconds: 191.74)));
        Assert.True(Joined(There("Caf\u00e9"), Here("Cafe\u0301")));
    }

    [Fact]
    public void AServersWordForAMissingTag_IsNoTag()
    {
        Assert.True(Joined(There("Joanna", album: "[Unknown Album]", seconds: 241), Here("Joanna", album: null, seconds: 241.17)));
        Assert.True(Joined(There("505, Max", "[Unknown Artist]", "[Unknown Album]", 81, 9000), Here("505, Max", null, null, 81.3, 9000)));
    }

    [Theory]
    [InlineData("Forwards (Live)", "Ann", "One", 200)]
    [InlineData("Forwards - Remastered 2011", "Ann", "One", 200)]
    [InlineData("Forwards (Bob Remix)", "Ann", "One", 200)]
    [InlineData("Forwards", "Bob", "One", 200)]
    [InlineData("Forwards", "Ann", "One (Deluxe)", 200)]
    [InlineData("Forwards", "Ann", null, 200)]
    [InlineData("Forwards", "Ann", "One", 204)]
    public void AnotherVersionAlbumOrLength_StaysApart(string title, string artist, string? album, double seconds) =>
        Assert.False(Joined(There("Forwards"), Here(title, artist, album, seconds)));

    [Fact]
    public void ACleanEdit_StaysApart_ButATagOnOneSideOnlyIsNoReason()
    {
        Assert.False(Joined(There("Stan", advisory: "explicit"), Here("Stan", advisory: "clean")));
        Assert.True(Joined(There("Stan", advisory: "explicit"), Here("Stan")));
    }

    [Fact]
    public void WithOnlyAFileName_TheFilesMustBeTheSame() =>
        Assert.False(Joined(There("Recording", "[Unknown Artist]", null, 60, 1000), Here("Recording", null, null, 60, 2000)));

    [Fact]
    public void GuestsWrittenDifferently_OrTheSameBytes_AreOneSong_UnlessItIsNotSureWhich()
    {
        Assert.True(Joined(There("Stan", "Eminem \u2022 Dido"), Here("Stan", "Eminem")));
        Assert.True(Joined(There("Stan", album: "Hits", size: 5000), Here("Stan", album: "The Hits", size: 5000)));
        Assert.Equal(0, new SongCopies([There("Stan", "Eminem \u2022 Dido")],
            [Here("Stan", "Eminem", id: "a"), Here("Stan", "Eminem; Elton", id: "b")], null).Joined);
    }

    [Fact]
    public void TwoLengthsUnderOneName_AreTwoSongs_EachWithItsOwnCopy()
    {
        var c = new SongCopies([There("Echo", seconds: 200, id: "s1"), There("Echo", seconds: 320, id: "s2")],
            [Here("Echo", seconds: 320.4, id: "long"), Here("Echo", seconds: 200.4, id: "short")], null);
        Assert.Equal("short", c.LocalFor("s1")!.Id);
        Assert.Equal("long", c.LocalFor("s2")!.Id);
        Assert.NotEqual(c.KeyOf(There("Echo", id: "s1")), c.KeyOf(There("Echo", id: "s2")));
        Assert.Equal(c.KeyOf(There("Echo", id: "s2")), c.KeyOf(Here("Echo", id: "long")));
    }

    [Fact]
    public void ASplitPair_IsTwoSongs()
    {
        var c = new SongCopies([There("Echo")], [Here("Echo")], (s, l) => s == "s1" && l == @"C:\m\a.mp3");
        Assert.Equal(0, c.Joined);
        Assert.NotEqual(c.KeyOf(There("Echo")), c.KeyOf(Here("Echo")));
    }
}

/// <summary>The joined songs in the lists. Needs the mock server on :5216.</summary>
[Collection("MockStars")]
public class JoinedLibraryTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("joined").FullName;

    public void Dispose() => Directory.Delete(_dir, true);

    private static SubsonicClient Client() =>
        new(new HttpClient(), new SubsonicCredentials { ServerUrl = "http://localhost:5216", Username = "test", Password = "test" });

    private static async Task<Track> OnServer() => (await Client().SearchSongsAsync("Mock Song One", 0, 10))[0];

    private static Track Copy(Track t, string path, double more = 0.4) => new()
    {
        Id = path, Title = t.Title, Artist = t.Artist, Album = t.Album, Genre = t.Genre, Source = TrackSource.Local, PlaybackUri = path,
        Duration = t.Duration + TimeSpan.FromSeconds(more),
    };

    private LibraryService Service(SubsonicClient? client, params Track[] local)
    {
        var s = new LibraryService
        {
            Client = client, Timeout = TimeSpan.FromSeconds(5), CopiesPath = Path.Combine(_dir, "song-copies.json"),
            Stars = new LocalStars(Path.Combine(_dir, "stars.json")), Ratings = new LocalRatings(Path.Combine(_dir, "ratings.json")),
            Marks = new LocalMarks(Path.Combine(_dir, "marks.json")), Own = new OwnPlaylists(_dir),
        };
        s.SetLocal(local);
        return s;
    }

    [Fact]
    public async Task AJoinedSong_IsOneRow_InEveryList_AndKnowsBothCopies()
    {
        var song = await OnServer();
        var s = Service(Client(), Copy(song, @"C:\m\one.mp3"));
        await s.LearnServerAsync("test");

        foreach (var list in new[] { await s.SongsAsync(), await s.SearchAsync("Mock Song One"), await s.RandomAsync(50) })
        {
            var row = Assert.Single(list.Tracks, t => t.Title == song.Title);
            Assert.Equal(TrackSource.Server, row.Source);
            Assert.Equal("Both", row.SourceLabel);
        }
        Assert.Single(await s.ShuffleAllAsync(), t => t.Title == song.Title);
        Assert.Equal(@"C:\m\one.mp3", s.LocalCopy(song)!.Id);
        Assert.Equal(song.Id, s.ServerCopy(s.LocalTracks[0])!.Id);
        Assert.StartsWith("http", s.OtherAddress(song, @"C:\m\one.mp3"));
    }

    [Fact]
    public async Task WhenEverySongIsHereToo_ThereIsNoNextPage()
    {
        var client = new SubsonicClient(new HttpClient(), new SubsonicCredentials { ServerUrl = "http://localhost:5216", Username = "bulk", Password = "test" });
        var all = new List<Track>();
        for (var had = -1; had != all.Count;)
        {
            had = all.Count;
            all.AddRange(await client.SearchSongsAsync("", had, 500));
        }
        var s = Service(client, all.Select((t, i) => Copy(t, $@"C:\m\{i}.mp3")).ToArray());
        await s.LearnServerAsync("bulk");
        var first = await s.SongsAsync(0, []);
        Assert.Equal((all.Count, false), (first.Tracks.Count, first.HasMore));

        // a search cannot know that beforehand: one more page, which looks to the end
        var seen = new HashSet<string>();
        Assert.True((await s.SearchAsync("Bulk", 0, seen)).HasMore);
        var next = await s.SearchAsync("Bulk", 1, seen);
        Assert.Equal((0, false), (next.Tracks.Count, next.HasMore));
    }

    [Fact]
    public async Task ACopyThatCannotBeOpened_LeavesItToTheOther()
    {
        var player = new PlaybackTests.FakePlayer();
        player.Failing.Add("file");
        var song = await OnServer();
        var p = new PlaybackController(player) { ResolveUri = _ => "file", OtherCopy = (_, failed) => failed == "file" ? "stream" : null };
        p.Enqueue(song);
        await p.PlayAtAsync(0);
        Assert.Contains("play stream", player.Calls);
        Assert.Equal((PlaybackState.Playing, "stream"), (p.State, p.PlayingUri));
        p.OtherCopy = null;
        await Assert.ThrowsAsync<InvalidOperationException>(() => p.PlayAtAsync(0));
    }

    [Fact]
    public async Task ADifferentLength_IsItsOwnRow()
    {
        var song = await OnServer();
        var s = Service(Client(), Copy(song, @"C:\m\long.mp3", more: 60));
        await s.LearnServerAsync("test");
        Assert.Equal(["Server", "Local"], (await s.SearchAsync("Mock Song One")).Tracks.Select(t => t.SourceLabel));
        Assert.Null(s.LocalCopy(song));
    }

    [Fact]
    public async Task AHeartOnTheFile_ShowsOnTheSong_AndComesOffBoth()
    {
        var song = await OnServer();
        var file = Copy(song, @"C:\m\one.mp3");
        var before = Service(null, file);
        Assert.Null(await before.ToggleStarAsync(file));
        before.Ratings!.Set(file, 4);

        var s = Service(Client(), Copy(song, @"C:\m\one.mp3"));
        await s.LearnServerAsync("test");
        var row = Assert.Single((await s.StarredAsync()).Tracks, t => t.Title == song.Title);
        Assert.Equal((TrackSource.Server, 4), (row.Source, row.Rating));

        Assert.Null(await s.ToggleStarAsync(row));
        Assert.False(s.LocalTracks[0].Starred);
        Assert.DoesNotContain((await s.StarredAsync()).Tracks, t => t.Title == song.Title);
        Assert.False(new LocalStars(Path.Combine(_dir, "stars.json")).Contains(@"C:\m\one.mp3"));
    }

    [Fact]
    public async Task WhenTheFileGoes_TheServersCopyKeepsItsMarks_UntilItIsBack()
    {
        var song = await OnServer();
        var s = Service(Client(), Copy(song, @"C:\m\one.mp3"));
        s.Ratings!.Set(s.LocalTracks[0], 5);
        await s.LearnServerAsync("test");
        s.SetLocal([]);
        Assert.Equal(5, (await s.SearchAsync("Mock Song One")).Tracks[0].Rating);
        s.Ratings.Set(Copy(song, @"C:\m\one.mp3"), 3);
        s.SetLocal([Copy(song, @"C:\m\one.mp3")]);
        Assert.Equal(3, (await s.SearchAsync("Mock Song One")).Tracks[0].Rating);
    }

    [Fact]
    public async Task WithoutTheServer_TheFileIsListed_WithWhatTheServerKnew()
    {
        var song = await OnServer();
        await Service(Client(), Copy(song, @"C:\m\one.mp3")).LearnServerAsync("test");
        var path = Path.Combine(_dir, "song-copies.json");
        for (var i = 0; i < 50 && !File.Exists(path); i++)
            await Task.Delay(100);
        Assert.DoesNotContain("http", File.ReadAllText(path)); // an address carries the login

        var s = Service(null);
        s.LoadCopies("test");
        s.SetLocal([Copy(song, @"C:\m\one.mp3")]);
        var row = Assert.Single((await s.SearchAsync("Mock Song One")).Tracks);
        Assert.Equal((TrackSource.Local, "Both"), (row.Source, row.SourceLabel));
        s.ForgetServer();
        Assert.Equal("Local", row.SourceLabel);
    }

    [Fact]
    public async Task APlaylistOfThisPc_WithBothCopies_HasOneRow_AndLosesBothTogether()
    {
        var song = await OnServer();
        var s = Service(Client(), Copy(song, @"C:\m\one.mp3"), Copy(song, @"C:\m\other.mp3", 90));
        await s.LearnServerAsync("test");
        s.Own!.Put(new OwnPlaylist("p", "Mine", 0, new[] { s.LocalTracks[0], song, s.LocalTracks[1] }.Select(QueueStore.Entry.From).ToList()));
        var list = (await s.PlaylistsAsync()).Groups.Single(g => g.IsOwn);
        Assert.Equal(2, list.Count);
        Assert.Equal(2, (await s.PlaylistTracksAsync(list)).Tracks.Count);
        Assert.Null(await s.RemoveFromPlaylistAsync(list, 0));
        Assert.Equal(@"C:\m\other.mp3", Assert.Single(s.Own.All[0].Songs).Id);
    }

    [Fact]
    public async Task PlaysOfBothCopies_AreOneSongsPlays()
    {
        var song = await OnServer();
        var file = Copy(song, @"C:\m\one.mp3");
        var s = Service(Client(), file);
        await s.LearnServerAsync("test");
        var history = new PlayHistory(Path.Combine(_dir, "plays.jsonl")) { OneSong = s.OneSong };
        history.Add(song, "x", DateTimeOffset.Now.AddHours(-2), song.Duration);
        history.Add(file, null, DateTimeOffset.Now.AddHours(-1), song.Duration);
        Assert.Equal(2, history.Heard()(song).Plays);
        Assert.Equal(2, history.Heard()(file).Plays);
        Assert.Equal(2, Assert.Single(history.Summarize(DateTime.MinValue).Songs).Plays);
    }
}
