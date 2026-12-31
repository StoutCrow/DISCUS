using DiscusDesktop.Core;

namespace DiscusDesktop.Tests;

public class UnifiedLibraryTests
{
    private static Track MakeTrack(string title, TrackSource source, string? artist = null, string? album = null, string? genre = null, bool starred = false) => new()
    {
        Id = source + title,
        Title = title,
        Artist = artist,
        Album = album,
        Genre = genre,
        Starred = starred,
        Source = source,
        PlaybackUri = title,
    };

    [Fact]
    public void ReplaceAll_MergesServerAndLocalTracks()
    {
        var library = new UnifiedLibrary();
        library.ReplaceAll([MakeTrack("Server Song", TrackSource.Server)], [MakeTrack("Local Song", TrackSource.Local)]);

        Assert.Equal(2, library.AllTracks.Count);
        Assert.Contains(library.AllTracks, t => t.Source == TrackSource.Server);
        Assert.Contains(library.AllTracks, t => t.Source == TrackSource.Local);
    }

    [Fact]
    public void ReplaceAll_DedupesLocalCopyByNormalizedName_ServerWins()
    {
        var library = new UnifiedLibrary();
        library.ReplaceAll(
            [MakeTrack("Mock Song One", TrackSource.Server, "Test Artist", "Test Album")],
            [MakeTrack("mock song one!", TrackSource.Local, "TEST ARTIST", "test-album"),
             MakeTrack("Other", TrackSource.Local, "Test Artist", "Test Album")]);

        Assert.Equal(2, library.AllTracks.Count);
        Assert.Equal(TrackSource.Server, library.AllTracks.Single(t => t.Title.StartsWith("Mock", StringComparison.OrdinalIgnoreCase)).Source);
    }

    [Fact]
    public void ServerAlbumTrackList_IncludesLocalTracksOfSameAlbum()
    {
        var library = new UnifiedLibrary();
        library.ReplaceAll(
            [MakeTrack("A", TrackSource.Server, "X", "Album One")],
            [MakeTrack("B", TrackSource.Local, "X", "ALBUM ONE"), MakeTrack("C", TrackSource.Local, "X", "Elsewhere")]);

        var group = Assert.Single(library.Groups(GroupKind.Album), g => g.Count == 2);
        var tracks = library.TracksIn(GroupKind.Album, group.Key);
        Assert.Equal(["A", "B"], tracks.Select(t => t.Title).Order());
        Assert.Contains(tracks, t => t.Source == TrackSource.Local);
        Assert.Equal(2, library.Groups(GroupKind.Album).Count);
    }

    [Fact]
    public void ArtistsAndGenres_GroupAcrossSources()
    {
        var library = new UnifiedLibrary();
        library.ReplaceAll(
            [MakeTrack("A", TrackSource.Server, "The Band", genre: "Rock")],
            [MakeTrack("B", TrackSource.Local, "the band", genre: "rock"), MakeTrack("C", TrackSource.Local, genre: "Jazz")]);

        Assert.Equal(2, Assert.Single(library.Groups(GroupKind.Artist), g => g.Name == "The Band").Count);
        Assert.Equal(2, library.Groups(GroupKind.Genre).Single(g => g.Name == "Rock").Count);
        Assert.Contains(library.Groups(GroupKind.Artist), g => g.Name == "Unknown");
    }

    [Fact]
    public void Starred_Random_AndSearch_SeeBothSources()
    {
        var library = new UnifiedLibrary();
        library.ReplaceAll(
            [MakeTrack("Streamed Jazz", TrackSource.Server, starred: true)],
            [MakeTrack("Local Jazz", TrackSource.Local), MakeTrack("Other", TrackSource.Local, genre: "Jazz")]);

        Assert.Equal(3, library.Search("jazz").Count);
        Assert.Single(library.Starred());
        Assert.Equal(2, library.Random(2, new Random(1)).Count);
        Assert.Equal(3, library.Random(10).Count);
    }
}
