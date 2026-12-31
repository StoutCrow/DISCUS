using DiscusDesktop.Core;

namespace DiscusDesktop.Tests;

public class RunsOutTests
{
    private static Track Song(string id) => new() { Id = id, Title = id, Source = TrackSource.Local, PlaybackUri = id };

    [Fact]
    public async Task OnlyOnTheLastSong_WithNoRepeatAndNoStopAfter()
    {
        var p = new PlaybackController(new PlaybackTests.FakePlayer());
        await p.PlayFromAsync([Song("a"), Song("b")], 0);
        Assert.False(p.RunsOut);
        await p.NextAsync();
        Assert.True(p.RunsOut);
        p.Repeat = RepeatMode.All;
        Assert.False(p.RunsOut);
        p.Repeat = RepeatMode.Off;
        p.StopAfterCurrent = true;
        Assert.False(p.RunsOut);
        p.StopAfterCurrent = false;
        p.Pause();
        Assert.False(p.RunsOut);
    }
}
