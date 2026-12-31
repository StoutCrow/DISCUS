using DiscusDesktop.Core;

namespace DiscusDesktop.Tests;

public class AlbumArtistTests
{
    private static Track Song(string title, string artist, string? albumArtist) => new()
    {
        Id = title, Title = title, Artist = artist, Album = "Nights", AlbumArtist = albumArtist, Source = TrackSource.Local, PlaybackUri = title,
    };

    [Fact]
    public async Task ASongWithAGuestStaysOnItsAlbum()
    {
        var folder = Directory.CreateTempSubdirectory("discus-albumartist").FullName;
        try
        {
            var path = Path.Combine(folder, "library.json");
            LocalLibraryCache.Save(path, [Song("one", "Ann", "Ann"), Song("two", "Ann; Ben", "Ann")]);
            var service = new LibraryService();
            service.SetLocal(LocalLibraryCache.Load(path));
            var album = Assert.Single((await service.AlbumsAsync()).Groups);
            Assert.Equal("Ann", album.Artist);
            Assert.Equal(2, (await service.GroupTracksAsync(album)).Tracks.Count);
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public async Task UntaggedGuestSongsShowAsOneAlbum()
    {
        var service = new LibraryService();
        service.SetLocal([Song("one", "Ann", null), Song("two", "Ann feat. Ben", null), Song("three", "Ann; Cy", null)]);
        var album = Assert.Single((await service.AlbumsAsync()).Groups);
        Assert.Equal("Ann", album.Artist);
        Assert.Equal(3, (await service.GroupTracksAsync(album)).Tracks.Count);
    }

    [Fact]
    public void ARetaggedSongChangesTheCachedListsSignature()
    {
        var before = LocalLibraryCache.Signature([Song("one", "Ann", null)]);
        Assert.Equal(before, LocalLibraryCache.Signature([Song("one", "Ann", null)]));
        Assert.NotEqual(before, LocalLibraryCache.Signature([Song("one", "Ann", "Ann")]));
        Assert.NotEqual(before, LocalLibraryCache.Signature([Song("one", "Ann; Ben", null)]));
    }

    [Fact]
    public void GuestsCountAsTheMainArtistWithoutTheTag()
    {
        foreach (var guest in new[] { "Ann; Ben", "Ann feat. Ben", "Ann (ft. Ben)" })
            Assert.Equal("Ann", Song("g", guest, null).AlbumBy);
        Assert.Equal("Earth, Wind & Fire", Song("e", "Earth, Wind & Fire", null).AlbumBy);
    }

    [Fact]
    public void TheQueueKeepsTheAlbumArtist()
    {
        Assert.Equal("Ann", QueueStore.Entry.From(Song("two", "Ann; Ben", "Ann")).ToTrack().AlbumBy);
        Assert.Equal("Ann", Song("one", "Ann", null).AlbumBy);
        Assert.True(CrossfadePlan.SameAlbum(Song("one", "Ann", "Ann"), Song("two", "Ann; Ben", "Ann")));
    }
}
