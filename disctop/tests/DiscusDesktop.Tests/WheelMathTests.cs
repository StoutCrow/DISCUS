using DiscusDesktop.Core;
using Xunit;

namespace DiscusDesktop.Tests;

public class WheelMathTests
{
    [Fact]
    public void ANotchAndItsPiecesMoveAlike()
    {
        Assert.Equal(72, WheelMath.Distance(-120, 3, 500, 100));
        Assert.Equal(7.2, WheelMath.Distance(-12, 3, 500, 100), 3);
        Assert.Equal(-144, WheelMath.Distance(120, 6, 500, 100));
        Assert.Equal(500, WheelMath.Distance(-120, -1, 500, 100)); // "one screen at a time"
        Assert.Equal(36, WheelMath.Distance(-120, 3, 500, 50));
        Assert.Equal(18, WheelMath.Distance(-120, 3, 500, 0)); // a broken setting still scrolls
    }

    [Fact]
    public void OnlyWholeNotchesGlide()
    {
        Assert.True(WheelMath.Glides(-240));
        Assert.False(WheelMath.Glides(-12));
        Assert.False(WheelMath.Glides(130));
    }

    [Fact]
    public void AGlideArrivesWhateverTheFrameRate()
    {
        foreach (var frame in new[] { 7.0, 16.0, 50.0 })
        {
            var (at, time) = (0.0, 0.0);
            while (at < 120 && time < 1000)
                (at, time) = (WheelMath.Step(at, 120, frame), time + frame);
            Assert.Equal(120, at);
            Assert.InRange(time, 150, 350);
        }
    }
}
