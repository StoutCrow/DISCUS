using DiscusDesktop.Core;
using Xunit;

namespace DiscusDesktop.Tests;

public class FeatureTourTests
{
    [Fact]
    public void OnlyWhatIsOnTheScreen_InOrder()
    {
        string[] there = ["settings", "modes", "lyrics"];
        Assert.Equal(["modes", "lyrics", "settings"], FeatureTour.Pick(there.Contains).Select(s => s.Key));
        Assert.Empty(FeatureTour.Pick(_ => false));
    }

    [Fact]
    public void NeverMoreThanSeven_EachInAFewWords()
    {
        var all = FeatureTour.Pick(_ => true);
        Assert.Equal(FeatureTour.Most, all.Count);
        Assert.DoesNotContain(all, s => s.Key == "labels");
        Assert.All(FeatureTour.Steps, s => Assert.InRange(s.Text.Length, 1, 75));
    }

    [Theory]
    [InlineData(800, 10, 100, 30)]   // at the top: below it
    [InlineData(10, 860, 100, 30)]   // at the bottom: above it
    [InlineData(0, 0, 190, 900)]     // as tall as the window: beside it
    [InlineData(1500, 0, 100, 900)]
    [InlineData(1590, 400, 30, 30)]
    public void TheLabelStaysInTheWindow_AndOffItsControl(double x, double y, double w, double h)
    {
        var (cx, cy) = FeatureTour.Place(x, y, w, h, 320, 140, 1600, 900);
        Assert.InRange(cx, 0, 1600 - 320);
        Assert.InRange(cy, 0, 900 - 140);
        Assert.True(cx + 320 <= x || cx >= x + w || cy + 140 <= y || cy >= y + h);
    }
}
