using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DiscusDesktop.App;

/// <summary>Pictures to keep, print or share: the wall poster, the tour poster and the receipt. Their colours are their own,
/// whatever the theme.</summary>
internal static class Posters
{
    /// <summary>Every cover, as near a square as they make.</summary>
    public static FrameworkElement Wall(IReadOnlyList<(ImageSource? Cover, string Name)> discs)
    {
        const double tile = 180, gap = 10;
        var columns = (int)Math.Ceiling(Math.Sqrt(discs.Count));
        var panel = new WrapPanel { Width = columns * (tile + gap) };
        foreach (var (cover, name) in discs)
        {
            FrameworkElement face = cover is not null
                ? new Image { Source = cover, Stretch = Stretch.UniformToFill }
                : Words(name, 14, Brushes.White, TextAlignment.Center);
            face.VerticalAlignment = VerticalAlignment.Center;
            panel.Children.Add(new Border
            {
                Width = tile, Height = tile, Margin = new Thickness(gap / 2), ClipToBounds = true,
                Background = new SolidColorBrush(Color.FromRgb(0x2B, 0x29, 0x2E)), Child = face,
            });
        }
        return new Border { Background = new SolidColorBrush(Color.FromRgb(0x12, 0x11, 0x14)), Padding = new Thickness(40), Child = panel };
    }

    /// <summary>The year as a festival bill: the most played artist largest.</summary>
    public static FrameworkElement Tour(int year, IReadOnlyList<string> artists, string under)
    {
        var ink = new SolidColorBrush(Color.FromRgb(0x2B, 0x1B, 0x12));
        var red = new SolidColorBrush(Color.FromRgb(0xB3, 0x36, 0x1F));
        var bill = new StackPanel { Width = 640 };
        bill.Children.Add(Words($"THE {year} TOUR", 24, ink, TextAlignment.Center, bold: true));
        bill.Children.Add(new Border { Height = 4, Background = ink, Margin = new Thickness(0, 14, 0, 22) });
        if (artists.Count > 0)
            bill.Children.Add(Words(artists[0].ToUpper(CultureInfo.CurrentCulture), 64, red, TextAlignment.Center, bold: true));
        foreach (var (size, from, take) in new[] { (34.0, 1, 2), (24.0, 3, 3), (18.0, 6, 20) })
        {
            var names = artists.Skip(from).Take(take).ToList();
            if (names.Count > 0)
                bill.Children.Add(Words(string.Join("  \u2605  ", names).ToUpper(CultureInfo.CurrentCulture), size, ink, TextAlignment.Center, bold: true, top: 20));
        }
        bill.Children.Add(new Border { Height = 4, Background = ink, Margin = new Thickness(0, 28, 0, 14) });
        bill.Children.Add(Words(under, 16, ink, TextAlignment.Center));
        return new Border { Background = new SolidColorBrush(Color.FromRgb(0xF1, 0xE4, 0xC6)), Padding = new Thickness(48), Child = bill };
    }

    /// <summary>What was played, as a till prints it.</summary>
    public static FrameworkElement Receipt(string days, IReadOnlyList<(string Name, int Plays)> songs, int plays, TimeSpan time)
    {
        var slip = new StackPanel { Width = 360, Resources = { } };
        void Line(string left, string right = "", double top = 2, bool bold = false)
        {
            var row = new DockPanel { Margin = new Thickness(0, top, 0, 0) };
            if (right.Length > 0)
            {
                var amount = Mono(right, bold);
                DockPanel.SetDock(amount, Dock.Right);
                row.Children.Add(amount);
            }
            row.Children.Add(Mono(left, bold));
            slip.Children.Add(row);
        }
        void Rule() => Line(new string('-', 44), top: 8);

        Line("DISC RECORDS", bold: true);
        Line(days);
        Rule();
        Line("SONG", "PLAYS", bold: true);
        for (var i = 0; i < songs.Count; i++)
            Line($"{i + 1,2} {songs[i].Name}", $"  {songs[i].Plays}");
        Rule();
        Line("ALL PLAYS", plays.ToString(CultureInfo.CurrentCulture), bold: true);
        Line("TIME", $"{(int)time.TotalHours} h {time.Minutes:00} min", bold: true);
        Rule();
        Line("THANK YOU FOR LISTENING", top: 8);
        return new Border { Background = new SolidColorBrush(Color.FromRgb(0xFB, 0xFA, 0xF6)), Padding = new Thickness(28, 34, 28, 40), Child = slip };
    }

    private static TextBlock Mono(string text, bool bold) => new()
    {
        Text = text, FontFamily = new FontFamily("Consolas"), FontSize = 14, Foreground = Brushes.Black,
        FontWeight = bold ? FontWeights.Bold : FontWeights.Normal, TextTrimming = TextTrimming.CharacterEllipsis,
    };

    private static TextBlock Words(string text, double size, Brush ink, TextAlignment align, bool bold = false, double top = 0) => new()
    {
        Text = text, FontSize = size, Foreground = ink, TextAlignment = align, TextWrapping = TextWrapping.Wrap,
        FontFamily = new FontFamily("Segoe UI"), FontWeight = bold ? FontWeights.Black : FontWeights.Normal, Margin = new Thickness(0, top, 0, 0),
    };

    /// <summary>A picture of an element that is not on screen, no wider or taller than <paramref name="most"/> pixels.</summary>
    public static PngBitmapEncoder Png(FrameworkElement element, double scale = 2, double most = 6000)
    {
        element.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        element.Arrange(new Rect(element.DesiredSize));
        element.UpdateLayout();
        var size = element.DesiredSize;
        scale = Math.Min(scale, most / Math.Max(size.Width, size.Height));
        var bitmap = new RenderTargetBitmap((int)(size.Width * scale), (int)(size.Height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bitmap.Render(element);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bitmap));
        return png;
    }

    /// <summary>Asks where and writes it there; says so when it could not.</summary>
    public static void Save(Window owner, FrameworkElement element, string name, double scale = 2)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog { Title = "Save as a picture", Filter = "PNG picture|*.png", FileName = name + ".png" };
        if (dialog.ShowDialog(owner) != true)
            return;
        try
        {
            using var file = File.Create(dialog.FileName);
            Png(element, scale).Save(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(owner, $"The picture could not be saved: {ex.Message}", owner.Title);
        }
    }
}