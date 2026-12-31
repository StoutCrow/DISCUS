using System.Net;
using DiscusDesktop.Core;
using DiscusDesktop.Core.Subsonic;

namespace DiscusDesktop.Tests;

public class AlbumOrderTests
{
    private sealed class Capture : HttpMessageHandler
    {
        public string Asked = "";

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Asked = request.RequestUri!.Query;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"subsonic-response":{"status":"ok","albumList2":{"album":[{"id":"a","name":"A","coverArt":"al-a"}]}}}"""),
            });
        }
    }

    [Theory]
    [InlineData(AlbumOrder.Name, "alphabeticalByName")]
    [InlineData(AlbumOrder.Newest, "newest")]
    [InlineData(AlbumOrder.RecentlyPlayed, "recent")]
    [InlineData(AlbumOrder.MostPlayed, "frequent")]
    [InlineData(AlbumOrder.Random, "random")]
    public async Task TheOrderReachesTheServer_AndOnlyNameOrderAddsLocalAlbums(AlbumOrder order, string type)
    {
        var handler = new Capture();
        var service = new LibraryService
        {
            Client = new SubsonicClient(new HttpClient(handler), new SubsonicCredentials { ServerUrl = "http://x", Username = "u", Password = "p" }),
            AlbumOrder = order,
        };
        service.SetLocal([new Track { Id = "l", Title = "t", Album = "Only here", Source = TrackSource.Local, PlaybackUri = "l" }]);
        var page = await service.AlbumsAsync();
        Assert.Contains("type=" + type, handler.Asked);
        Assert.Equal(order == AlbumOrder.Name ? 2 : 1, page.Groups.Count);
    }

    [Fact]
    public async Task TheShelfAsksByName_GetsCovers_AndLeavesTheTabsOrder()
    {
        var handler = new Capture();
        var service = new LibraryService
        {
            Client = new SubsonicClient(new HttpClient(handler), new SubsonicCredentials { ServerUrl = "http://x", Username = "u", Password = "p" }),
            AlbumOrder = AlbumOrder.Newest,
        };
        service.SetLocal([new Track { Id = "l", Title = "t", Album = "Only here", Source = TrackSource.Local, PlaybackUri = "c:/l.flac" }]);
        var groups = (await service.AlbumsAsync(order: AlbumOrder.Name)).Groups;
        Assert.Contains("type=alphabeticalByName", handler.Asked);
        Assert.Equal(AlbumOrder.Newest, service.AlbumOrder);
        Assert.Equal("al-a", groups[0].Cover!.CoverArtId);
        Assert.Equal("c:/l.flac", groups[1].Cover!.PlaybackUri);
    }
}