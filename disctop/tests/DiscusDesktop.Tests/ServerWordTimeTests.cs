using DiscusDesktop.Core;
using DiscusDesktop.Core.Subsonic;

namespace DiscusDesktop.Tests;

public class ServerWordTimeTests
{
    [Fact]
    public async Task ServerWordTimes_AreAskedForAndUsed()
    {
        var client = new SubsonicClient(new HttpClient(), new SubsonicCredentials { ServerUrl = "http://localhost:5216", Username = "words", Password = "test" });
        var lyrics = await client.GetLyricsBySongIdAsync("sg-1");
        var line = lyrics!.Lines[0];
        Assert.Equal([0, 6, 9, 14], line.Words!.Select(w => w.Start));
        Assert.Equal(TimeSpan.FromSeconds(9.5), line.Words![^1].End);
        Assert.Equal(9500, LyricPieces.Cut(line, lyrics.Lines[1].Time)[^1].To);
    }
}
