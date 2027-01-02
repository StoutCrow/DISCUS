using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Shapes;
using DiscusDesktop.Core;

namespace DiscusDesktop.App;

// The case view's 3D object: records, CDs, tapes, films and games, printed with what is known about each.
public partial class CollectionWindow
{
    private bool _objectPreferred = true, _hasObject;

    private bool ObjectShown => _hasObject && _objectPreferred;

    private static bool Rich => ThemeManager.Profile.Effects;

    // ---- which view ----

    private void ShowCaseView()
    {
        var shown = ObjectShown;
        CaseObjectHost.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
        CaseFlat.Visibility = shown ? Visibility.Collapsed : Visibility.Visible;
        CaseViewToggle.Visibility = _hasObject ? Visibility.Visible : Visibility.Collapsed;
        CaseViewToggle.Content = shown ? "Text view" : "3D view";
    }

    private void CaseViewToggle_Click(object sender, RoutedEventArgs e)
    {
        StopCaseShowcaseSpin();
        _objectPreferred = !_objectPreferred;
        ShowCaseView();
        CaseObjectView.View(_caseFace, atOnce: true);
    }

    private void CaseObject_Opened(bool open)
    {
        _caseFace = open ? "Inside" : "Front";
        SetCaseTabChecked(_caseFace);
        ShowFaceImmediate(_caseFace);
    }

    private void HoldObject(CaseObject? item)
    {
        if (!Rich)
            item = null;
        _hasObject = item is not null;
        _held = item;
        CasePress.Children.Clear();
        ShowHands();
        if (item is not null)
        {
            // the faces are laid out out of sight, so that covers load and text stays live while the object shows them
            foreach (var face in new[] { item.Front, item.Back, item.Lid, item.Tray, item.Spine, item.Medium, item.MediumBack })
                if (face is not null)
                    CasePress.Children.Add(face);
            CaseObjectView.Show(item);
        }
        ShowCaseView();
    }

    // ---- by hand ----

    private CaseObject? _held;

    private void ShowHands()
    {
        CaseHands.Children.Clear();
        foreach (var sheet in CaseContent.Children.OfType<Grid>().Where(g => g != CaseObjectHost && g != CaseFlat).ToList())
            CaseContent.Children.Remove(sheet);
        if (_held is not { } item)
            return;
        void Offer(string text, Action act)
        {
            var button = new Button { Content = text, Margin = new Thickness(0, 0, 6, 0) };
            button.SetResourceReference(StyleProperty, "Btn");
            button.Click += (_, _) =>
            {
                StopCaseShowcaseSpin();
                act();
            };
            CaseHands.Children.Add(button);
        }
        Offer("Booklet", ShowBooklet);
        if (item.Holds == Held.Record)
            Offer("Flip the record", FlipRecord);
        if (item.Holds == Held.Tape && _caseDisc is not null)
            Offer("Rewind with a pencil", RewindTape);
        if (item.Holds is Held.Record or Held.Disc)
            Offer(item.Holds == Held.Record ? "Clean the record" : "Wipe the disc", WipeDisc);
    }

    private void OpenInside()
    {
        CaseObjectView.View("Inside");
        CaseObject_Opened(true);
    }

    private void FlipRecord()
    {
        if (!CaseObjectView.IsOpen)
            OpenInside();
        CaseObjectView.SideB = !CaseObjectView.SideB;
        Sounds.Play("crackle");
        var side = CaseObjectView.SideB ? "B" : "A";
        CaseStatusText.Text = $"Side {side} is up. Drag the record to the player to play it.";
    }

    // the sleeve notes, the track list and any scanned pages, as a booklet to leaf through
    private void ShowBooklet()
    {
        if (_held is not { } item)
            return;
        var name = _caseDisc?.Name ?? _caseTitleItem?.Name ?? "";
        var pages = new List<FrameworkElement>
        {
            new Rectangle { Width = 900, Height = 1000, Fill = new VisualBrush(item.Front) { Stretch = Stretch.Uniform } },
        };
        pages.Add(PrintPage(name, CaseLinerText.Text));
        if (CaseTracklist.ItemsSource is IEnumerable<TrackRow> rows)
            foreach (var part in rows.Select(r => r.Duration.Length > 0 ? $"{r.Title}   {r.Duration}" : r.Title).Chunk(18))
                pages.Add(PrintPage("What is on it", string.Join("\n", part)));
        foreach (var scan in CaseScans())
            pages.Add(new Image { Source = scan, Width = 900, Height = 1000, Stretch = Stretch.Uniform });
        pages.Add(PrintPage("This copy", $"{CaseFrontMeta.Text}\n{CaseFrontOwned.Text}"));
        HandsOn.Booklet(CaseContent, pages);
    }

    private static FrameworkElement PrintPage(string heading, string text)
    {
        var words = new StackPanel { Width = 800 };
        words.Children.Add(Words(heading, 46, Ink, bold: true));
        words.Children.Add(new Rectangle { Height = 3, Fill = Ink, Margin = new Thickness(0, 14, 0, 22) });
        words.Children.Add(Words(text, 32, Ink));
        return new Grid
        {
            Width = 900, Height = 1000, Background = Paint(0xF6, 0xF0, 0xE0),
            Children =
            {
                new Viewbox { Child = words, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(50) },
                new Rectangle { Fill = Grain() },
            },
        };
    }

    private IEnumerable<ImageSource> CaseScans()
    {
        foreach (var path in _caseDisc is null ? [] : _caseBookletPages)
            if (_main.MiniArtSource(path) is { } picture)
                yield return picture;
    }

    private void RewindTape()
    {
        if (_caseDisc is not { } disc)
            return;
        HandsOn.Rewind(CaseContent, disc.Name, disc.Group.Artist, () =>
        {
            CaseStatusText.Text = "Rewound. Playing from the start.";
            _ = PlayDiscFromShelfAsync(disc);
        });
    }

    private void WipeDisc()
    {
        if (_held is not { } item)
            return;
        HandsOn.Wipe(CaseContent, item.Medium, item.Holds == Held.Record, _caseDisc?.Dusty == true, () => CaseStatusText.Text = "Wiped clean.");
    }

    private void CaseObject_TakenOut()
    {
        if (_held is not { Holds: Held.Record or Held.Disc } item || _caseDisc is not { } disc)
            return;
        var sideB = CaseObjectView.SideB;
        StopCaseShowcaseSpin();
        HandsOn.Carry(CaseObjectView, item.Medium, round: true, () =>
        {
            CloseCase();
            _ = sideB ? PlaySideBAsync(disc) : PlayDiscFromShelfAsync(disc);
        });
    }

    // the second half of the songs, by time where the times are known
    private async Task PlaySideBAsync(Disc disc)
    {
        try
        {
            var result = await _service.GroupTracksAsync(disc.Group);
            if (_closed || result.Tracks.Count == 0)
                return;
            var half = result.Tracks.Sum(t => t.Duration.TotalSeconds) / 2;
            var from = 0;
            for (var played = 0.0; from < result.Tracks.Count - 1 && played < half; from++)
                played += result.Tracks[from].Duration.TotalSeconds;
            if (half <= 0)
                from = (result.Tracks.Count + 1) / 2;
            await _main.PlayDiscAsync(result.Tracks.Skip(Math.Min(from, result.Tracks.Count - 1)).ToList(), disc.Look);
        }
        catch (Exception ex)
        {
            Status.Text = $"Could not play {disc.Name}: {ex.Message}";
        }
    }

    // ---- music ----

    private void BuildDiscObject(Disc disc, bool burned)
    {
        var format = disc.Look switch { AnalogLook.Cd => burned ? "CD-R" : "Compact disc", AnalogLook.Cassette => "Cassette", _ => "Long play \u00B7 33\u2153" };
        FrameworkElement Art(double width, double height)
        {
            var art = new Grid { Width = width, Height = height, Background = Paint(0x2A, 0x28, 0x27), ClipToBounds = true };
            art.Children.Add(Words(disc.Name, 44, Paint(0xE4, 0xDF, 0xD4), centred: true, margin: 40));
            if (!burned)
            {
                art.Children.Add(new CoverImage { Subject = disc.Cover, Pixels = 700, Stretch = Stretch.UniformToFill });
                if (disc.Picture is { } picture)
                    art.Children.Add(new AirArt { Url = picture });
            }
            return art;
        }

        var (w, h, d) = disc.Look switch { AnalogLook.Cd => (1.42, 1.25, 0.10), AnalogLook.Cassette => (1.09, 0.70, 0.17), _ => (3.14, 3.14, 0.07) };
        var shell = disc.Look switch { AnalogLook.Cd => Color.FromRgb(190, 200, 210), AnalogLook.Cassette => Color.FromRgb(120, 128, 138), _ => Color.FromRgb(226, 219, 203) };
        var holds = disc.Look switch { AnalogLook.Cassette => Held.Tape, AnalogLook.Cd => Held.Disc, _ => Held.Record };
        var px = 900 / Math.Max(w, h);

        FrameworkElement front;
        if (disc.Look == AnalogLook.Cassette)
        {
            // a J-card: the square cover beside the name
            var card = new DockPanel { Width = w * px, Height = h * px, Background = Paint(0xF1, 0xEA, 0xD8) };
            var square = Art(h * px, h * px);
            DockPanel.SetDock(square, Dock.Left);
            card.Children.Add(square);
            var named = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(26) };
            named.Children.Add(Words(disc.Name, 46, Ink, bold: true));
            named.Children.Add(Words(disc.Group.Artist ?? "", 32, Ink, margin: 8));
            named.Children.Add(Words(format, 22, Paint(0xA3, 0x33, 0x2A), margin: 20));
            card.Children.Add(named);
            front = card;
        }
        else
            front = Art(w * px, h * px);

        var medium = holds == Held.Tape ? Shell(disc.Name, disc.Group.Artist, w * px, h * px) : Pressed(Art(900, 900), disc.Name, disc.Group.Artist, format, holds == Held.Record, burned);
        front = Aged(front, w * px, h * px, ring: holds == Held.Record);
        FrameworkElement? other = null;
        if (holds == Held.Record)
        {
            var label = Pressed(Art(900, 900), disc.Name, disc.Group.Artist, "Side B", record: true, burned: false);
            label.RenderTransformOrigin = new Point(0.5, 0.5);
            label.RenderTransform = new ScaleTransform(-1, 1);
            other = new Grid { Width = 900, Height = 900, Children = { label } };
        }
        HoldObject(new CaseObject(w, h, d, shell, holds, front, BackSleeve(w * px, h * px, disc.Name, disc.Group.Artist, format),
            NotesPage(w * px, h * px, disc.Name), TrayPage(w * px, h * px, holds), SpineStrip(d * px, h * px, disc.Spine), medium) { MediumBack = other });
    }

    // ---- films and games ----

    private void BuildTitleObject(TitleItem item)
    {
        var owned = item.Owned;
        var game = owned?.Kind == OwnedTitle.Game || item.Steam is not null;
        if (!game && owned?.Kind != OwnedTitle.Movie)
        {
            HoldObject(null);
            return;
        }
        var said = $"{item.Format} {owned?.Platform}";
        bool Says(string word) => said.Contains(word, StringComparison.OrdinalIgnoreCase);
        var card = game && (Says("Switch") || Says("cartridge") || Says("Game Boy") || Says("DS"));
        var (shell, band, banner) =
            Says("Switch") ? (Color.FromRgb(200, 30, 40), Color.FromRgb(228, 0, 18), "NINTENDO SWITCH")
            : Says("PS") || Says("PlayStation") ? (Color.FromRgb(28, 62, 130), Color.FromRgb(0, 55, 145), item.Format.ToUpperInvariant())
            : Says("Xbox") ? (Color.FromRgb(30, 110, 40), Color.FromRgb(16, 124, 16), "XBOX")
            : Says("4K") || Says("UHD") ? (Color.FromRgb(20, 20, 22), Color.FromRgb(12, 12, 14), "4K ULTRA HD")
            : Says("Blu") ? (Color.FromRgb(36, 96, 170), Color.FromRgb(0, 92, 170), "BLU-RAY DISC")
            : Says("DVD") ? (Color.FromRgb(26, 26, 28), Color.FromRgb(40, 40, 44), "DVD VIDEO")
            : (Color.FromRgb(34, 34, 38), Color.FromRgb(70, 70, 76), item.Format.ToUpperInvariant());
        if (game && owned?.Platform is { Length: > 0 } console && !Says("Switch"))
            banner = console.ToUpperInvariant();
        var (w, h, d) = card ? (1.05, 1.70, 0.11) : (1.35, 1.90, 0.15);
        var px = 900 / h;

        FrameworkElement Art(double width, double height)
        {
            var art = new Grid { Width = width, Height = height, Background = Paint(0x26, 0x27, 0x2C), ClipToBounds = true };
            art.Children.Add(Words(item.Name, 46, Paint(0xE4, 0xDF, 0xD4), centred: true, margin: 40));
            if (item.Picture is { Length: > 0 } picture)
                art.Children.Add(new AirArt { Url = picture });
            return art;
        }

        // the paper wrap sits under clear plastic that shows round its edges
        var front = new DockPanel { Width = w * px, Height = h * px, Background = new SolidColorBrush(shell) };
        var strip = new Border { Height = 64, Background = new SolidColorBrush(band), Child = Words(banner, 30, Brushes.White, centred: true, bold: true) };
        DockPanel.SetDock(strip, Dock.Top);
        strip.Margin = new Thickness(22, 10, 10, 0);
        front.Children.Add(strip);
        var sleeve = Art(w * px - 32, h * px - 84);
        sleeve.Margin = new Thickness(22, 0, 10, 10);
        front.Children.Add(sleeve);

        FrameworkElement medium;
        if (card)
        {
            var label = new DockPanel { Width = 300, Height = 380, Background = Paint(0x3A, 0x3A, 0x40) };
            var name = new Border { Height = 90, Background = new SolidColorBrush(band), Child = Words(item.Name, 30, Brushes.White, centred: true, bold: true, margin: 10) };
            DockPanel.SetDock(name, Dock.Bottom);
            label.Children.Add(name);
            label.Children.Add(Art(260, 260));
            medium = label;
        }
        else
            medium = Pressed(Art(900, 900), item.Name, item.By, banner, record: false, burned: false);

        HoldObject(new CaseObject(w, h, d, shell, card ? Held.Card : Held.Disc, front, BackSleeve(w * px, h * px, item.Name, item.By, item.Format),
            NotesPage(w * px, h * px, item.Name), TrayPage(w * px, h * px, card ? Held.Card : Held.Disc), SpineStrip(d * px, h * px, $"{item.Name}   {banner}"), medium));
    }

    // ---- the faces ----

    private static ImageBrush? _grain;

    // speckled paper, made once
    private static ImageBrush Grain()
    {
        if (_grain is not null)
            return _grain;
        const int side = 128;
        var pixels = new byte[side * side * 4];
        var random = new Random(11);
        for (var i = 0; i < pixels.Length; i += 4)
        {
            var light = random.Next(2) == 0;
            pixels[i] = pixels[i + 1] = pixels[i + 2] = (byte)(light ? 255 : 0);
            pixels[i + 3] = (byte)random.Next(light ? 22 : 30);
        }
        var bitmap = System.Windows.Media.Imaging.BitmapSource.Create(side, side, 96, 96, PixelFormats.Bgra32, null, pixels, side * 4);
        bitmap.Freeze();
        _grain = new ImageBrush(bitmap) { TileMode = TileMode.Tile, ViewportUnits = BrushMappingMode.Absolute, Viewport = new Rect(0, 0, side, side) };
        _grain.Freeze();
        return _grain;
    }

    private static Grid Aged(FrameworkElement print, double width, double height, bool ring)
    {
        var aged = new Grid { Width = width, Height = height, ClipToBounds = true };
        aged.Children.Add(print);
        aged.Children.Add(new Rectangle { Fill = Grain() });
        aged.Children.Add(new Rectangle
        {
            Fill = new RadialGradientBrush(
            [
                new GradientStop(Color.FromArgb(0, 0, 0, 0), 0.72), new GradientStop(Color.FromArgb(46, 30, 20, 8), 1),
            ]) { RadiusX = 0.72, RadiusY = 0.72 },
        });
        aged.Children.Add(new Rectangle { Stroke = Paint(255, 250, 238, 70), StrokeThickness = 3, Margin = new Thickness(2) });
        if (ring) // where the record has pressed through
        {
            var size = Math.Min(width, height);
            aged.Children.Add(new Ellipse { Width = size * 0.93, Height = size * 0.93, Stroke = Paint(255, 248, 235, 34), StrokeThickness = 9 });
            aged.Children.Add(new Ellipse { Width = size * 0.9, Height = size * 0.9, Stroke = Paint(0, 0, 0, 26), StrokeThickness = 4 });
        }
        return aged;
    }

    private static SolidColorBrush Paint(byte r, byte g, byte b, byte a = 255) => new(Color.FromArgb(a, r, g, b));

    private static readonly SolidColorBrush Ink = Paint(0x1E, 0x1B, 0x16);

    private static TextBlock Words(string text, double size, Brush ink, bool centred = false, bool bold = false, double margin = 0) => new()
    {
        Text = text, FontSize = size, Foreground = ink, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(margin),
        FontWeight = bold ? FontWeights.Bold : FontWeights.Normal,
        TextAlignment = centred ? TextAlignment.Center : TextAlignment.Left,
        VerticalAlignment = centred ? VerticalAlignment.Center : VerticalAlignment.Top,
    };

    // follows a text already on the card, so what arrives late (a track list) is printed when it does
    private static TextBlock Follow(DependencyObject source, string path, double size, Brush ink, IValueConverter? by = null)
    {
        var text = Words("", size, ink);
        text.SetBinding(TextBlock.TextProperty, new Binding(path) { Source = source, Converter = by });
        return text;
    }

    private sealed class Listed : IValueConverter
    {
        public object Convert(object? value, Type type, object? parameter, CultureInfo culture) =>
            value is IEnumerable<TrackRow> rows
                ? string.Join("\n", rows.Select(r => r.Duration.Length > 0 ? $"{r.Title}   {r.Duration}" : r.Title))
                : "";

        public object ConvertBack(object? value, Type type, object? parameter, CultureInfo culture) => Binding.DoNothing;
    }

    // the back of the case: what is on it, what is known about this copy, and a barcode
    private FrameworkElement BackSleeve(double width, double height, string name, string? by, string format)
    {
        var s = height / 900;
        var page = new Grid { Width = 900 * width / height, Height = 900, Background = Paint(0xEE, 0xE8, 0xDA) };
        var body = new DockPanel { Margin = new Thickness(46) };
        var head = new StackPanel();
        head.Children.Add(Words(name, 46, Ink, bold: true));
        head.Children.Add(Words(by ?? "", 30, Ink));
        head.Children.Add(new Rectangle { Height = 3, Fill = Ink, Margin = new Thickness(0, 16, 0, 16) });
        DockPanel.SetDock(head, Dock.Top);
        body.Children.Add(head);

        var foot = new DockPanel();
        var bars = new Canvas { Width = 190, Height = 80, VerticalAlignment = VerticalAlignment.Bottom, Background = Brushes.White };
        var seed = new Random(name.GetHashCode());
        for (var x = 8.0; x < 180;)
        {
            var bar = seed.Next(2, 6);
            var line = new Rectangle { Width = bar, Height = 66, Fill = Brushes.Black };
            Canvas.SetLeft(line, x);
            Canvas.SetTop(line, 7);
            bars.Children.Add(line);
            x += bar + seed.Next(2, 5);
        }
        DockPanel.SetDock(bars, Dock.Right);
        foot.Children.Add(bars);
        var about = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 20, 0) };
        about.Children.Add(Follow(CaseFrontMeta, "Text", 22, Ink));
        about.Children.Add(Follow(CaseFrontOwned, "Text", 22, Paint(0x6B, 0x62, 0x52)));
        about.Children.Add(Words(format, 22, Paint(0x6B, 0x62, 0x52)));
        foot.Children.Add(about);
        DockPanel.SetDock(foot, Dock.Bottom);
        body.Children.Add(foot);

        // a long list is shrunk to fit rather than cut off
        var list = Follow(CaseTracklist, "ItemsSource", 30, Ink, new Listed());
        list.TextWrapping = TextWrapping.NoWrap;
        body.Children.Add(new Viewbox { Child = list, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 0, 0, 20) });
        page.Children.Add(body);
        page.Children.Add(new Rectangle { Fill = Grain() });
        return new Viewbox { Width = width, Height = height, Stretch = Stretch.Fill, Child = page, UseLayoutRounding = s > 0 };
    }

    // inside the lid: the booklet, its notes or whichever scanned page is turned to
    private FrameworkElement NotesPage(double width, double height, string name)
    {
        var page = new Grid { Width = width, Height = height, Background = Paint(0xF6, 0xF0, 0xE0) };
        var words = new StackPanel();
        words.Children.Add(Words(name, 40, Ink, bold: true));
        words.Children.Add(new Rectangle { Height = 2, Fill = Ink, Margin = new Thickness(0, 14, 0, 18) });
        words.Children.Add(Follow(CaseLinerText, "Text", 28, Ink));
        page.Children.Add(new Viewbox { Child = new Border { Width = width - 90, Child = words }, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(45) });
        // the crease where the booklet folds, its two staples, and the paper
        page.Children.Add(new Rectangle { Width = 46, HorizontalAlignment = HorizontalAlignment.Right, Fill = new LinearGradientBrush(Color.FromArgb(0, 0, 0, 0), Color.FromArgb(44, 0, 0, 0), 0) });
        foreach (var at in new[] { 0.27, 0.68 })
            page.Children.Add(new Rectangle { Width = 5, Height = 34, Fill = Paint(0x9A, 0x9C, 0xA2), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, height * at, 6, 0) });
        page.Children.Add(new Rectangle { Fill = Grain() });
        var scan = new Image { Stretch = Stretch.Uniform };
        scan.SetBinding(Image.SourceProperty, new Binding("Source") { Source = CaseBookletScanImage });
        page.Children.Add(scan);
        return page;
    }

    // what the disc or tape sits in
    private static FrameworkElement TrayPage(double width, double height, Held holds)
    {
        var tray = new Grid { Width = width, Height = height, Background = holds == Held.Record ? Paint(0xE2, 0xDB, 0xCB) : Paint(0x1B, 0x1C, 0x20) };
        var size = Math.Min(width, height);
        if (holds == Held.Disc)
        {
            tray.Children.Add(new Ellipse { Width = size * 0.92, Height = size * 0.92, Stroke = Paint(255, 255, 255, 30), StrokeThickness = 6 });
            tray.Children.Add(new Ellipse { Width = size * 0.86, Height = size * 0.86, Stroke = Paint(0, 0, 0, 120), StrokeThickness = 10 });
            foreach (var turn in new[] { 40, 140, 220, 320 }) // the cut-outs for fingers and ribs
                tray.Children.Add(new Rectangle { Width = size * 0.16, Height = 9, RadiusX = 4, RadiusY = 4, Fill = Paint(255, 255, 255, 26), RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new TransformGroup { Children = { new TranslateTransform(size * 0.54, 0), new RotateTransform(turn) } } });
        }
        else if (holds == Held.Card)
            tray.Children.Add(new Rectangle { Width = width * 0.34, Height = height * 0.3, Stroke = Paint(255, 255, 255, 60), StrokeThickness = 4, RadiusX = 12, RadiusY = 12 });
        return tray;
    }

    private static FrameworkElement SpineStrip(double width, double height, string text)
    {
        var strip = new Border { Width = width, Height = height, Background = Paint(0x22, 0x20, 0x1E) };
        var label = Words(text, width * 0.5, Paint(0xF1, 0xEA, 0xD8), centred: true, bold: true);
        label.TextWrapping = TextWrapping.NoWrap;
        label.TextTrimming = TextTrimming.CharacterEllipsis;
        label.Width = height - 30;
        label.LayoutTransform = new RotateTransform(90);
        strip.Child = label;
        return strip;
    }

    // a disc or record face: its art, grooves and label, drawn square and cut round by the shape it lands on
    private static FrameworkElement Pressed(FrameworkElement art, string name, string? by, string format, bool record, bool burned)
    {
        var face = new Grid { Width = 900, Height = 900 };
        if (record)
        {
            face.Background = Paint(0x0E, 0x0E, 0x10);
            for (var r = 850; r > 380; r -= 22)
                face.Children.Add(new Ellipse { Width = r, Height = r, Stroke = Paint(255, 255, 255, (byte)(r % 88 == 0 ? 60 : 26)), StrokeThickness = 2 });
            art.Width = art.Height = 340;
            art.Clip = new EllipseGeometry(new Point(170, 170), 170, 170);
            face.Children.Add(art);
        }
        else
        {
            face.Background = new LinearGradientBrush(Color.FromRgb(0xDC, 0xE0, 0xE6), Color.FromRgb(0x9A, 0xA2, 0xB0), 45);
            if (!burned)
            {
                art.Clip = new EllipseGeometry(new Point(450, 450), 430, 430);
                face.Children.Add(art);
            }
            face.Children.Add(new Ellipse { Width = 300, Height = 300, Fill = Paint(0xD4, 0xD9, 0xE0, 235) });
            Color[] bow = [Color.FromRgb(255, 90, 120), Color.FromRgb(255, 200, 80), Color.FromRgb(120, 230, 140), Color.FromRgb(90, 190, 255), Color.FromRgb(180, 130, 255)];
            for (var i = 0; i < 60; i++)
            {
                var from = i * Math.PI / 30;
                var colour = bow[i % 12 * bow.Length / 12];
                var strength = (byte)(20 + 90 * Math.Abs(Math.Sin(from * 2)));
                var wedge = new Line
                {
                    X1 = 450 + Math.Cos(from) * 92, Y1 = 450 + Math.Sin(from) * 92, X2 = 450 + Math.Cos(from) * 148, Y2 = 450 + Math.Sin(from) * 148,
                    Stroke = new SolidColorBrush(Color.FromArgb(strength, colour.R, colour.G, colour.B)), StrokeThickness = 13,
                };
                face.Children.Add(new Canvas { Children = { wedge } });
            }
            var stamped = $"DISCTOP \u00B7 {Math.Abs(name.GetHashCode()) % 1000000:000000} \u00B7 A1";
            for (var i = 0; i < stamped.Length; i++)
                face.Children.Add(new TextBlock { Text = stamped[i].ToString(), FontSize = 15, Foreground = Paint(0x40, 0x46, 0x52, 190), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new TransformGroup { Children = { new TranslateTransform(0, -82), new RotateTransform(i * 11) } } });
            face.Children.Add(new Ellipse { Width = 150, Height = 150, Stroke = Paint(255, 255, 255, 190), StrokeThickness = 4 });
            face.Children.Add(new Ellipse { Width = 884, Height = 884, Stroke = Paint(255, 255, 255, 170), StrokeThickness = 7 });
        }
        var top = Words(name, record ? 24 : 40, record ? Brushes.White : Ink, centred: true, bold: true);
        top.Width = record ? 260 : 620;
        top.VerticalAlignment = VerticalAlignment.Top;
        top.Margin = new Thickness(0, record ? 312 : 120, 0, 0);
        top.Effect = record || !burned ? new System.Windows.Media.Effects.DropShadowEffect { ShadowDepth = 0, BlurRadius = 10, Color = record ? Colors.Black : Colors.White, Opacity = 1 } : null;
        if (burned)
            top.FontFamily = new FontFamily("Segoe Print, Comic Sans MS, Segoe UI");
        var under = Words(string.Join("  \u00B7  ", new[] { by, format }.Where(t => t is { Length: > 0 })), record ? 18 : 28, record ? Brushes.White : Ink, centred: true);
        under.Width = record ? 260 : 560;
        under.VerticalAlignment = VerticalAlignment.Bottom;
        under.Margin = new Thickness(0, 0, 0, record ? 316 : 130);
        under.Effect = top.Effect;
        face.Children.Add(top);
        face.Children.Add(under);
        return face;
    }

    // the cassette itself: label, window and the two reels
    private static FrameworkElement Shell(string name, string? by, double width, double height)
    {
        var body = new Grid { Width = 900, Height = 900 * height / width, Background = Paint(0x26, 0x24, 0x28) };
        var label = new Border { Background = Paint(0xF1, 0xEA, 0xD8), CornerRadius = new CornerRadius(14), Margin = new Thickness(60, 46, 60, 150) };
        var words = new StackPanel { Margin = new Thickness(30, 20, 30, 0) };
        words.Children.Add(Words(name, 44, Ink, bold: true));
        words.Children.Add(Words(by ?? "", 30, Ink));
        words.Children.Add(new Rectangle { Height = 14, Fill = Paint(0xC8, 0x5A, 0x3A), Margin = new Thickness(0, 14, 0, 0) });
        label.Child = words;
        body.Children.Add(label);
        var window = new Border { Width = 420, Height = 150, CornerRadius = new CornerRadius(75), Background = Paint(0x0E, 0x0D, 0x0C), Margin = new Thickness(0, 110, 0, 0) };
        var reels = new Grid();
        foreach (var side in new[] { HorizontalAlignment.Left, HorizontalAlignment.Right })
        {
            var reel = new Grid { Width = 120, Height = 120, HorizontalAlignment = side, Margin = new Thickness(18, 0, 18, 0) };
            reel.Children.Add(new Ellipse { Fill = Paint(0x3A, 0x2A, 0x22) });
            reel.Children.Add(new Ellipse { Width = 60, Height = 60, Fill = Paint(0xE8, 0xE4, 0xDA) });
            reel.Children.Add(new Ellipse { Width = 30, Height = 30, Fill = Brushes.Black, Stroke = Paint(0xE8, 0xE4, 0xDA), StrokeThickness = 7, StrokeDashArray = [1, 1] });
            reels.Children.Add(reel);
        }
        window.Child = reels;
        body.Children.Add(window);
        return new Viewbox { Width = width, Height = height, Stretch = Stretch.Fill, Child = body };
    }
}
