using DiscusDesktop.Core;
using DiscusDesktop.Core.Subsonic;

namespace DiscusDesktop.Tests;

public class SmartPlaylistTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "discus-tests-" + Guid.NewGuid().ToString("N"));
    private static readonly DateTime Now = new(2026, 12, 1, 12, 0, 0);

    public void Dispose()
    {
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, true);
    }

    private static Track Song(string id, int rating = 0, int playCount = 0, DateTime? played = null, int year = 2000,
        TrackSource source = TrackSource.Local, string? title = null) => new()
    {
        Id = id, Title = title ?? id, Artist = "Some Artist", Genre = "Indie Rock", Year = year, Rating = rating, PlayCount = playCount,
        Played = played, Source = source, PlaybackUri = id, Duration = TimeSpan.FromMinutes(3),
    };

    private static SmartPlaylist Rules() => new() { Id = "x", Name = "x", Order = SmartOrder.Artist };

    private static string[] Fill(SmartPlaylist rules, IEnumerable<Track> songs, Func<Track, (int, DateTime?)>? history = null) =>
        rules.Fill(songs, history ?? (_ => (0, null)), Now, new Random(1)).Select(t => t.Id).ToArray();

    [Fact]
    public void RatedAndNotPlayedLately_CountsBothTheServerAndTheHistory()
    {
        var songs = new[]
        {
            Song("never", rating: 4),
            Song("old", rating: 5, played: Now.AddMonths(-5)),
            Song("server-lately", rating: 5, played: Now.AddDays(-10)),
            Song("here-lately", rating: 5, played: Now.AddMonths(-5)),
            Song("low", rating: 3),
        };
        var got = Fill(Rules() with { MinRating = 4, NotPlayedMonths = 3 }, songs,
            t => t.Id == "here-lately" ? (1, Now.AddDays(-1)) : (0, null));
        Assert.Equal(["never", "old"], got);
    }

    [Fact]
    public void PlayCounts_AreNotAddedTwice_AndZeroMeansNeverPlayed()
    {
        var songs = new[] { Song("a", playCount: 2), Song("b"), Song("c", played: Now.AddDays(-1)) };
        Func<Track, (int, DateTime?)> history = t => t.Id == "a" ? (2, Now.AddDays(-3)) : (0, null);
        Assert.Equal(["a"], Fill(Rules() with { MinPlays = 2 }, songs, history));
        Assert.Empty(Fill(Rules() with { MinPlays = 3 }, songs, history));
        Assert.Equal(["b"], Fill(Rules() with { MaxPlays = 0 }, songs, history));
        Assert.Equal(["a", "c"], Fill(Rules() with { PlayedWithinMonths = 1 }, songs, history));
    }

    [Fact]
    public void GenreArtistYearStarAndLimit()
    {
        var songs = new[] { Song("a", year: 1995), Song("b", year: 2005), Song("c", year: 0) };
        songs[1].Starred = true;
        Assert.Equal(["a"], Fill(Rules() with { YearFrom = 1990, YearTo = 1999 }, songs));
        Assert.Equal(["a", "b"], Fill(Rules() with { YearTo = 2010 }, songs));
        Assert.Equal(["b"], Fill(Rules() with { StarredOnly = true, Genre = "rock", Artist = "some" }, songs));
        Assert.Empty(Fill(Rules() with { Genre = "jazz" }, songs));
        Assert.Single(Fill(Rules() with { Limit = 1 }, songs));
        Assert.Equal(3, Fill(Rules() with { Order = SmartOrder.Shuffled }, songs).Length);
    }

    [Fact]
    public void HistoryLookup_CountsPlaysOfTheSameSong()
    {
        var history = new PlayHistory(Path.Combine(_dir, "plays.jsonl"));
        var song = Song("a");
        history.Add(song, null, Now.AddDays(-20));
        history.Add(song, null, Now.AddDays(-2));
        var heard = history.Heard();
        Assert.Equal((2, Now.AddDays(-2)), heard(song));
        Assert.Equal((0, null), heard(Song("b")));
    }

    [Fact]
    public void RulesAndLocalRatings_SurviveARestart()
    {
        var path = Path.Combine(_dir, "smart-playlists.json");
        new SmartPlaylists(path).Put(Rules() with { MaxPlays = 0, Genre = "Jazz" });
        var back = Assert.Single(new SmartPlaylists(path).All);
        Assert.Equal(Rules() with { MaxPlays = 0, Genre = "Jazz" }, back);
        Assert.True(new SmartPlaylists(path).Remove("x"));
        Assert.Empty(new SmartPlaylists(path).All);

        var ratings = Path.Combine(_dir, "local-ratings.json");
        var song = Song("a");
        new LocalRatings(ratings).Set(song, 4);
        Assert.Equal(4, song.Rating);
        var service = new LibraryService { Ratings = new LocalRatings(ratings) };
        service.SetLocal([Song("a")]);
        Assert.Equal(4, service.LocalTracks[0].Rating);
    }

    [Fact]
    public void ADamagedRulesFile_IsKeptAside()
    {
        Directory.CreateDirectory(_dir);
        var path = Path.Combine(_dir, "smart-playlists.json");
        File.WriteAllText(path, "[{broken");
        Assert.Empty(new SmartPlaylists(path).All);
        Assert.Equal("[{broken", File.ReadAllText(path + ".bad"));
    }

    [Fact]
    public void AFileThatIsBusyAtTheStart_IsNeverWrittenOver()
    {
        Directory.CreateDirectory(_dir);
        var (lists, ratings) = (Path.Combine(_dir, "smart-playlists.json"), Path.Combine(_dir, "local-ratings.json"));
        new SmartPlaylists(lists).Put(Rules());
        new LocalRatings(ratings).Set(Song("a"), 4);
        SmartPlaylists busyLists;
        LocalRatings busyRatings;
        using (File.Open(lists, FileMode.Open, FileAccess.Read, FileShare.None))
        using (File.Open(ratings, FileMode.Open, FileAccess.Read, FileShare.None))
            (busyLists, busyRatings) = (new SmartPlaylists(lists), new LocalRatings(ratings));

        Assert.False(busyLists.Put(Rules() with { Id = "y" }));
        Assert.Throws<IOException>(() => busyRatings.Set(Song("b"), 1));
        Assert.Equal("x", Assert.Single(new SmartPlaylists(lists).All).Id);
        Assert.Equal(4, new LocalRatings(ratings).Of("a"));
    }

    [Fact]
    public void ADamagedRatingsFile_IsKeptAside()
    {
        Directory.CreateDirectory(_dir);
        var path = Path.Combine(_dir, "local-ratings.json");
        File.WriteAllText(path, "{broken");
        new LocalRatings(path).Set(Song("a"), 2);
        Assert.Equal("{broken", File.ReadAllText(path + ".bad"));
        Assert.Equal(2, new LocalRatings(path).Of("a"));
    }

    private LibraryService Service(string? user, SmartPlaylist rules)
    {
        var store = new SmartPlaylists(Path.Combine(_dir, "smart-playlists.json"));
        store.Put(rules);
        return new LibraryService
        {
            Smart = store,
            Client = user is null ? null : new SubsonicClient(new HttpClient(),
                new SubsonicCredentials { ServerUrl = "http://localhost:5216", Username = user, Password = "test" }),
        };
    }

    [Fact] // needs the mock server
    public async Task TheWholeServerLibraryIsRead_AndSmartOnesListFirst()
    {
        var service = Service("bulk", Rules());
        var group = (await service.PlaylistsAsync()).Groups[0];
        Assert.Equal(GroupKind.Smart, group.Kind);
        Assert.Null(group.ServerId);
        Assert.Equal(1200, (await service.PlaylistTracksAsync(group)).Tracks.Count);
    }

    [Fact] // needs the mock server
    public async Task AServerSongThatFailsARule_DoesNotComeBackAsItsLocalCopy()
    {
        var service = Service("test", Rules() with { MaxPlays = 0 });
        var server = (await service.SongsAsync()).Tracks.First(t => t.Id == "sg-1");
        service.SetLocal([new Track
        {
            Id = "copy", Title = server.Title, Artist = server.Artist, Album = server.Album, Duration = server.Duration,
            Source = TrackSource.Local, PlaybackUri = "copy",
        }]);
        service.Listening = () => t => t.Id == "sg-1" ? (1, DateTime.Now) : (0, null);
        var got = (await service.PlaylistTracksAsync((await service.PlaylistsAsync()).Groups[0])).Tracks;
        Assert.Equal(["sg-2", "sg-3"], got.Select(t => t.Id).Order());
    }

    [Fact]
    public async Task WithoutAServer_LocalSongsStillFill_AndItSaysSo()
    {
        var service = Service(null, Rules());
        service.SetLocal([Song("a")]);
        var result = await service.PlaylistTracksAsync((await service.PlaylistsAsync()).Groups[0]);
        Assert.Single(result.Tracks);
        Assert.Contains("Not connected", result.Message);
    }

    [Fact]
    public void EqDevicePresets_OnlyCut_AndOwnPresetsAreNamedAndKept()
    {
        Assert.All(EqPresets.Devices.Values, g => Assert.True(g.Length == 10 && g.All(v => v <= 0 && v >= -EqPresets.MaxDb)));
        Assert.Equal("Earbuds", EqPresets.NameOf(EqPresets.Devices["Earbuds"]));
        var own = new Dictionary<string, double[]> { ["Desk speakers"] = [1, 0, 0, 0, 0, 0, 0, 0, 0, 0] };
        Assert.Equal("Desk speakers", EqPresets.NameOf(own["Desk speakers"], own));

        var path = Path.Combine(_dir, "settings.json");
        var settings = new AppSettings();
        settings.EqSaved["Desk speakers"] = [40, 0, 0, 0, 0, 0, 0, 0, 0, 0];
        settings.EqSaved["broken"] = [1, 2];
        settings.Save(path);
        var back = AppSettings.Load(path).EqSaved;
        Assert.Equal(["Desk speakers"], back.Keys);
        Assert.Equal(EqPresets.MaxDb, back["Desk speakers"][0]);
    }

    [Fact]
    public void Fill_HandlesEmptyRulesDuplicateIdsCaseInsensitiveFiltersAndLargeMonths()
    {
        var s1 = Song("a", year: 2001);
        var s1Dup = Song("a", year: 2001);
        var s1Local = Song(@"C:\Music\A.mp3", year: 2001, source: TrackSource.Local);
        var s1LocalUpper = Song(@"c:\music\a.mp3", year: 2001, source: TrackSource.Local);
        var s2 = new Track { Id = "b", Title = "b", Artist = "THE BAND", Genre = "Post-Rock", Year = 2005, Source = TrackSource.Server, PlaybackUri = "b" };

        Assert.Equal(3, Fill(Rules(), [s1, s1Dup, s1Local, s1LocalUpper, s2]).Length);
        Assert.Equal(["b"], Fill(Rules() with { Genre = "  post-rock ", Artist = "the band" }, [s1, s2]));
        Assert.Equal(["a", "b"], Fill(Rules() with { NotPlayedMonths = int.MaxValue }, [s1, s2]));
    }

    [Fact]
    public void PutAndRemove_WhenFileIsLocked_KeepInMemoryListUnchanged()
    {
        Directory.CreateDirectory(_dir);
        var path = Path.Combine(_dir, "smart-playlists.json");
        new SmartPlaylists(path).Put(Rules());
        var busy = new SmartPlaylists(path);
        using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.False(busy.Put(Rules() with { Id = "y" }));
            Assert.False(busy.Remove("x"));
        }
        Assert.Equal("x", Assert.Single(busy.All).Id);
    }
}
