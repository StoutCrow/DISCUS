using DiscusDesktop.Core;

namespace DiscusDesktop.Tests;

public class RoomLightTests
{
    [Theory]
    [InlineData(8, true, false)]
    [InlineData(13, false, false)]
    [InlineData(18, true, true)]
    [InlineData(2, true, true)]
    public void Morning_is_cool_midday_unlit_evening_and_night_warm(int hour, bool lit, bool warm)
    {
        var light = RoomLight.At(hour);

        Assert.Equal(lit, light.Strength > 0);
        Assert.Equal(warm, light.R > light.B);
    }
}