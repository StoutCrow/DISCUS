using DiscusDesktop.Core;

namespace DiscusDesktop.Tests;

public class PictureToolsTests
{
    // grey everywhere, with the named pixels white
    private static byte[] Picture(int side, Func<int, int, bool> white)
    {
        var pixels = new byte[side * side * 4];
        for (var y = 0; y < side; y++)
            for (var x = 0; x < side; x++)
                for (var c = 0; c < 4; c++)
                    pixels[(y * side + x) * 4 + c] = c == 3 || white(x, y) ? (byte)255 : (byte)100;
        return pixels;
    }

    [Fact]
    public void StraighteningTheWholePictureLeavesIt()
    {
        var picture = Picture(8, (x, y) => x < 3 && y < 5);
        var (pixels, width, height) = PictureTools.Straighten(picture, 8, 8, [(0, 0), (8, 0), (8, 8), (0, 8)]);
        Assert.Equal((8, 8), (width, height));
        Assert.Equal(picture, pixels);
    }

    [Fact]
    public void ASlantedSquareFillsTheRectangle()
    {
        // white inside a shape that narrows towards the top, as a sleeve seen from below
        var picture = Picture(40, (x, y) => y is >= 10 and < 30 && x >= 20 - (5 + (y - 10) / 2.0) && x < 20 + (5 + (y - 10) / 2.0));
        var (pixels, width, height) = PictureTools.Straighten(picture, 40, 40, [(15, 10), (25, 10), (35, 30), (5, 30)]);
        Assert.Equal((20, 22), (width, height));
        foreach (var (x, y) in new[] { (2, 2), (17, 2), (2, 19), (17, 19), (10, 11) })
            Assert.True(pixels[(y * width + x) * 4] > 200, $"{x},{y}");
    }

    [Fact]
    public void TheBackgroundGoesAndTheThingStaysWithWhatItEncloses()
    {
        // a white ring on grey: the grey inside the ring is not reached from the edges
        var picture = Picture(12, (x, y) => x is >= 3 and <= 8 && y is >= 3 and <= 8 && (x is 3 or 8 || y is 3 or 8));
        var cleared = PictureTools.ClearBackground(picture, 12, 12, 20, (1, 2, 3));
        Assert.Equal([3, 2, 1, 255], cleared[..4]);
        Assert.Equal(255, cleared[(3 * 12 + 3) * 4]);
        Assert.Equal(100, cleared[(5 * 12 + 5) * 4]);
    }
}
