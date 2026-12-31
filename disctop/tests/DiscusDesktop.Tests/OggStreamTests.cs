using DiscusDesktop.Core.Subsonic;

namespace DiscusDesktop.Tests;

public class OggStreamTests
{
    [Theory]
    [InlineData("OPUS 128", true)]
    [InlineData("OGG 192", true)]
    [InlineData("MP3 320", false)]
    [InlineData("FLAC 16/44.1", false)]
    [InlineData(null, false)]
    public void OggSongsAreAskedForAsMp3(string? format, bool asked)
    {
        var client = new SubsonicClient(new HttpClient(), new SubsonicCredentials { ServerUrl = "http://localhost", Username = "u", Password = "p" });
        Assert.Equal(asked, client.BuildStreamUrl("1", format).Contains("&format=mp3"));
    }
}
