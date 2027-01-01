using System.Net;
using DiscusDesktop.Core.Metadata;

namespace DiscusDesktop.Tests;

public class AlbumAboutTests
{
    private sealed class Web(string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) });
    }

    private static Task<ArtistBio?> Ask(string album) => new SongInfoClient(new HttpClient(new Web(
        """{"album":[{"idAlbum":"7","strArtist":"Pink Floyd","strAlbum":"Animals","strDescriptionEN":"A record about pigs."}]}""")))
        .AlbumAboutAsync("Pink Floyd", album);

    [Fact]
    public async Task The_named_album_is_described() => Assert.Equal("A record about pigs.", (await Ask("Animals"))?.Text);

    [Fact]
    public async Task Another_album_in_the_answer_is_not_taken() => Assert.Null(await Ask("Meddle"));
}