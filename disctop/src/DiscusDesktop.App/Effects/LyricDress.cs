using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DiscusDesktop.Core;

namespace DiscusDesktop.App;

/// <summary>Brings a <see cref="LyricLook"/> to a lyric list: the text styles of both modes read these resources.</summary>
internal static class LyricDress
{
    public static void Apply(ListBox list, LyricLook look)
    {
        list.Resources["LyricSize"] = look.FontSize;
        list.Resources["LyricAlignment"] = look.Align switch
        {
            LyricAlign.Centre => TextAlignment.Center,
            LyricAlign.Right => TextAlignment.Right,
            _ => TextAlignment.Left,
        };
        if (look.Steady)
            list.Resources["LyricPadding"] = new Thickness(0, 0, 4, 0); // a display is small: goes with LyricDisplayItem
        else
            list.Resources.Remove("LyricPadding");
        list.Resources["LyricLit"] = Frozen(look.Lit);
        list.Resources["LyricQuiet"] = Frozen(look.Quiet);
        if (look.Font == LyricFont.Player)
            list.ClearValue(Control.FontFamilyProperty);
        else
            list.FontFamily = new FontFamily(look.Font switch
            {
                LyricFont.Serif => "Georgia, Cambria",
                LyricFont.Typewriter => "Consolas, Courier New",
                _ => "Segoe UI",
            });
    }

    /// <summary>The ordinary player as a place for lyrics. <paramref name="around"/> is outside the list, where the mode's own text size is still seen.</summary>
    public static LyricHost Host(FrameworkElement around)
    {
        var simple = !ThemeManager.Profile.Effects;
        static int Colour(string key, int otherwise, object? found = null) =>
            (found ?? Application.Current.TryFindResource(key)) is SolidColorBrush { Color: var c } ? c.R << 16 | c.G << 8 | c.B : otherwise;
        var size = around.TryFindResource("LyricSize") as double? ?? 22;
        if (around.TryFindResource("LyricDisplay") is true) // on the display of a machine: its colours, not the mode's
        {
            const int dark = 0x101010;
            var bright = Colour("TextFg", 0xFFFFFF, around.TryFindResource("TextFg"));
            return new LyricHost(bright, Colour("SubtleFg", LyricLook.Mix(bright, dark, 0.4), around.TryFindResource("SubtleFg")), dark, null, size, LyricAlign.Left, true);
        }
        var (text, accent, background) = (Colour("TextFg", 0xFFFFFF), Colour("AccentBrush", 0xFFFFFF), ThemeManager.Dark ? 0x14141A : 0xF6F6F8);
        // Simple highlights the active line in bold primary text; Complex uses the cover/accent halo.
        return new LyricHost(text, LyricLook.Mix(text, background, 0.4), background, accent,
            size, simple ? LyricAlign.Centre : LyricAlign.Left);
    }

    public static Color Rgb(int c) => Color.FromRgb((byte)(c >> 16), (byte)(c >> 8), (byte)c);

    private static SolidColorBrush Frozen(int c)
    {
        var brush = new SolidColorBrush(Rgb(c));
        brush.Freeze();
        return brush;
    }
}
