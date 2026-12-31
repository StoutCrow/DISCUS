using DiscusDesktop.Core;
using DiscusDesktop.Core.Subsonic;

namespace DiscusDesktop.Tests;

public class GroupStarTests
{
    [Fact] // needs the mock server
    public async Task StarringAnAlbumAndAnArtist_ShowsInTheLists()
    {
        var client = new SubsonicClient(new HttpClient(), new SubsonicCredentials { ServerUrl = "http://localhost:5216", Username = "test", Password = "test" });
        var album = (await client.GetAlbumsAsync(0, 50))[0];
        var artist = (await client.GetArtistsAsync())[0];
        try
        {
            await client.StarGroupAsync(GroupKind.Album, album.Id, true);
            await client.StarGroupAsync(GroupKind.Artist, artist.Id, true);
            Assert.Equal(album.Id, Assert.Single(await client.GetAlbumsAsync(0, 50, default, AlbumOrder.Starred)).Id);
            Assert.True((await client.GetArtistsAsync()).Single(a => a.Id == artist.Id).Starred);
        }
        finally
        {
            await client.StarGroupAsync(GroupKind.Album, album.Id, false);
            await client.StarGroupAsync(GroupKind.Artist, artist.Id, false);
        }
    }
}