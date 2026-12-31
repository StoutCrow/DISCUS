using DiscusDesktop.Core;
using DiscusDesktop.Core.Subsonic;

namespace DiscusDesktop.Tests;

/// <summary>Server-backed lists with local merging and failure handling. Needs the mock server on :5216.</summary>
[Collection("MockStars")] // one at a time: they read and change the mock server's stars
public class LibraryServiceTests
{
    private static SubsonicClient Client(string url = "http://localhost:5216", string user = "test") =>
        new(new HttpClient(), new SubsonicCredentials { ServerUrl = url, Username = user, Password = "test" });

    private static Track Local(string title, string? artist = null, string? album = null, string? genre = null) => new()
    {
        Id = @"C:\music\" + title + ".mp3", Title = title, Artist = artist, Album = album, Genre = genre,
        Source = TrackSource.Local, PlaybackUri = @"C:\music\" + title + ".mp3",
    };

    private static LibraryService Service(SubsonicClient? client, params Track[] local)
    {
        var s = new LibraryService { Client = client, Timeout = TimeSpan.FromSeconds(5) };
        s.SetLocal(local);
        return s;
    }

    [Fact]
    public async Task Search_ServerFirstThenLocal_ServerWinsDuplicates()
    {
        var s = Service(Client(),
            Local("Mock Song One", "Test Artist", "Test Album"),   // same as server track sg-1
            Local("Mock Local Tune"));
        var r = await s.SearchAsync("mock");
        Assert.Null(r.Message);
        Assert.Equal(["Mock Song One", "Mock Song Two", "Mock Local Tune"], r.Tracks.Select(t => t.Title));
        Assert.Equal([TrackSource.Server, TrackSource.Server, TrackSource.Local], r.Tracks.Select(t => t.Source));
    }

    [Fact]
    public async Task Songs_PagesSearch3WithEmptyQuery_AndLocalFollowsTheLastPage()
    {
        var seen = new HashSet<string>();
        var r = await Service(Client(), Local("Third Song", "Second Artist", "Second Album"), Local("Home Song"))
            .SongsAsync(0, seen);
        Assert.Null(r.Message);
        Assert.False(r.HasMore);
        Assert.Equal(["Mock Song One", "Mock Song Two", "Third Song", "Home Song"], r.Tracks.Select(t => t.Title));
        Assert.Equal(TrackSource.Server, r.Tracks[2].Source);
    }

    [Fact]
    public async Task TwoServerAlbumsWithOneName_AreBothListed_EachWithItsOwnSongs()
    {
        var s = Service(Client(user: "twins"),
            Local("Blue One", "Twin", "Twin"), Local("Green One", "Twin", "Twin"), Local("Only Here", "Twin", "Twin"));
        var albums = (await s.AlbumsAsync()).Groups;

        Assert.Equal(["al-t1", "al-t2"], albums.Select(a => a.ServerId).Order());
        async Task<IEnumerable<string>> Titles(string id) =>
            (await s.GroupTracksAsync(albums.Single(a => a.ServerId == id))).Tracks.Select(t => t.Title);
        Assert.Equal(["Blue One", "Only Here"], await Titles("al-t1"));
        Assert.Equal(["Green One", "Only Here"], await Titles("al-t2"));
    }

    [Fact]
    public async Task Artists_Albums_ServerThenLocalOnly_AndGroupTracksMerge()
    {
        var s = Service(Client(), Local("Home Take", "Test Artist", "Test Album"), Local("Solo", "Home Band", "Garage"));
        var (artists, m1) = await s.ArtistsAsync();
        Assert.Null(m1);
        Assert.Equal(["Second Artist", "Test Artist", "Home Band"], artists.Select(a => a.Name));
        var albumPage = await s.AlbumsAsync();
        var albums = albumPage.Groups;
        Assert.Null(albumPage.Message);
        Assert.False(albumPage.HasMore);
        Assert.Equal(["Second Album", "Test Album", "Garage"], albums.Select(a => a.Name));

        var album = await s.GroupTracksAsync(albums.Single(a => a.Name == "Test Album"));
        Assert.Equal(["Mock Song One", "Mock Song Two", "Home Take"], album.Tracks.Select(t => t.Title));
        var artist = await s.GroupTracksAsync(artists.Single(a => a.Name == "Test Artist"));
        Assert.Equal(3, artist.Tracks.Count);
        Assert.Equal("Solo", Assert.Single((await s.GroupTracksAsync(artists.Single(a => a.Name == "Home Band"))).Tracks).Title);
    }

    [Fact]
    public async Task Songs_LocalAppearAfterTheFirstServerPage_ThenPagingContinues_NoDuplicates()
    {
        // u=bulk: 1,200 server songs, 50 a page. Two local songs: one new, one that page 3 of the server lists too.
        var s = Service(Client(user: "bulk"), Local("Home Song"), Local("Bulk Song 0120", "Bulk Artist 0", "Bulk Album 0120"));
        var seen = new HashSet<string>();
        var first = await s.SongsAsync(0, seen);
        Assert.True(first.HasMore);
        Assert.Equal(52, first.Tracks.Count); // 50 server songs, then both local ones ("Bulk Song 0120" is not on page 1 yet)
        Assert.Equal(["Home Song", "Bulk Song 0120"], first.Tracks.Skip(50).Select(t => t.Title));
        Assert.Equal(TrackSource.Local, first.Tracks[^1].Source);
        var shown = first.Tracks.ToList();
        for (var page = 1; page <= 3; page++)
        {
            var r = await s.SongsAsync(page, seen);
            Assert.DoesNotContain(r.Tracks, t => t.Source == TrackSource.Local);
            if (r.Superseded is { } keys)
                shown.RemoveAll(t => t.Source == TrackSource.Local && keys.Contains(UnifiedLibrary.DedupeKey(t)));
            shown.AddRange(r.Tracks);
        }
        Assert.Equal(201, shown.Count);
        Assert.Equal(shown.Count, shown.Select(UnifiedLibrary.DedupeKey).Distinct().Count());
        Assert.Equal(TrackSource.Server, shown.Single(t => t.Title == "Bulk Song 0120").Source); // server wins when its page arrives
        Assert.Equal(TrackSource.Local, shown.Single(t => t.Title == "Home Song").Source);
    }

    [Fact]
    public async Task Albums_ArePagedWithoutACap_LocalOnlyFollowFirstPage()
    {
        var s = Service(Client(user: "bulk"), Local("Home Take", "Home Band", "Garage"), Local("Late", "Bulk Artist 0", "Bulk Album 1100"));
        var seen = new HashSet<string>();
        var first = await s.AlbumsAsync(0, seen);
        Assert.True(first.HasMore);
        Assert.Equal(LibraryService.AlbumPage + 2, first.Groups.Count); // a page of server albums, then both local-only ones
        Assert.Equal("Garage", first.Groups[^1].Name);
        var all = first.Groups.ToList();
        for (var page = 1; ; page++)
        {
            var r = await s.AlbumsAsync(page, seen);
            if (r.Superseded is { } keys)
                all.RemoveAll(g => g.ServerId is null && keys.Contains(g.Key));
            all.AddRange(r.Groups);
            if (!r.HasMore)
                break;
        }
        Assert.Equal(1201, all.Count); // 1,200 server albums (past the old 10,000-album loop's page size) + the one local-only
        Assert.Equal(all.Count, all.Select(g => g.Key).Distinct().Count());
        Assert.NotNull(all.Single(g => g.Name == "Bulk Album 1100").ServerId); // server wins
    }
    [Fact]
    public async Task ServerStar_TogglesOnServer_AndReportsErrors()
    {
        var s = Service(Client());
        var third = (await s.SearchAsync("third")).Tracks.Single();
        Assert.False(third.Starred);
        Assert.Null(await s.ToggleStarAsync(third));
        Assert.True(third.Starred);
        Assert.Contains((await s.StarredAsync()).Tracks, t => t.Id == "sg-3");
        Assert.Null(await s.ToggleStarAsync(third));
        Assert.DoesNotContain((await s.StarredAsync()).Tracks, t => t.Id == "sg-3");

        var missing = new Track { Id = "nope", Title = "x", Source = TrackSource.Server, PlaybackUri = "x" };
        Assert.Contains("Wrong username", await Service(Client(user: "baduser")).ToggleStarAsync(missing)); // the server said no
        Assert.False(missing.Starred);
        Assert.NotNull(await Service(null).ToggleStarAsync(missing));
    }

    [Fact]
    public async Task Genre_Random_Starred_UseServerEndpoints()
    {
        var s = Service(Client(), Local("Home Jazz", genre: "jazz"));
        var genre = await s.GenreAsync("Jazz");
        Assert.Equal(["Third Song", "Home Jazz"], genre.Tracks.Select(t => t.Title));
        Assert.Equal(3, (await s.RandomAsync(25)).Tracks.Count(t => t.Source == TrackSource.Server));
        Assert.Equal("Mock Song One", Assert.Single((await s.StarredAsync()).Tracks).Title);
        var (groups, message) = await s.GenresAsync();
        Assert.Null(message);
        Assert.Equal(2, groups.Single(g => g.Name == "Jazz").Count); // server spelling, local song counted in
    }

    [Fact]
    public async Task Works_UnderMusicBasePath()
    {
        var s = Service(Client("http://localhost:5216/music/"));
        Assert.Equal(2, (await s.SearchAsync("test artist")).Tracks.Count);
    }

    [Fact]
    public async Task ServerUnreachable_ShowsMessage_AndLocalStillWorks()
    {
        var s = Service(Client("http://localhost:1"), Local("Home Song", genre: "Folk"));
        var r = await s.SearchAsync("home");
        Assert.True(r.Message!.Contains("unreachable") || r.Message.Contains("did not answer"), r.Message); // the second on a busy machine
        Assert.Equal("Home Song", Assert.Single(r.Tracks).Title);
        Assert.Single((await s.RandomAsync(25)).Tracks);
        Assert.Single((await s.GenreAsync("folk")).Tracks);
        var (groups, message) = await s.GenresAsync();
        Assert.NotNull(message);
        Assert.Equal("Folk", Assert.Single(groups).Name);
    }

    [Fact]
    public async Task ServerError_ShowsMessage()
    {
        var r = await Service(Client(user: "baduser"), Local("Home Song")).SearchAsync("home");
        Assert.Contains("Wrong username or password", r.Message);
        Assert.Single(r.Tracks);
    }

    [Fact]
    public async Task Empty_SaysNothingFound()
    {
        var r = await Service(Client()).SearchAsync("zzzzqqq");
        Assert.Empty(r.Tracks);
        Assert.Equal("Nothing found.", r.Message);
        Assert.False(r.HasMore);
    }

    [Fact]
    public async Task NotConnected_StillSearchesLocal()
    {
        var r = await Service(null, Local("Home Song")).SearchAsync("home");
        Assert.Single(r.Tracks);
        Assert.NotNull(r.Message);
    }

    [Fact]
    public async Task LocalStars_SurviveRestart_AndAppearInStarred()
    {
        var path = Path.Combine(Path.GetTempPath(), "discus-stars-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var track = Local("Home Song");
            Assert.True(new LocalStars(path).Toggle(track));
            Assert.True(track.Starred);

            var s = new LibraryService { Stars = new LocalStars(path) };
            s.SetLocal([Local("Home Song"), Local("Other")]);
            var starred = await s.StarredAsync();
            Assert.Equal("Home Song", Assert.Single(starred.Tracks).Title);

            Assert.False(new LocalStars(path).Toggle(track));
            Assert.False(new LocalStars(path).Contains(track.Id));
        }
        finally
        {
            File.Delete(path);
        }
    }
}

