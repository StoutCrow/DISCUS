using DiscusDesktop.Core;
using DiscusDesktop.Core.Subsonic;

namespace DiscusDesktop.Tests;

/// <summary>Needs the mock server on port 5216, like the other server tests.</summary>
[Collection("MockStars")] // one at a time: they read and change the mock server's stars and dislikes
public class TasteTests
{
    private static LibraryService Service() => new()
    {
        Client = new SubsonicClient(new HttpClient(), new SubsonicCredentials { ServerUrl = "http://localhost:5216", Username = "test", Password = "test" }),
    };

    private static Track Local(string title, string? path = null) => new()
    {
        Id = path ?? $@"C:\music\{title}.mp3", Title = title, Artist = "Taste", Source = TrackSource.Local, PlaybackUri = "x",
    };

    private static string Temp() => Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");

    [Fact]
    public async Task HeartReplacesTheMarkAndItsRemovalLeavesNone()
    {
        var s = Service();
        // one that is not starred to begin with, and left that way: other tests share the mock server
        var song = (await s.Client!.SearchSongsAsync("", 0, 10)).Last(t => !t.Starred);
        var rating = song.Rating;
        try
        {
            Assert.Null(await s.SetMarkAsync(song, Mark.Disliked));
            Assert.Equal(Mark.Disliked, s.MarkOf(song));
            Assert.Equal(LibraryService.Never, s.Weights()(song));
            Assert.Null(await s.SetMarkAsync(song, Mark.Liked));

            var other = Service(); // another device
            await other.RefreshMarksAsync();
            Assert.Equal(Mark.Liked, other.MarkOf(song));
            Assert.DoesNotContain((await other.PlaylistsAsync()).Groups, g => LibraryService.IsMarkList(g.Name));

            Assert.Null(await s.ToggleStarAsync(song));
            Assert.Equal(LibraryService.HeartedMessage, await s.SetMarkAsync(song, Mark.Disliked));
            Assert.True(song.Starred);
            Assert.Null(await s.ToggleStarAsync(song));
            await other.RefreshMarksAsync();
            Assert.Equal(Mark.None, other.MarkOf(song));
            Assert.Equal(rating, (await s.Client.GetSongAsync(song.Id))!.Rating);
        }
        finally
        {
            if (song.Starred)
                await s.ToggleStarAsync(song);
            await s.SetMarkAsync(song, Mark.None);
        }
    }

    [Fact]
    public async Task LocalMarksAreKeptAndADamagedFileIsKeptAside()
    {
        var path = Temp();
        var song = Local("Kept");
        var s = new LibraryService { Marks = new LocalMarks(path) };
        Assert.Null(await s.SetMarkAsync(song, Mark.Liked));
        Assert.Equal(Mark.Liked, new LocalMarks(path).Of(song.Id));

        File.WriteAllText(path, "not json");
        s.Marks = new LocalMarks(path);
        Assert.Null(await s.SetMarkAsync(song, Mark.Disliked));
        Assert.Equal("not json", File.ReadAllText(path + ".bad")); // the damaged file is kept beside it
        File.Delete(path + ".bad");
        File.Delete(path);
    }

    [Fact]
    public void MixesNeverPickADislikedSong()
    {
        var seed = Local("Seed");
        var songs = Enumerable.Range(0, 20).Select(i => Local("Song " + i)).ToList();
        var picks = SongMix.Build(new MixRequest([seed])
        {
            Exclude = new HashSet<string> { SongMix.SongKey(seed) },
            Taste = t => t.Title == "Song 3" ? LibraryService.Never : LibraryService.Plain,
        }, songs, new Random(1));
        Assert.NotEmpty(picks);
        Assert.DoesNotContain(picks, p => p.Track.Title == "Song 3");
    }

    [Fact]
    public async Task ShuffleKeepsDislikedSongsAtTheEndAndFavoritesEarlier()
    {
        var songs = Enumerable.Range(0, 10).Select(i => Local("S" + i)).ToList();
        var early = 0;
        for (var run = 0; run < 200; run++)
        {
            var playback = new PlaybackController(new PlaybackTests.FakePlayer(), new Random(run))
            {
                Taste = () => t => t.Title == "S1" ? LibraryService.Never : t.Title == "S2" ? LibraryService.Hearted : LibraryService.Plain,
                Shuffle = true,
            };
            await playback.PlayFromAsync(songs, 0);
            Assert.Equal("S0", playback.Queue[0].Title);
            Assert.Equal("S1", playback.Queue[^1].Title);
            Assert.Equal(10, playback.Queue.Count);
            if (playback.Queue.Take(4).Any(t => t.Title == "S2"))
                early++;
        }
        Assert.InRange(early, 100, 200); // an even shuffle would give about 75
    }
}
