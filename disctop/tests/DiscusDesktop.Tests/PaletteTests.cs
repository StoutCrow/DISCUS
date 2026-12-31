using System.Text.RegularExpressions;
using DiscusDesktop.Core;

namespace DiscusDesktop.Tests;

/// <summary>Reads the four palettes from the XAML and checks text contrast (WCAG 4.5:1) on every surface text sits on.</summary>
public class PaletteTests
{
    private static Dictionary<string, (int A, byte R, byte G, byte B)> LoadRaw(params string[] files)
    {
        var dir = AppContext.BaseDirectory;
        while (!Directory.Exists(Path.Combine(dir, "src")))
            dir = Path.GetDirectoryName(dir)!;
        var raw = new Dictionary<string, (int A, byte R, byte G, byte B)>();
        foreach (var f in files) // later files override, as merged dictionaries do
            foreach (Match m in Regex.Matches(File.ReadAllText(Path.Combine(dir, "src", "DiscusDesktop.App", "Themes", f)),
                         "x:Key=\"(\\w+)\" Color=\"#([0-9A-Fa-f]{2})([0-9A-Fa-f]{6})\""))
            {
                var v = Convert.ToInt32(m.Groups[3].Value, 16);
                raw[m.Groups[1].Value] = (Convert.ToInt32(m.Groups[2].Value, 16), (byte)(v >> 16), (byte)(v >> 8), (byte)v);
            }
        return raw;
    }

    private static Dictionary<string, (byte R, byte G, byte B)> Load(params string[] files)
    {
        var raw = LoadRaw(files);
        // Complex surfaces are translucent over the backdrop; judge them composited on its resting colour.
        var back = raw["BackdropBrush"];
        return raw.ToDictionary(p => p.Key, p =>
        {
            var (a, r, g, b) = p.Value;
            byte Mix(byte f, byte k) => (byte)((f * a + k * (255 - a)) / 255);
            return (Mix(r, back.R), Mix(g, back.G), Mix(b, back.B));
        });
    }

    [Theory]
    [InlineData("Simple.xaml")]
    [InlineData("Simple.xaml", "Complex.xaml")]
    [InlineData("Simple.xaml", "Simple.Dark.xaml")]
    [InlineData("Simple.xaml", "Complex.xaml", "Simple.Dark.xaml", "Complex.Dark.xaml")]
    public void TextIsReadableOnEverySurface(params string[] files)
    {
        var c = Load(files);
        foreach (var surface in new[] { "BackdropBrush", "SurfaceBrush", "HoverBg", "SelectionBg", "ButtonBg", "ButtonHoverBg", "FieldBg", "CoverPlaceholderBg" })
            Assert.True(CoverColour.Contrast(c["TextFg"], c[surface]) >= 4.5, $"TextFg on {surface} in {string.Join("+", files)}");
        foreach (var surface in new[] { "BackdropBrush", "SurfaceBrush", "HoverBg", "SelectionBg", "FieldBg", "CoverPlaceholderBg" })
            Assert.True(CoverColour.Contrast(c["SubtleFg"], c[surface]) >= 4.5, $"SubtleFg on {surface} in {string.Join("+", files)}");
        Assert.True(CoverColour.Contrast(c["OnAccentFg"], c["AccentBrush"]) >= 4.5, "OnAccentFg on AccentBrush");
        Assert.True(CoverColour.Contrast(c["AccentBrush"], c["SurfaceBrush"]) >= 4.5, "AccentBrush (current-row marker) on SurfaceBrush");
        Assert.True(CoverColour.Contrast(c["ProgressBrush"], c["TrackBrush"]) >= 1.5, "progress fill against its track");
    }

    /// <summary>The light Complex backdrop takes the cover's colours, overlapped and blended. Every channel of them has a floor,
    /// so the darkest thing any mixture can reach is that grey: judge the text on it and on the translucent surfaces over it.</summary>
    [Fact]
    public void LightComplexText_IsReadableOverAnyCover()
    {
        var themes = new[] { "Simple.xaml", "Complex.xaml" };
        var raw = LoadRaw(themes);
        static (byte R, byte G, byte B) Over((int A, byte R, byte G, byte B) top, (byte R, byte G, byte B) under)
        {
            byte Mix(byte f, byte k) => (byte)((f * top.A + k * (255 - top.A)) / 255);
            return (Mix(top.R, under.R), Mix(top.G, under.G), Mix(top.B, under.B));
        }
        for (var v = 0; v < 256; v++)
        {
            var (r, g, b) = CoverColour.LightenForLightBackdrop(((byte)v, (byte)v, (byte)v));
            Assert.True(Math.Min(r, Math.Min(g, b)) >= CoverColour.LightBackdropFloor);
        }
        var floor = (CoverColour.LightBackdropFloor, CoverColour.LightBackdropFloor, CoverColour.LightBackdropFloor);
        var text = Load(themes)["SubtleFg"];
        var panel = Over(raw["SurfaceBrush"], floor);
        foreach (var bg in new[] { floor, panel, Over(raw["HoverBg"], panel), Over(raw["SelectionBg"], panel), Over(raw["FieldBg"], floor) })
            Assert.True(CoverColour.Contrast(text, bg) >= 4.5, $"SubtleFg on {bg}: {CoverColour.Contrast(text, bg):0.00}");
    }

    [Fact]
    public void CoverColourOnDark_IsLightenedUntilReadable()
    {
        (byte, byte, byte) surface = (0x1D, 0x1D, 0x20), onAccent = (0x0F, 0x16, 0x20);
        var lifted = CoverColour.LightenForDark((60, 60, 90), surface, onAccent);
        Assert.True(CoverColour.Contrast(lifted, surface) >= 4.5);
        Assert.True(CoverColour.Contrast(lifted, onAccent) >= 4.5);
    }
}