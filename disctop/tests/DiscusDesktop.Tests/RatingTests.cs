using DiscusDesktop.Core;
using DiscusDesktop.Core.Subsonic;

namespace DiscusDesktop.Tests;

public class RatingTests
{
    [Fact] // needs the mock server
    public async Task ARatingIsSavedAndReadBack()
    {
        var client = new SubsonicClient(new HttpClient(), new SubsonicCredentials { ServerUrl = "http://localhost:5216", Username = "test", Password = "test" });
        var id = (await client.GetRandomSongsAsync(1))[0].Id;
        try
        {
            await client.SetRatingAsync(id, 4);
            Assert.Equal(4, (await client.SearchSongsAsync("", 0, 500)).Single(t => t.Id == id).Rating);
        }
        finally
        {
            await client.SetRatingAsync(id, 0);
        }
    }
}