using DiscusDesktop.Core;

namespace DiscusDesktop.Tests;

public class ShelfColorTests
{
    [Fact]
    public void Colors_run_as_a_rainbow_with_grey_after()
    {
        var hues = new[] { (200, 20, 40), (220, 180, 30), (30, 160, 60), (40, 60, 200), (120, 120, 125) }
            .Select(c => DiscShelves.Hue((byte)c.Item1, (byte)c.Item2, (byte)c.Item3)).ToList();

        Assert.Equal(hues.Order(), hues);
        Assert.Equal(DiscShelves.Grey, hues[^1]);
    }
}