using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using DiscusDesktop.Core;

namespace DiscusDesktop.App;

// Flipping through the shelf like a crate, the shelves dimming in the evening, and a catalogue that needs no app to read.
public partial class CollectionWindow
{
    // ---- evening ----

    private System.Windows.Threading.DispatcherTimer? _clock;

    private void Evening_Loaded(object sender, RoutedEventArgs e)
    {
        if (_clock is not null)
            return;
        _clock = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMinutes(5) };
        _clock.Tick += (_, _) => DimForEvening();
        IsVisibleChanged += (_, _) => DimForEvening();
        Evening.IsVisibleChanged += (_, _) => DimForEvening();
        _clock.Start();
        DimForEvening();
    }

    private void DimForEvening()
    {
        var hour = DateTime.Now.TimeOfDay.TotalHours;
        // from six it deepens to nine, holds, and lifts between five and seven in the morning
        var dark = hour >= 18 ? Math.Min(1, (hour - 18) / 3) : hour < 5 ? 1 : hour < 7 ? (7 - hour) / 2 : 0;
        if (!App.Settings.EveningShelves || !ThemeManager.Profile.Effects)
            dark = 0;
        Evening.Opacity = dark;
    }

    // ---- the crate ----

    private void Crate_Click(object sender, RoutedEventArgs e)
    {
        var discs = (Shelves.ItemsSource as IEnumerable<Row> ?? []).SelectMany(r => r.Discs).OfType<Disc>().ToList();
        if (discs.Count == 0)
        {
            Status.Text = "Nothing on this shelf to flip through yet.";
            return;
        }

        const double side = 340;
        var bin = new Grid { Width = side + 140, Height = side + 190, Background = Brushes.Transparent };
        var stack = new Canvas();
        bin.Children.Add(stack);
        var said = new TextBlock { Foreground = Paint(0xF1, 0xEA, 0xD8), FontSize = 16, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, TextTrimming = TextTrimming.CharacterEllipsis };
        bin.Children.Add(said);
        var at = 0;

        FrameworkElement Sleeve(Disc disc, int back)
        {
            var art = new Grid { Width = side, Height = side, Background = Paint(0x2A, 0x28, 0x27), ClipToBounds = true };
            art.Children.Add(Words(disc.Name, 22, Paint(0xE4, 0xDF, 0xD4), centred: true, margin: 20));
            art.Children.Add(new CoverImage { Subject = disc.Cover, Pixels = 500, Stretch = Stretch.UniformToFill });
            if (disc.Picture is { } picture)
                art.Children.Add(new AirArt { Url = picture });
            // the ones further back sit in shadow
            art.Children.Add(new Rectangle { Fill = Paint(0, 0, 0, (byte)(back * 34)) });
            var sleeve = new Border { Child = art, BorderBrush = Paint(255, 255, 255, 70), BorderThickness = new Thickness(1), RenderTransformOrigin = new Point(0.5, 1), RenderTransform = new ScaleTransform(1, 1) };
            var narrow = 1 - back * 0.05;
            sleeve.RenderTransform = new ScaleTransform(narrow, narrow);
            Canvas.SetLeft(sleeve, 70);
            Canvas.SetTop(sleeve, 150 - back * 34);
            return sleeve;
        }

        void Draw()
        {
            stack.Children.Clear();
            for (var back = Math.Min(4, discs.Count - 1 - at); back >= 0; back--)
                stack.Children.Add(Sleeve(discs[at + back], back));
            var disc = discs[at];
            said.Text = string.IsNullOrWhiteSpace(disc.Group.Artist) ? disc.Name : $"{disc.Name} \u00B7 {disc.Group.Artist}";
        }

        // forward tips the front sleeve towards you; back stands the last one up again
        void Flip(int by)
        {
            var next = Math.Clamp(at + by, 0, discs.Count - 1);
            if (next == at)
                return;
            Sounds.Play("cloth");
            var forward = next > at;
            if (!forward)
            {
                at = next;
                Draw();
            }
            if (stack.Children[^1] is Border front && Rich && Motion.ShouldAnimate(this))
            {
                var tip = new ScaleTransform(1, forward ? 1 : 0.06);
                front.RenderTransform = tip;
                var fall = new DoubleAnimation(forward ? 1 : 0.06, forward ? 0.06 : 1, TimeSpan.FromMilliseconds(150)) { EasingFunction = new SineEase() };
                if (forward)
                    fall.Completed += (_, _) =>
                    {
                        at = next;
                        Draw();
                    };
                tip.BeginAnimation(ScaleTransform.ScaleYProperty, fall);
            }
            else if (forward)
            {
                at = next;
                Draw();
            }
        }

        var sheet = new Grid { Background = Paint(12, 11, 11, 244), Focusable = true };
        var inner = new DockPanel { Margin = new Thickness(20) };
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        void Offer(string text, Action act)
        {
            var button = new Button { Content = text, Margin = new Thickness(0, 0, 8, 0) };
            button.SetResourceReference(StyleProperty, "Btn");
            button.Click += (_, _) => act();
            row.Children.Add(button);
        }
        void Shut() => RootGrid.Children.Remove(sheet);
        void Take()
        {
            var disc = discs[at];
            Shut();
            OpenCase(disc, null);
        }
        Offer("\u2039 Back one", () => Flip(-1));
        Offer("Next \u203A", () => Flip(1));
        Offer("Take it out", Take);
        Offer("Close the crate", Shut);
        DockPanel.SetDock(row, Dock.Bottom);
        inner.Children.Add(row);
        inner.Children.Add(new Viewbox { Child = bin, Stretch = Stretch.Uniform, Margin = new Thickness(0, 0, 0, 12) });
        sheet.Children.Add(inner);
        Grid.SetRowSpan(sheet, 10);
        Grid.SetColumnSpan(sheet, 10);
        Panel.SetZIndex(sheet, 50);
        bin.MouseLeftButtonDown += (_, _) => Take();
        bin.Cursor = Cursors.Hand;
        sheet.MouseWheel += (_, e) =>
        {
            Flip(e.Delta < 0 ? 1 : -1);
            e.Handled = true;
        };
        sheet.PreviewKeyDown += (_, e) =>
        {
            if (e.Key is Key.Down or Key.Right)
                Flip(1);
            else if (e.Key is Key.Up or Key.Left)
                Flip(-1);
            else if (e.Key == Key.Escape)
                Shut();
            else
                return;
            e.Handled = true;
        };
        Draw();
        RootGrid.Children.Add(sheet);
        sheet.Focus();
    }

    // ---- the catalogue ----

    private sealed record Catalogued(string Shelf, string Name, string By, string About, string? Path, BitmapSource? Cover);

    /// <summary>A folder with one web page and its pictures: every disc and title, readable by anyone with a browser.</summary>
    private async void SaveCatalogue()
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "Choose where to put the catalogue" };
        if (dialog.ShowDialog() != true)
            return;
        Status.Text = "Writing the catalogue...";
        try
        {
            _main.Discs.Read();
            _main.Titles.Read();
            var details = _main.DiscDetails.Lookup();
            var things = new List<Catalogued>();
            var albums = _albums.DistinctBy(g => OwnedDisc.KeyOf(g.Artist, g.Name)).ToDictionary(g => OwnedDisc.KeyOf(g.Artist, g.Name));
            foreach (var d in _main.Discs.All())
            {
                var detail = details(d.Format, d.Artist, d.Album);
                var path = _main.Photos.PathOf(detail?.Photo) ?? _main.FoundPicture(d);
                var cover = path is null && albums.GetValueOrDefault(d.Key)?.Cover is { } art ? await CoverCache.LargeAsync(art, 500) as BitmapSource : null;
                things.Add(new(d.Format switch { "cd" => "CDs", "tape" => "Tapes", _ => "Records" }, d.Album, d.Artist,
                    Joined(d.Year?.ToString(CultureInfo.InvariantCulture), detail?.Place, detail?.MatrixRunout is { Length: > 0 } m ? $"Runout {m}" : null, d.Barcode), path, cover));
            }
            foreach (var t in _main.Titles.All())
                things.Add(new(t.Kind == OwnedTitle.Item ? t.Format : ShelfKind.Of(t.Kind).Shelf, t.Title, t.By ?? "",
                    Joined(t.Kind == OwnedTitle.Item ? null : t.FormatName, t.Year?.ToString(CultureInfo.InvariantCulture), t.Edition, t.Condition, t.Place, t.Note, t.Barcode),
                    _main.Photos.PathOf(t.Photo), null));

            var folder = System.IO.Path.Combine(dialog.FolderName, $"Catalogue {DateTime.Today:yyyy-MM-dd}");
            await Task.Run(() => WriteCatalogue(folder, things));
            Status.Text = $"Saved {things.Count} things to {folder}. Open index.html to read it.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            Status.Text = $"Could not write the catalogue: {ex.Message}";
        }
    }

    private static string Joined(params string?[] parts) => string.Join(" \u00B7 ", parts.Where(p => !string.IsNullOrWhiteSpace(p)));

    private static void WriteCatalogue(string folder, IReadOnlyList<Catalogued> things)
    {
        Directory.CreateDirectory(System.IO.Path.Combine(folder, "pictures"));
        var page = new StringBuilder("""
            <!doctype html>
            <html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width"><title>Catalogue</title>
            <style>
            body{font:14px "Segoe UI",sans-serif;margin:28px;color:#1e1b16;background:#f6f0e0}
            h1{font-size:24px;margin:0 0 4px}h2{font-size:17px;margin:32px 0 10px;border-bottom:2px solid #1e1b16}
            ul{list-style:none;padding:0;display:grid;grid-template-columns:repeat(auto-fill,minmax(180px,1fr));gap:18px}
            img,.bare{width:100%;aspect-ratio:1;object-fit:contain;background:#e4dcc8;display:block}
            strong{display:block;margin-top:6px}small{color:#6b6252;display:block}li{break-inside:avoid}
            </style></head><body>
            <h1>Catalogue</h1>

            """);
        page.Append($"<p>{things.Count} things, listed {E(DateTime.Today.ToString("D", CultureInfo.CurrentCulture))}.</p>\n");
        var number = 0;
        foreach (var shelf in things.GroupBy(t => t.Shelf, StringComparer.CurrentCultureIgnoreCase).OrderBy(g => g.Key, StringComparer.CurrentCultureIgnoreCase))
        {
            page.Append($"<h2>{E(shelf.Key)} ({shelf.Count()})</h2>\n<ul>\n");
            foreach (var t in shelf.OrderBy(t => t.By, StringComparer.CurrentCultureIgnoreCase).ThenBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase))
            {
                number++;
                string? picture = null;
                if (t.Path is not null && File.Exists(t.Path))
                {
                    var extension = System.IO.Path.GetExtension(t.Path) is { Length: > 0 } e ? e : ".jpg";
                    picture = $"pictures/{number}{extension}";
                    File.Copy(t.Path, System.IO.Path.Combine(folder, picture), overwrite: true);
                }
                else if (t.Cover is not null)
                {
                    picture = $"pictures/{number}.jpg";
                    var encoder = new JpegBitmapEncoder { QualityLevel = 88 };
                    encoder.Frames.Add(BitmapFrame.Create(t.Cover));
                    using var file = File.Create(System.IO.Path.Combine(folder, picture));
                    encoder.Save(file);
                }
                page.Append(picture is null ? "<li><div class=\"bare\"></div>" : $"<li><img src=\"{E(picture)}\" alt=\"\" loading=\"lazy\">");
                page.Append($"<strong>{E(t.Name)}</strong><small>{E(t.By)}</small><small>{E(t.About)}</small></li>\n");
            }
            page.Append("</ul>\n");
        }
        page.Append("</body></html>\n");
        File.WriteAllText(System.IO.Path.Combine(folder, "index.html"), page.ToString(), Encoding.UTF8);
    }

    private static string E(string? text) => WebUtility.HtmlEncode(text ?? "");
}
