using DiscusDesktop.Core;

namespace DiscusDesktop.Tests;

public class StandbyTests
{
    [Theory]
    [InlineData(3, 180, true, false, true)]
    [InlineData(3, 179, true, false, false)]
    [InlineData(3, 600, false, false, false)] // nothing playing: Windows sleeps as usual
    [InlineData(3, 600, true, true, false)]
    [InlineData(0, 600, true, false, false)]
    public void StartsOnlyWhenIdleWithMusic(int minutes, int idleSeconds, bool playing, bool busy, bool starts) =>
        Assert.Equal(starts, Standby.ShouldStart(minutes, TimeSpan.FromSeconds(idleSeconds), playing, busy));
}
