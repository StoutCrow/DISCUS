using DiscusDesktop.Core;
using Xunit;

namespace DiscusDesktop.Tests;

public class DiscShelfTests
{
    private static LibraryGroup Album(string name, int year = 0, string? genre = null, string artist = "a") =>
        new(GroupKind.Album, $"{artist}|{UnifiedLibrary.Normalize(name)}", name, 0, Artist: artist, Year: year, Genre: genre);

    private static string[] Names(IEnumerable<Shelf> shelves) => shelves.SelectMany(s => s.Albums).Select(a => a.Name).ToArray();

    [Fact]
    public void YearGoesByDecadeThenYearThenNameWithUnknownLast()
    {
        var shelves = DiscShelves.Arrange([Album("d"), Album("c", 1995), Album("b", 1991), Album("a", 1995), Album("e", 1980)], ShelfSort.Year, 9);
        Assert.Equal(["e", "b", "a", "c", "d"], Names(shelves));
        Assert.Equal(["1980s", "1990s", "Year unknown"], shelves.Select(s => s.Heading));
    }

    [Fact]
    public void GenreIgnoresSpellingAndOnlyTheFirstShelfOfASectionIsNamed()
    {
        var shelves = DiscShelves.Arrange([Album("x"), Album("c", genre: "rock"), Album("a", genre: "Rock"), Album("b", genre: "Jazz")], ShelfSort.Genre, 1);
        Assert.Equal(["b", "a", "c", "x"], Names(shelves));
        Assert.Equal(["Jazz", "Rock", null, "No genre"], shelves.Select(s => s.Heading));
    }

    [Fact]
    public async Task ALocalAlbumTakesYearAndGenreFromWhicheverSongHasThemAlsoAfterARestart()
    {
        static Track Song(string title, int year, string? genre) => new()
        {
            Id = @"C:\music\" + title + ".mp3", Title = title, Artist = "a", Album = "b", Year = year, Genre = genre,
            Source = TrackSource.Local, PlaybackUri = @"C:\music\" + title + ".mp3",
        };
        var path = Path.Combine(Path.GetTempPath(), $"local-{Guid.NewGuid():N}.json");
        try
        {
            LocalLibraryCache.Save(path, [Song("one", 0, null), Song("two", 1997, "Rock")]);
            var service = new LibraryService();
            service.SetLocal(LocalLibraryCache.Load(path)!.ToList());

            var album = Assert.Single((await service.AlbumsAsync()).Groups);
            Assert.Equal((1997, "Rock"), (album.Year, album.Genre));
        }
        finally
        {
            File.Delete(path);
        }
    }
}
