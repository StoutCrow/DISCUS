using DiscusDesktop.Core;

namespace DiscusDesktop.Tests;

public class CustomiseTests
{
    [Fact]
    public void AnyAccentStaysReadable()
    {
        (byte, byte, byte)[] light = [(0xF6, 0xF4, 0xF0), (0xF0, 0xED, 0xE7), (0xE1, 0xDD, 0xD4), (255, 255, 255)];
        (byte, byte, byte)[] dark = [(0x14, 0x13, 0x11), (0x1B, 0x1A, 0x18), (0x34, 0x32, 0x2E)];
        for (var r = 0; r <= 255; r += 51)
        for (var g = 0; g <= 255; g += 51)
        for (var b = 0; b <= 255; b += 51)
            foreach (var (theme, grounds) in new[] { (false, light), (true, dark) })
            {
                var c = Customise.Readable(((byte)r, (byte)g, (byte)b), theme, grounds);
                Assert.All(grounds, bg => Assert.True(CoverColour.Contrast(c, bg) >= 4.5, $"{r},{g},{b} dark={theme}"));
            }
    }

    [Theory]
    [InlineData("#2868C7", true)]
    [InlineData("2868c7", true)]
    [InlineData("#28C", false)]
    [InlineData("blue", false)]
    [InlineData(null, false)]
    public void ParsesOnlySixHexDigits(string? text, bool ok) => Assert.Equal(ok, Customise.ParseColour(text) is not null);

    [Fact]
    public void ResetBringsBackEverything()
    {
        var s = new AppSettings { AccentColor = "#2868C7", DeckFinish = "oak", RecordColour = "red", IconColor = "blue", HiddenSidebar = ["MixesButton"], HiddenTabs = ["Songs"] };
        Customise.Reset(s);
        Assert.Null(s.AccentColor);
        Assert.Null(s.IconColor);
        Assert.Equal("walnut", s.DeckFinish);
        Assert.Equal("black", s.RecordColour);
        Assert.Empty(s.HiddenSidebar);
        Assert.Empty(s.HiddenTabs);
    }

    [Fact]
    public void UnknownChoicesFallBackToTheDefaults()
    {
        Assert.Equal("walnut", Customise.Finish("plaid").Id);
        Assert.Equal("black", Customise.Record(null).Id);
    }
}
