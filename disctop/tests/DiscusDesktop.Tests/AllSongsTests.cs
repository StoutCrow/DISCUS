using DiscusDesktop.Core;
using DiscusDesktop.Core.Subsonic;

namespace DiscusDesktop.Tests;

/// <summary>The whole library in memory, as the search and the Songs list use it. Needs the mock server on :5216.</summary>
[Collection("MockStars")]
public class AllSongsTests
{
    private static SubsonicClient Client(string url = "http://localhost:5216", string user = "bulk") =>
        new(new HttpClient(), new SubsonicCredentials { ServerUrl = url, Username = user, Password = "test" });

    private static Track Song(string title, string? artist = null, string? album = null, DateTime? added = null) => new()
    {
        Id = @"C:\nowhere\" + title + ".mp3", Title = title, Artist = artist, Album = album, Added = added, Source = TrackSource.Local, PlaybackUri = @"C:\nowhere\" + title + ".mp3",
    };

    private static LibraryService Service(SubsonicClient? client, params Track[] local)
    {
        var s = new LibraryService { Client = client, Timeout = TimeSpan.FromSeconds(5) };
        s.SetLocal(local);
        return s;
    }

    [Fact]
    public async Task Every_page_of_the_server_is_read_and_local_doubles_are_left_out()
    {
        var s = Service(Client(), Song("Home Song"), Song("Bulk Song 0120", "Bulk Artist 0", "Bulk Album 0120"));
        var told = 0;
        s.AllSongsChanged += () => told++;
        Assert.False(s.AllRead);
        Assert.Null(await s.ReadAllAsync());
        Assert.True(s.AllRead);
        Assert.True(told >= 2); // usable before the last page is in
        Assert.Equal(1201, s.AllSongs().Count);
        Assert.Same(s.AllSongs(), s.AllSongs());
        Assert.Equal(TrackSource.Server, s.AllSongs().Single(t => t.Title == "Bulk Song 0120").Source);
        var before = told;
        await s.ReadAllAsync(); // fresh enough: not asked again
        Assert.Equal(before, told);
    }

    [Fact]
    public async Task A_song_far_down_the_server_is_found_with_words_from_several_fields()
    {
        var s = Service(Client(), Song("D\u00e9j\u00e0 Vu", "T.N.T."));
        Assert.Equal("Bulk Song 1180", (await s.FindSongsAsync("album 1180 bulk")).Tracks[0].Title);
        Assert.Equal("D\u00e9j\u00e0 Vu", (await s.FindSongsAsync("tnt deja")).Tracks.Single().Title);
        Assert.Equal("D\u00e9j\u00e0 Vu", (await s.FindSongsAsync("dejja vu")).Tracks.Single().Title);
        Assert.Equal("Nothing found.", (await s.FindSongsAsync("zzzzqqq")).Message);
    }

    [Fact]
    public async Task Without_the_server_the_songs_here_are_still_found_and_it_is_said()
    {
        var none = Service(null, Song("Home Song"));
        Assert.Single((await none.FindSongsAsync("home")).Tracks);
        var dead = Service(Client("http://localhost:1"), Song("Home Song"));
        var r = await dead.FindSongsAsync("home");
        Assert.Single(r.Tracks);
        Assert.Contains("unreachable", r.Message);
        Assert.Single((await dead.AllSongsAsync(SongOrder.Title)).Tracks);
    }

    [Fact]
    public void Songs_sort_as_a_person_would()
    {
        Track[] songs = [Song("zebra", "The Beatles", "B", new(2026, 1, 2)), Song("\"Apple\"", "abba", "C", new(2026, 1, 3)), Song("Mango", null, "a", new(2026, 1, 1))];
        string Order(SongOrder o) => string.Join(",", LibraryService.Sorted(songs, o).Select(t => t.Title.Trim('"')));
        Assert.Equal("Apple,Mango,zebra", Order(SongOrder.Title));
        Assert.Equal("Apple,zebra,Mango", Order(SongOrder.Artist)); // no artist comes last
        Assert.Equal("Mango,zebra,Apple", Order(SongOrder.Album));
        Assert.Equal("Apple,zebra,Mango", Order(SongOrder.Newest));
    }

    [Fact]
    public async Task A_heart_given_elsewhere_shows_in_the_whole_list()
    {
        var s = Service(Client(user: "test"));
        await s.ReadAllAsync();
        var other = (await s.Client!.SearchSongsAsync("", 0, 10)).First(t => !t.Starred);
        Assert.Null(await s.ToggleStarAsync(other));
        Assert.True(s.AllSongs().Single(t => t.Id == other.Id).Starred);
        Assert.Null(await s.ToggleStarAsync(other));
        Assert.False(s.AllSongs().Single(t => t.Id == other.Id).Starred);
    }

    [Fact]
    public void ArtistsFromBothSidesAreOneAlphabet_AndTheIsNotALetter()
    {
        LibraryGroup G(string name, GroupKind kind = GroupKind.Artist) => new(kind, name, name, 0);
        Assert.Equal(["Abba", "The Beatles", "Beck", "The The", "Zappa"],
            LibraryService.ByName([G("Beck"), G("Zappa"), G("Abba"), G("The The"), G("The Beatles")]).Select(g => g.Name));
        Assert.Equal(["Back", "The Album", "Zoo"], LibraryService.ByName([G("The Album", GroupKind.Album), G("Zoo", GroupKind.Album), G("Back", GroupKind.Album)]).Select(g => g.Name));
    }
}
