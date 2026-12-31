using DiscusDesktop.Core;

namespace DiscusDesktop.Tests;

public sealed class CollectionVisualTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("discus-collection-visual-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void DiscDetails_PreservesTracksAndNotes_ForCaseFlipView()
    {
        var discs = new OwnedDiscs(_dir);
        var details = new DiscDetails(_dir);
        var disc = new OwnedDisc("cd", "Boards of Canada", "Music Has the Right to Children", 1998);
        discs.Add(disc);

        var detail = new DiscDetail(
            "cd",
            "Boards of Canada",
            "Music Has the Right to Children",
            Label: "Warp",
            Catalog: "WARPCD55",
            Edition: "UK First Press",
            Genre: "Electronic",
            Condition: "NM",
            Place: "Shelf A2",
            Note: "Gatefold digipak with braille-style sticker.",
            Tracks: ["Wildlife Analysis", "An Eagle in Your Mind", "Roygbiv"]);
        details.Set(disc, disc, detail);

        var reloaded = new DiscDetails(_dir).Lookup()("cd", "Boards of Canada", "Music Has the Right to Children");
        Assert.NotNull(reloaded);
        Assert.Equal("Warp", reloaded.Label);
        Assert.Equal("WARPCD55", reloaded.Catalog);
        Assert.Equal("Gatefold digipak with braille-style sticker.", reloaded.Note);
        Assert.Equal(new[] { "Wildlife Analysis", "An Eagle in Your Mind", "Roygbiv" }, reloaded.Tracks);
        Assert.True(reloaded.Matches("Roygbiv"));
    }

    [Fact]
    public void BurnedMixtape_MetadataRoundTrips_ForSharpieCdrPresentation()
    {
        var discs = new OwnedDiscs(_dir);
        var details = new DiscDetails(_dir);
        var mixtape = new OwnedDisc("cd", "Various", "Summer Drive Mixtape 04", 2004);
        discs.Add(mixtape);

        details.Set(mixtape, mixtape, new DiscDetail(
            "cd",
            "Various",
            "Summer Drive Mixtape 04",
            Edition: "Burned CD-R",
            Note: "Sharpie-labeled Memorex 700MB",
            Tracks: ["Track 01", "Track 02"]));

        var found = new DiscDetails(_dir).Lookup()("cd", "Various", "Summer Drive Mixtape 04");
        Assert.NotNull(found);
        Assert.True(found.Matches("CD-R"));
        Assert.True(found.Matches("Sharpie"));
    }

    [Fact]
    public void DiscShelves_ArrangeByPlaceAndYear_GroupsPlanksCorrectly()
    {
        var albums = new[]
        {
            new LibraryGroup(GroupKind.Album, "a1", "Blue Train", 5, Artist: "John Coltrane", Year: 1957, Genre: "Jazz"),
            new LibraryGroup(GroupKind.Album, "a2", "Dummy", 11, Artist: "Portishead", Year: 1994, Genre: "Trip Hop"),
            new LibraryGroup(GroupKind.Album, "a3", "Unknown", 4, Artist: "Artist", Year: 0),
        };

        var byYear = DiscShelves.Arrange(albums, ShelfSort.Year, perShelf: 2);
        Assert.Equal(new[] { "1950s", "1990s", "Year unknown" }, byYear.Select(s => s.Heading));

        var byPlace = DiscShelves.Arrange(albums, ShelfSort.Place, perShelf: 2, g => g.Name == "Dummy" ? "Crate 2" : null);
        Assert.Equal(new[] { "Kept in Crate 2", "Place not given" }, byPlace.Select(s => s.Heading));
    }
}
