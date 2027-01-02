using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace DiscusDesktop.App;

/// <summary>Short animations that treat things on screen as the physical things they stand for. Each draws on a layer over the
/// window that takes no clicks, removes itself when done, and does nothing while motion is turned down.</summary>
internal static class Moments
{
    private static TimeSpan Ms(int ms) => TimeSpan.FromMilliseconds(ms);

    private static DoubleAnimation Move(double from, double to, int ms, int after = 0, IEasingFunction? ease = null) =>
        new(from, to, Ms(ms)) { BeginTime = Ms(after), EasingFunction = ease ?? Motion.CubicOut };

    // values at times: (milliseconds, value), eased between each
    private static DoubleAnimationUsingKeyFrames Path(params (int At, double Value)[] steps)
    {
        var path = new DoubleAnimationUsingKeyFrames();
        foreach (var (at, value) in steps)
            path.KeyFrames.Add(new EasingDoubleKeyFrame(value, KeyTime.FromTimeSpan(Ms(at)), new SineEase { EasingMode = EasingMode.EaseInOut }));
        return path;
    }

    private static SolidColorBrush Ink(byte r, byte g, byte b, byte a = 255) => new(Color.FromArgb(a, r, g, b));

    private static DropShadowEffect Shadow(double depth = 10) => new() { BlurRadius = depth * 2.4, ShadowDepth = depth, Direction = 270, Opacity = 0.55 };

    // simple mode is still and plain
    private static bool Alive(DependencyObject at) => ThemeManager.Profile.Effects && Motion.ShouldAnimate(at);

    private static Canvas? Layer(DependencyObject at)
    {
        if (!Alive(at) || Window.GetWindow(at)?.Content is not Grid root)
            return null;
        if (root.Children.OfType<Canvas>().FirstOrDefault(c => c.Name == "MomentLayer") is { } there)
            return there;
        var layer = new Canvas { Name = "MomentLayer", IsHitTestVisible = false };
        Grid.SetColumnSpan(layer, Math.Max(1, root.ColumnDefinitions.Count));
        Grid.SetRowSpan(layer, Math.Max(1, root.RowDefinitions.Count));
        Panel.SetZIndex(layer, 5000);
        root.Children.Add(layer);
        root.UpdateLayout(); // a new layer has no size until it is laid out, and what opens in the middle needs one
        return layer;
    }

    private static Rect? Where(FrameworkElement element, Canvas layer) =>
        element.IsVisible && element.ActualWidth > 0
            ? element.TransformToVisual(layer).TransformBounds(new Rect(element.RenderSize))
            : null;

    private static void Put(Canvas layer, FrameworkElement part, Rect at, int gone)
    {
        (part.Width, part.Height) = (at.Width, at.Height);
        Canvas.SetLeft(part, at.X);
        Canvas.SetTop(part, at.Y);
        layer.Children.Add(part);
        var end = new System.Windows.Threading.DispatcherTimer { Interval = Ms(gone) };
        end.Tick += (_, _) =>
        {
            end.Stop();
            layer.Children.Remove(part);
        };
        end.Start();
    }

    // small bits thrown out from an area, falling or drifting as they fade
    private static void Scatter(Canvas layer, Rect from, int count, Brush brush, int after, double dx, double dy, double fall)
    {
        var random = new Random();
        for (var i = 0; i < count; i++)
        {
            var drift = new TranslateTransform();
            var turn = new RotateTransform();
            var bit = new Rectangle { Fill = brush, Opacity = 0, RadiusX = 1, RadiusY = 1, RenderTransform = new TransformGroup { Children = { turn, drift } } };
            var side = 2 + random.NextDouble() * 4;
            Put(layer, bit, new Rect(from.X + random.NextDouble() * from.Width, from.Y + random.NextDouble() * from.Height, side, side * (0.4 + random.NextDouble())), after + 1300);
            var x = dx * (0.3 + random.NextDouble()) + (random.NextDouble() - 0.5) * 60;
            var y = dy * (0.3 + random.NextDouble()) + (random.NextDouble() - 0.5) * 40;
            drift.BeginAnimation(TranslateTransform.XProperty, Move(0, x, 1100, after));
            drift.BeginAnimation(TranslateTransform.YProperty, Path((after, 0), (after + 400, y), (after + 1100, y + fall * random.NextDouble())));
            turn.BeginAnimation(RotateTransform.AngleProperty, Move(0, random.Next(-360, 360), 1100, after));
            bit.BeginAnimation(UIElement.OpacityProperty, Path((after, 0), (after + 60, 1), (after + 600, 0.8), (after + 1100, 0)));
        }
    }

    // a ring spreading from a point, as something lands or switches on
    private static void Ripple(Canvas layer, Point at, double size, Color colour, int after)
    {
        var grow = new ScaleTransform(0.2, 0.2);
        var ring = new Ellipse { Stroke = new SolidColorBrush(colour), StrokeThickness = 2.5, Opacity = 0, RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = grow };
        Put(layer, ring, new Rect(at.X - size / 2, at.Y - size / 2, size, size), after + 520);
        var spread = Move(0.2, 1, 480, after);
        grow.BeginAnimation(ScaleTransform.ScaleXProperty, spread);
        grow.BeginAnimation(ScaleTransform.ScaleYProperty, spread);
        ring.BeginAnimation(UIElement.OpacityProperty, Path((after, 0), (after + 40, 0.9), (after + 480, 0)));
    }

    private static ImageSource? ArtIn(DependencyObject at)
    {
        if (at is Image { IsVisible: true, Source: { } art })
            return art;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(at); i++)
            if (ArtIn(VisualTreeHelper.GetChild(at, i)) is { } found)
                return found;
        return null;
    }

    /// <summary>A screen coming on: a line of light opens, a scan runs down it, the power lamp catches.</summary>
    public static void Wake(FrameworkElement thing)
    {
        if (Layer(thing) is not { } layer || Where(thing, layer) is not { } at)
            return;
        var open = new ScaleTransform(0.1, 0.015, at.Width / 2, at.Height / 2);
        var glass = new Rectangle { RenderTransform = open, Fill = new RadialGradientBrush(Color.FromArgb(215, 200, 232, 255), Color.FromArgb(40, 90, 160, 255)) };
        Put(layer, glass, at, 950);
        open.BeginAnimation(ScaleTransform.ScaleXProperty, Move(0.1, 1, 130));
        open.BeginAnimation(ScaleTransform.ScaleYProperty, Move(0.015, 1, 240, 150));
        glass.BeginAnimation(UIElement.OpacityProperty, Path((0, 1), (420, 0.75), (520, 0.35), (580, 0.6), (900, 0)));
        var scan = new TranslateTransform();
        var line = new Rectangle { Fill = Ink(255, 255, 255, 190), Opacity = 0, RenderTransform = scan };
        Put(layer, line, new Rect(at.X, at.Y, at.Width, 3), 950);
        scan.BeginAnimation(TranslateTransform.YProperty, Move(0, at.Height - 3, 420, 330, new SineEase()));
        line.BeginAnimation(UIElement.OpacityProperty, Path((330, 0), (360, 1), (750, 0)));
        var lamp = new Ellipse { Fill = Ink(110, 240, 140), Opacity = 0, Effect = new DropShadowEffect { Color = Color.FromRgb(110, 240, 140), BlurRadius = 12, ShadowDepth = 0 } };
        Put(layer, lamp, new Rect(at.Right - 14, at.Bottom - 14, 7, 7), 950);
        lamp.BeginAnimation(UIElement.OpacityProperty, Path((200, 0), (240, 1), (300, 0.1), (360, 1), (800, 1), (940, 0)));
        Ripple(layer, new Point(at.X + at.Width / 2, at.Y + at.Height / 2), at.Width * 1.4, Color.FromArgb(160, 180, 215, 255), 240);
    }

    /// <summary>New on the shelf: the wrap catches the light, its tear strip is pulled, and the two halves peel off and fall.</summary>
    public static void Unwrap(FrameworkElement thing)
    {
        if (Layer(thing) is not { } layer || Where(thing, layer) is not { } at)
            return;
        var strip = at.Height * 0.62;
        var random = new Random();
        foreach (var top in new[] { true, false })
        {
            var film = new Grid { ClipToBounds = true, Background = Ink(225, 238, 255, 88), Effect = Shadow(3) };
            var creases = new Canvas();
            for (var i = 0; i < 7; i++)
            {
                var x = random.NextDouble() * at.Width;
                var y = random.NextDouble() * at.Height;
                creases.Children.Add(new Polyline { Points = [new(x, y), new(x + random.Next(-26, 26), y + random.Next(6, 24)), new(x + random.Next(-34, 34), y + random.Next(20, 44))], Stroke = Ink(255, 255, 255, (byte)random.Next(50, 130)), StrokeThickness = 0.8 });
            }
            film.Children.Add(creases);
            var sweep = new TranslateTransform(-at.Width, 0);
            film.Children.Add(new Rectangle
            {
                RenderTransform = sweep,
                Fill = new LinearGradientBrush(
                [
                    new GradientStop(Color.FromArgb(0, 255, 255, 255), 0.3), new GradientStop(Color.FromArgb(190, 255, 255, 255), 0.5),
                    new GradientStop(Color.FromArgb(0, 255, 255, 255), 0.7),
                ], new Point(0, 0), new Point(1, 0.35)),
            });
            sweep.BeginAnimation(TranslateTransform.XProperty, Move(-at.Width, at.Width, 650, 150, new SineEase()));
            var height = top ? strip : at.Height - strip;
            var move = new TranslateTransform();
            var turn = new RotateTransform();
            var crumple = new ScaleTransform();
            film.RenderTransformOrigin = new Point(top ? 0 : 1, top ? 1 : 0);
            film.RenderTransform = new TransformGroup { Children = { crumple, turn, move } };
            Put(layer, film, new Rect(at.X, top ? at.Y : at.Y + strip, at.Width, height), 2300);
            var go = top ? 1350 : 1480;
            turn.BeginAnimation(RotateTransform.AngleProperty, Path((go, 0), (go + 300, top ? -22 : 16), (go + 750, top ? -70 : 55)));
            move.BeginAnimation(TranslateTransform.XProperty, Move(0, top ? -at.Width * 0.6 : at.Width * 0.5, 750, go));
            move.BeginAnimation(TranslateTransform.YProperty, Path((go, 0), (go + 250, top ? -36 : 6), (go + 750, at.Height * 0.9)));
            crumple.BeginAnimation(ScaleTransform.ScaleXProperty, Move(1, 0.45, 750, go));
            crumple.BeginAnimation(ScaleTransform.ScaleYProperty, Move(1, 0.7, 750, go));
            film.BeginAnimation(UIElement.OpacityProperty, Path((0, 1), (go + 450, 1), (go + 750, 0)));
        }
        var pull = new ScaleTransform(1, 1, at.Width, 0);
        var gold = new Rectangle { Fill = Ink(232, 190, 92), RenderTransform = pull };
        Put(layer, gold, new Rect(at.X, at.Y + strip - 2, at.Width, 4), 1400);
        pull.BeginAnimation(ScaleTransform.ScaleXProperty, Move(1, 0, 480, 850, Motion.CubicInOut));
        var tab = new TranslateTransform();
        var end = new Rectangle { Fill = Ink(232, 190, 92), RadiusX = 2, RadiusY = 2, RenderTransform = tab };
        Put(layer, end, new Rect(at.X - 6, at.Y + strip - 5, 14, 10), 1400);
        tab.BeginAnimation(TranslateTransform.XProperty, Move(0, at.Width, 480, 850, Motion.CubicInOut));
        end.BeginAnimation(UIElement.OpacityProperty, Path((0, 1), (1250, 1), (1390, 0)));
        Scatter(layer, new Rect(at.X, at.Y + strip - 3, at.Width, 6), 14, Ink(255, 230, 170), 900, 30, -30, 90);
    }

    /// <summary>Dust blown off what had not been played: a puff, then grit carried off on the breath.</summary>
    public static void BlowDust(FrameworkElement thing)
    {
        if (Layer(thing) is not { } layer || Where(thing, layer) is not { } at)
            return;
        var random = new Random();
        for (var i = 0; i < 9; i++)
        {
            var drift = new TranslateTransform();
            var grow = new ScaleTransform(0.4, 0.4);
            var puff = new Ellipse { Fill = new RadialGradientBrush(Color.FromArgb(150, 214, 202, 180), Color.FromArgb(0, 214, 202, 180)), Opacity = 0, RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new TransformGroup { Children = { grow, drift } } };
            var side = at.Width * (0.35 + random.NextDouble() * 0.4);
            var after = i * 35;
            Put(layer, puff, new Rect(at.X + random.NextDouble() * at.Width - side / 2, at.Y + random.NextDouble() * at.Height - side / 2, side, side), 1500);
            var swell = Move(0.4, 1.7, 1100, after);
            grow.BeginAnimation(ScaleTransform.ScaleXProperty, swell);
            grow.BeginAnimation(ScaleTransform.ScaleYProperty, swell);
            drift.BeginAnimation(TranslateTransform.XProperty, Move(0, 60 + random.NextDouble() * 110, 1100, after));
            drift.BeginAnimation(TranslateTransform.YProperty, Move(0, -random.NextDouble() * 50, 1100, after));
            puff.BeginAnimation(UIElement.OpacityProperty, Path((after, 0), (after + 120, 0.9), (after + 1100, 0)));
        }
        Scatter(layer, at, 110, Ink(226, 214, 190), 60, 150, -70, 60);
    }

    /// <summary>The record slides out of its sleeve, turns over in an arc with the light staying put on it, and lands on the player.</summary>
    public static void RecordToPlayer(FrameworkElement sleeve, FrameworkElement player, ImageSource? cover)
    {
        if (Layer(sleeve) is not { } layer || Where(sleeve, layer) is not { } from || Where(player, layer) is not { } to)
            return;
        cover ??= ArtIn(sleeve);
        var size = Math.Min(Math.Min(from.Width, from.Height) * 0.95, 320); // the sleeve may be an opened case, far larger than a record

        var spin = new RotateTransform();
        var wax = new Grid { RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = spin };
        wax.Children.Add(new Ellipse { Fill = Ink(12, 12, 14), Stroke = Ink(92, 91, 96) });
        for (var ring = 1; ring <= 11; ring++)
            wax.Children.Add(new Ellipse { Margin = new Thickness(size * (0.02 + ring * 0.024)), Stroke = Ink(255, 255, 255, (byte)(ring % 4 == 0 ? 52 : 22)), StrokeThickness = 0.7 });
        wax.Children.Add(new Ellipse { Width = size * 0.38, Height = size * 0.38, Fill = cover is null ? Ink(132, 51, 38) : new ImageBrush(cover) { Stretch = Stretch.UniformToFill } });
        wax.Children.Add(new Ellipse { Width = size * 0.035, Height = size * 0.035, Fill = Ink(190, 190, 196) });

        // the shine does not turn with the disc, which is what makes it read as vinyl
        var shine = new Ellipse
        {
            Fill = new LinearGradientBrush(
            [
                new GradientStop(Color.FromArgb(0, 255, 255, 255), 0.28), new GradientStop(Color.FromArgb(70, 255, 255, 255), 0.42),
                new GradientStop(Color.FromArgb(0, 255, 255, 255), 0.54), new GradientStop(Color.FromArgb(38, 255, 255, 255), 0.72),
                new GradientStop(Color.FromArgb(0, 255, 255, 255), 0.84),
            ], new Point(0, 0), new Point(1, 1)),
        };
        var tip = new ScaleTransform();
        var grow = new ScaleTransform();
        var disc = new Grid { RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new TransformGroup { Children = { tip, grow } }, Effect = Shadow(14) };
        disc.Children.Add(wax);
        disc.Children.Add(shine);

        var start = new Point(from.X + (from.Width - size) / 2, from.Y + (from.Height - size) / 2);
        var out_ = new Point(start.X + size * 0.72, start.Y - 8);
        var end = new Point(to.X + (to.Width - size) / 2, to.Y + (to.Height - size) / 2);
        Put(layer, disc, new Rect(start, new Size(size, size)), 1420);
        disc.BeginAnimation(Canvas.LeftProperty, Path((0, start.X), (330, out_.X), (420, out_.X), (820, (out_.X + end.X) / 2), (1220, end.X)));
        disc.BeginAnimation(Canvas.TopProperty, Path((0, start.Y), (330, out_.Y), (420, out_.Y - 6), (720, Math.Max(0, out_.Y - size * 0.7)), (1220, end.Y)));
        spin.BeginAnimation(RotateTransform.AngleProperty, Move(0, 900, 1250, 0, new SineEase { EasingMode = EasingMode.EaseInOut }));
        tip.BeginAnimation(ScaleTransform.ScaleYProperty, Path((0, 1), (420, 1), (700, 0.55), (950, 0.9), (1220, 1))); // it turns over as it flies
        var shrink = Path((0, 1), (420, 1.06), (800, 0.9), (1220, to.Width / size));
        grow.BeginAnimation(ScaleTransform.ScaleXProperty, shrink);
        grow.BeginAnimation(ScaleTransform.ScaleYProperty, shrink);
        disc.BeginAnimation(UIElement.OpacityProperty, Path((0, 0), (80, 1), (1300, 1), (1400, 0)));

        var landed = new Point(to.X + to.Width / 2, to.Y + to.Height / 2);
        Ripple(layer, landed, to.Width * 2.6, Color.FromArgb(220, 255, 255, 255), 1220);
        Ripple(layer, landed, to.Width * 3.6, Color.FromArgb(120, 255, 255, 255), 1320);
    }

    /// <summary>A book comes off the shelf to the middle, its cover swings open, a few leaves turn, and you step into the page.</summary>
    public static async Task OpenBook(FrameworkElement book, string title)
    {
        if (Layer(book) is not { } layer || Where(book, layer) is not { } from)
            return;
        var big = new Size(270, 380);
        var home = new Point((layer.ActualWidth - big.Width) / 2, (layer.ActualHeight - big.Height) / 2);
        var grow = new ScaleTransform();
        var lean = new RotateTransform();
        var volume = new Grid { RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new TransformGroup { Children = { grow, lean } } };
        var leather = Ink(0x5A, 0x33, 0x2B);
        var gilt = Ink(0xD8, 0xB4, 0x6A);
        var paper = Ink(0xF3, 0xEC, 0xDB);

        volume.Children.Add(new Border { Background = leather, CornerRadius = new CornerRadius(3, 7, 7, 3), Margin = new Thickness(0, -5, -12, -9), Effect = Shadow(18) });
        for (var i = 4; i >= 1; i--) // the edges of the pages behind the top one
            volume.Children.Add(new Border { Background = paper, BorderBrush = Ink(0xB9, 0xAD, 0x93), BorderThickness = new Thickness(0, 0, 1, 1), Margin = new Thickness(0, 0, -i * 2, -i * 1.5) });

        FrameworkElement Page(bool words)
        {
            var sheet = new Grid { Background = new LinearGradientBrush(Color.FromRgb(0xD9, 0xCF, 0xB6), Color.FromRgb(0xF6, 0xF0, 0xE0), new Point(0, 0), new Point(0.14, 0)) };
            var text = new StackPanel { Margin = new Thickness(30, 36, 24, 24) };
            if (words)
                text.Children.Add(new TextBlock { Text = title, FontFamily = new FontFamily("Georgia"), FontSize = 20, Foreground = Ink(0x2B, 0x24, 0x16), TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 0, 0, 18) });
            for (var i = 0; i < (words ? 14 : 19); i++)
                text.Children.Add(new Rectangle { Height = 3, Width = i % 6 == 5 ? 120 : 214, HorizontalAlignment = HorizontalAlignment.Left, Fill = Ink(0x4A, 0x40, 0x30, 80), Margin = new Thickness(0, 0, 0, 13) });
            sheet.Children.Add(text);
            return sheet;
        }

        volume.Children.Add(Page(true));

        // leaves and the cover turn about the spine; past the middle each shows its back, which is blank
        void Turning(FrameworkElement leaf, int after, int ms, double stop)
        {
            var swing = new ScaleTransform();
            var bow = new SkewTransform();
            leaf.RenderTransformOrigin = new Point(0, 0.5);
            leaf.RenderTransform = new TransformGroup { Children = { swing, bow } };
            swing.BeginAnimation(ScaleTransform.ScaleXProperty, Move(1, stop, ms, after, new SineEase { EasingMode = EasingMode.EaseInOut }));
            bow.BeginAnimation(SkewTransform.AngleYProperty, Path((after, 0), (after + ms / 2, -13), (after + ms, 0)));
            volume.Children.Add(leaf);
        }

        var leaves = new[] { Page(false), Page(false), Page(false) };
        for (var i = leaves.Length - 1; i >= 0; i--)
            Turning(leaves[i], 850 + i * 130, 380, -0.9 + i * 0.03);

        var face = new Grid { Background = leather };
        face.Children.Add(new Border { BorderBrush = gilt, BorderThickness = new Thickness(2), Margin = new Thickness(26, 16, 16, 16) });
        face.Children.Add(new Border { BorderBrush = gilt, BorderThickness = new Thickness(0.7), Margin = new Thickness(32, 22, 22, 22) });
        face.Children.Add(new Rectangle { Width = 16, HorizontalAlignment = HorizontalAlignment.Left, Fill = Ink(0, 0, 0, 80) });
        face.Children.Add(new TextBlock { Text = title, TextWrapping = TextWrapping.Wrap, FontFamily = new FontFamily("Georgia"), Foreground = gilt, FontSize = 26, Margin = new Thickness(48, 30, 38, 30), TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
        Turning(face, 560, 480, -1);
        var backing = new SolidColorBrush(Color.FromRgb(0x5A, 0x33, 0x2B));
        face.Background = backing;
        var flip = new System.Windows.Threading.DispatcherTimer { Interval = Ms(800) };
        flip.Tick += (_, _) =>
        {
            flip.Stop();
            backing.Color = Color.FromRgb(0xE4, 0xD9, 0xBF); // inside the cover
            foreach (UIElement mark in face.Children)
                mark.Opacity = 0;
        };
        flip.Start();

        Put(layer, volume, new Rect(home, big), 1750);
        var small = from.Height / big.Height;
        grow.BeginAnimation(ScaleTransform.ScaleXProperty, Path((0, small), (460, 1), (1420, 1), (1740, 2.6)));
        grow.BeginAnimation(ScaleTransform.ScaleYProperty, Path((0, small), (460, 1), (1420, 1), (1740, 2.6)));
        lean.BeginAnimation(RotateTransform.AngleProperty, Path((0, 0), (220, -7), (480, 0)));
        var middle = home.X + big.Width / 2; // an open book is centred on its spine
        volume.BeginAnimation(Canvas.LeftProperty, Path((0, from.X + (from.Width - big.Width) / 2), (460, home.X), (560, home.X), (1040, middle), (1420, middle), (1740, home.X)));
        volume.BeginAnimation(Canvas.TopProperty, Path((0, from.Y + (from.Height - big.Height) / 2), (220, home.Y - 30), (460, home.Y)));
        volume.BeginAnimation(UIElement.OpacityProperty, Path((0, 1), (1520, 1), (1740, 0)));
        await Task.Delay(1500);
    }

    /// <summary>The ticket of a concert swings down, shivers, and has its stub torn off.</summary>
    public static async Task TearTicket(FrameworkElement over, string name, string line)
    {
        if (Layer(over) is not { } layer)
            return;
        const double wide = 540, high = 200, perforation = 400;
        var at = new Rect((layer.ActualWidth - wide) / 2, (layer.ActualHeight - high) / 2, wide, high);
        var ink = Ink(0x2B, 0x24, 0x16);
        var red = Ink(0xA3, 0x33, 0x2A);

        Grid Face()
        {
            var face = new Grid { Width = wide, Height = high, Background = new LinearGradientBrush(Color.FromRgb(0xF6, 0xEC, 0xD4), Color.FromRgb(0xE6, 0xD6, 0xB2), 60) };
            var print = new Canvas();
            void At(UIElement part, double x, double y)
            {
                Canvas.SetLeft(part, x);
                Canvas.SetTop(part, y);
                print.Children.Add(part);
            }
            At(new Rectangle { Width = wide - 24, Height = high - 24, Stroke = red, StrokeThickness = 1.5 }, 12, 12);
            At(new TextBlock { Text = "ADMIT ONE", Width = perforation, TextAlignment = TextAlignment.Center, FontSize = 12, FontWeight = FontWeights.Bold, Foreground = red }, 0, 32);
            At(new TextBlock { Text = name, Width = perforation - 60, TextAlignment = TextAlignment.Center, FontSize = 30, FontFamily = new FontFamily("Georgia"), FontWeight = FontWeights.Bold, Foreground = ink, TextTrimming = TextTrimming.CharacterEllipsis }, 30, 66);
            At(new Rectangle { Width = 150, Height = 1.5, Fill = red }, perforation / 2 - 75, 116);
            At(new TextBlock { Text = line, Width = perforation - 40, TextAlignment = TextAlignment.Center, FontSize = 14, Foreground = ink, TextTrimming = TextTrimming.CharacterEllipsis }, 20, 132);
            At(new Line { X1 = 0, Y1 = 8, X2 = 0, Y2 = high - 8, Stroke = ink, StrokeThickness = 1.5, StrokeDashArray = [3, 3], Opacity = 0.6 }, perforation, 0);
            var seed = new Random(name.GetHashCode());
            for (var y = 34.0; y < 166;) // the barcode on the stub
            {
                var bar = seed.Next(1, 5);
                At(new Rectangle { Width = 76, Height = bar, Fill = ink }, perforation + 32, y);
                y += bar + seed.Next(2, 4);
            }
            face.Children.Add(print);
            return face;
        }

        Geometry Half(bool stub)
        {
            var shape = new StreamGeometry();
            using (var g = shape.Open())
            {
                g.BeginFigure(new Point(stub ? wide : 0, 0), true, true);
                g.LineTo(new Point(perforation, 0), true, false);
                for (var y = 8.0; y < high; y += 8)
                    g.LineTo(new Point(perforation + (y % 16 == 0 ? 3.5 : -3.5), y), true, false);
                g.LineTo(new Point(perforation, high), true, false);
                g.LineTo(new Point(stub ? wide : 0, high), true, false);
            }
            var notched = new CombinedGeometry(GeometryCombineMode.Exclude, shape, new EllipseGeometry(new Point(perforation, 0), 10, 10));
            return new CombinedGeometry(GeometryCombineMode.Exclude, notched, new EllipseGeometry(new Point(perforation, high), 10, 10));
        }

        var swing = new RotateTransform(0, wide / 2, -260);
        var drop = new TranslateTransform();
        var whole = new Grid { RenderTransform = new TransformGroup { Children = { swing, drop } }, Effect = Shadow(16) };
        var body = Face();
        body.Clip = Half(stub: false);
        var recoil = new TranslateTransform();
        body.RenderTransform = recoil;
        var stubFace = Face();
        stubFace.Clip = Half(stub: true);
        var away = new TranslateTransform();
        var rip = new RotateTransform(0, perforation, high);
        stubFace.RenderTransform = new TransformGroup { Children = { rip, away } };
        whole.Children.Add(body);
        whole.Children.Add(stubFace);
        Put(layer, whole, at, 2100);

        drop.BeginAnimation(TranslateTransform.YProperty, Path((0, -at.Bottom - 40), (380, 18), (500, -6), (600, 0)));
        swing.BeginAnimation(RotateTransform.AngleProperty, Path((0, 16), (300, -7), (480, 3), (620, -1.5), (700, 0), (760, 0.9), (820, -0.9), (880, 0)));
        // it gives a little at the top first, then goes
        rip.BeginAnimation(RotateTransform.AngleProperty, Path((880, 0), (1060, 5), (1130, 4), (1350, 26), (1900, 74)));
        away.BeginAnimation(TranslateTransform.XProperty, Path((1130, 0), (1350, 60), (1900, 150)));
        away.BeginAnimation(TranslateTransform.YProperty, Path((1130, 0), (1350, -14), (1900, 260)));
        recoil.BeginAnimation(TranslateTransform.XProperty, Path((1130, 0), (1240, -22), (1500, -10)));
        stubFace.BeginAnimation(UIElement.OpacityProperty, Path((0, 1), (1600, 1), (1880, 0)));
        whole.BeginAnimation(UIElement.OpacityProperty, Path((0, 1), (1750, 1), (2080, 0)));
        Scatter(layer, new Rect(at.X + perforation - 6, at.Y, 12, high), 34, Ink(0xF1, 0xE6, 0xCC), 1130, 26, -20, 190);
        await Task.Delay(1750);
    }

    /// <summary>A photo coming up like an instant print: pushed out white, shaken, brown first and then in full colour.</summary>
    public static void Develop(Grid over)
    {
        if (!Alive(over))
            return;
        var blank = new Rectangle { Fill = Ink(0xF4, 0xF2, 0xEC), IsHitTestVisible = false };
        var brown = new Rectangle { Fill = Ink(0x8A, 0x5F, 0x38), IsHitTestVisible = false };
        var border = new Border { BorderBrush = Ink(0xFB, 0xFA, 0xF6), BorderThickness = new Thickness(5, 5, 5, 16), IsHitTestVisible = false };
        over.Children.Add(brown);
        over.Children.Add(blank);
        over.Children.Add(border);
        var shake = new RotateTransform();
        var before = (over.RenderTransform, over.RenderTransformOrigin);
        (over.RenderTransform, over.RenderTransformOrigin) = (shake, new Point(0.5, 1));
        shake.BeginAnimation(RotateTransform.AngleProperty, Path((0, 0), (140, -4), (280, 3.5), (420, -2.5), (560, 1.5), (700, 0)));
        blank.BeginAnimation(UIElement.OpacityProperty, Path((0, 1), (300, 1), (1300, 0)));
        brown.BeginAnimation(UIElement.OpacityProperty, Path((0, 0.75), (900, 0.7), (2200, 0)));
        var done = Path((0, 1), (2000, 1), (2500, 0));
        done.Completed += (_, _) =>
        {
            over.Children.Remove(blank);
            over.Children.Remove(brown);
            over.Children.Remove(border);
            (over.RenderTransform, over.RenderTransformOrigin) = before;
        };
        border.BeginAnimation(UIElement.OpacityProperty, done);
    }

    /// <summary>Scissors run round a piece of a photo, then it lifts off and drops into the pile.</summary>
    public static void Snip(Canvas over, BitmapSource piece, Rect at)
    {
        if (!Alive(over))
            return;
        var dashes = new Rectangle { Stroke = Brushes.White, StrokeThickness = 2, StrokeDashArray = [4, 3] };
        Put(over, dashes, at, 620);
        var scissors = new TextBlock { Text = "\u2702", FontFamily = new FontFamily("Segoe UI Symbol"), FontSize = 26, Foreground = Brushes.White, TextAlignment = TextAlignment.Center, RenderTransformOrigin = new Point(0.5, 0.5), Effect = Shadow(3) };
        var face = new RotateTransform();
        scissors.RenderTransform = face;
        Put(over, scissors, new Rect(at.X - 18, at.Y - 18, 36, 36), 620);
        scissors.BeginAnimation(Canvas.LeftProperty, Path((0, at.Left - 18), (150, at.Right - 18), (300, at.Right - 18), (450, at.Left - 18), (600, at.Left - 18)));
        scissors.BeginAnimation(Canvas.TopProperty, Path((0, at.Top - 18), (150, at.Top - 18), (300, at.Bottom - 18), (450, at.Bottom - 18), (600, at.Top - 18)));
        var turning = new DoubleAnimationUsingKeyFrames();
        foreach (var (time, angle) in new[] { (0, 0.0), (150, 90.0), (300, 180.0), (450, 270.0) })
            turning.KeyFrames.Add(new DiscreteDoubleKeyFrame(angle, KeyTime.FromTimeSpan(Ms(time))));
        face.BeginAnimation(RotateTransform.AngleProperty, turning);

        var fall = new TranslateTransform();
        var turn = new RotateTransform();
        var lift = new ScaleTransform();
        var cut = new Border { BorderBrush = Brushes.White, BorderThickness = new Thickness(3), Child = new Image { Source = piece, Stretch = Stretch.Fill }, RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new TransformGroup { Children = { lift, turn, fall } }, IsHitTestVisible = false, Opacity = 0, Effect = Shadow(9) };
        Put(over, cut, at, 1450);
        var down = Math.Max(60, over.ActualHeight - at.Bottom + at.Height * 0.3);
        fall.BeginAnimation(TranslateTransform.YProperty, Path((600, 0), (820, -26), (1200, down), (1290, down - 14), (1360, down)));
        fall.BeginAnimation(TranslateTransform.XProperty, Path((600, 0), (820, 6), (1200, 40)));
        turn.BeginAnimation(RotateTransform.AngleProperty, Path((600, 0), (820, -4), (1200, 13), (1360, 9)));
        var size = Path((600, 1), (820, 1.12), (1200, 0.62));
        lift.BeginAnimation(ScaleTransform.ScaleXProperty, size);
        lift.BeginAnimation(ScaleTransform.ScaleYProperty, size);
        cut.BeginAnimation(UIElement.OpacityProperty, Path((580, 0), (600, 1), (1300, 1), (1440, 0)));
    }

    /// <summary>What is taken off the shelf breaks: a disc or record cracks from where it is struck and flies apart, a tape
    /// splits and spills its ribbon. <paramref name="kind"/> is "record", "disc" or "tape".</summary>
    public static void Break(FrameworkElement over, ImageSource? art, string kind)
    {
        if (Layer(over) is not { } layer)
            return;
        Sounds.Play("break");
        if (kind == "tape")
        {
            SpillTape(layer);
            return;
        }
        const double size = 300, radius = size / 2;
        var middle = new Point(layer.ActualWidth / 2, layer.ActualHeight / 2);
        var home = new Rect(middle.X - radius, middle.Y - radius, size, size);
        var record = kind == "record";

        Grid Face()
        {
            var face = new Grid { Width = size, Height = size };
            face.Children.Add(new Ellipse { Fill = record ? Ink(14, 14, 16) : new LinearGradientBrush(Color.FromRgb(0xE2, 0xE6, 0xEC), Color.FromRgb(0x9A, 0xA2, 0xB2), 45), Stroke = Ink(255, 255, 255, 110), StrokeThickness = 1.5 });
            if (record)
                for (var r = 280; r > 130; r -= 9)
                    face.Children.Add(new Ellipse { Width = r, Height = r, Stroke = Ink(255, 255, 255, 30), StrokeThickness = 0.8 });
            var label = record ? 112.0 : 284;
            if (art is not null || record)
                face.Children.Add(new Ellipse { Width = label, Height = label, Fill = art is null ? Ink(132, 51, 38) : new ImageBrush(art) { Stretch = Stretch.UniformToFill } });
            face.Children.Add(new Ellipse { Width = record ? 10 : 82, Height = record ? 10 : 82, Fill = record ? Ink(190, 190, 196) : Ink(212, 217, 224, 235) });
            if (!record)
                face.Children.Add(new Ellipse { Width = 40, Height = 40, Fill = Ink(20, 20, 24) });
            face.Children.Add(new Ellipse { Fill = new LinearGradientBrush([new GradientStop(Color.FromArgb(0, 255, 255, 255), 0.3), new GradientStop(Color.FromArgb(64, 255, 255, 255), 0.45), new GradientStop(Color.FromArgb(0, 255, 255, 255), 0.6)], new Point(0, 0), new Point(1, 1)) });
            return face;
        }

        // the cracks all run from where it was struck to the rim, each one ragged
        var random = new Random();
        var struck = new Point(radius + random.Next(30, 70), radius - random.Next(30, 70));
        const int count = 9;
        var cracks = new List<(List<Point> Line, double At)>();
        for (var i = 0; i < count; i++)
        {
            var angle = (i + random.NextDouble() * 0.6) * Math.PI * 2 / count;
            var (sin, cos) = Math.SinCos(angle);
            // how far along this direction the rim is
            double dx = struck.X - radius, dy = struck.Y - radius, b = dx * cos + dy * sin;
            var far = -b + Math.Sqrt(b * b - (dx * dx + dy * dy - radius * radius));
            var line = new List<Point> { struck };
            for (var step = 1; step <= 5; step++)
            {
                var jag = step == 5 ? 0 : random.NextDouble() * 18 - 9;
                line.Add(new Point(struck.X + cos * far * step / 5 - sin * jag, struck.Y + sin * far * step / 5 + cos * jag));
            }
            cracks.Add((line, Math.Atan2(line[^1].Y - radius, line[^1].X - radius)));
        }

        var shake = new TranslateTransform();
        var pop = new ScaleTransform(0.4, 0.4, radius, radius);
        var whole = Face();
        whole.RenderTransform = new TransformGroup { Children = { pop, shake } };
        whole.Effect = Shadow(14);
        Put(layer, whole, home, 760);
        var grow = Path((0, 0.4), (220, 1.06), (300, 1));
        pop.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
        pop.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
        shake.BeginAnimation(TranslateTransform.XProperty, Path((330, 0), (370, -7), (410, 6), (450, -4), (490, 3), (530, 0)));
        whole.BeginAnimation(UIElement.OpacityProperty, Path((0, 1), (700, 1), (720, 0)));

        var drawn = new Canvas();
        var n = 0;
        foreach (var (line, _) in cracks)
        {
            var crack = new Polyline { Points = [.. line], Stroke = Brushes.White, StrokeThickness = 2.2, Opacity = 0 };
            crack.BeginAnimation(UIElement.OpacityProperty, Path((330 + n * 28, 0), (350 + n * 28, 1)));
            n++;
            drawn.Children.Add(crack);
        }
        Put(layer, drawn, home, 720);
        Ripple(layer, new Point(home.X + struck.X, home.Y + struck.Y), 170, Color.FromArgb(230, 255, 255, 255), 320);

        for (var i = 0; i < count; i++)
        {
            var (line, from) = cracks[i];
            var (next, to) = cracks[(i + 1) % count];
            if (to <= from)
                to += Math.PI * 2;
            var shape = new StreamGeometry();
            using (var g = shape.Open())
            {
                g.BeginFigure(struck, true, true);
                g.PolyLineTo(line.Skip(1).ToList(), true, false);
                for (var k = 1; k <= 8; k++) // round the rim to the next crack
                {
                    var a = from + (to - from) * k / 8;
                    g.LineTo(new Point(radius + Math.Cos(a) * radius, radius + Math.Sin(a) * radius), true, false);
                }
                g.PolyLineTo(Enumerable.Reverse(next).Skip(1).ToList(), true, false);
            }
            var piece = Face();
            piece.Clip = shape;
            var heading = (from + to) / 2;
            var move = new TranslateTransform();
            var turn = new RotateTransform(0, radius + Math.Cos(heading) * radius * 0.6, radius + Math.Sin(heading) * radius * 0.6);
            piece.RenderTransform = new TransformGroup { Children = { turn, move } };
            piece.Opacity = 0;
            Put(layer, piece, home, 2000);
            var throwX = Math.Cos(heading) * (90 + random.Next(110));
            var throwY = Math.Sin(heading) * (60 + random.Next(70));
            move.BeginAnimation(TranslateTransform.XProperty, Path((700, 0), (1150, throwX), (1900, throwX * 1.35)));
            move.BeginAnimation(TranslateTransform.YProperty, Path((700, 0), (1100, throwY - 30), (1900, throwY + 420)));
            turn.BeginAnimation(RotateTransform.AngleProperty, Path((700, 0), (1900, random.Next(-200, 200))));
            piece.BeginAnimation(UIElement.OpacityProperty, Path((690, 0), (700, 1), (1500, 1), (1900, 0)));
        }
        Scatter(layer, new Rect(home.X + struck.X - 20, home.Y + struck.Y - 20, 40, 40), 46, Ink(230, 238, 250), 690, 30, -50, 260);
    }

    private static void SpillTape(Canvas layer)
    {
        var at = new Rect((layer.ActualWidth - 300) / 2, (layer.ActualHeight - 190) / 2, 300, 190);
        var random = new Random();
        foreach (var side in new[] { -1, 1 })
        {
            var half = new Grid();
            half.Children.Add(new Border { Background = Ink(38, 36, 40), CornerRadius = new CornerRadius(10) });
            half.Children.Add(new Border { Background = Ink(0xF1, 0xEA, 0xD8), Margin = new Thickness(22, 16, 22, 70), CornerRadius = new CornerRadius(6) });
            foreach (var x in new[] { -56, 56 })
                half.Children.Add(new Ellipse { Width = 46, Height = 46, Fill = Ink(232, 228, 218), Stroke = Ink(20, 18, 18), StrokeThickness = 9, Margin = new Thickness(x * 2, 20, 0, 0) });
            half.Clip = new PathGeometry([new PathFigure(new Point(side < 0 ? 0 : 300, 0),
            [
                new PolyLineSegment([new(160, 0), new(138, 50), new(162, 96), new(140, 140), new(156, 190), new(side < 0 ? 0 : 300, 190)], true),
            ], true)]);
            var move = new TranslateTransform();
            var turn = new RotateTransform(0, 150, 190);
            half.RenderTransform = new TransformGroup { Children = { turn, move } };
            Put(layer, half, at, 2100);
            move.BeginAnimation(TranslateTransform.XProperty, Path((0, 0), (60, -6), (120, 6), (180, -5), (240, 0), (420, 0), (900, side * 90), (1900, side * 130)));
            move.BeginAnimation(TranslateTransform.YProperty, Path((900, 0), (1950, 380)));
            turn.BeginAnimation(RotateTransform.AngleProperty, Path((420, 0), (900, side * 16), (1900, side * 55)));
            half.BeginAnimation(UIElement.OpacityProperty, Path((0, 1), (1600, 1), (1950, 0)));
        }
        // loops of brown ribbon springing out and dropping
        for (var i = 0; i < 4; i++)
        {
            var start = new Point(at.X + 150, at.Y + 120);
            var reach = (i % 2 == 0 ? -1 : 1) * (90 + random.Next(150));
            var loop = new System.Windows.Shapes.Path
            {
                Stroke = Ink(86, 56, 40), StrokeThickness = 6,
                Data = new PathGeometry([new PathFigure(start,
                [
                    new BezierSegment(new(start.X + reach, start.Y - 190 + i * 40), new(start.X - reach * 0.7, start.Y + 40), new(start.X + reach * 0.9, start.Y + 120 + random.Next(80)), true),
                ], false)]),
            };
            var grow = new ScaleTransform(0, 0, start.X, start.Y);
            var drop = new TranslateTransform();
            loop.RenderTransform = new TransformGroup { Children = { grow, drop } };
            Put(layer, loop, new Rect(0, 0, layer.ActualWidth, layer.ActualHeight), 2100);
            var spring = Path((400 + i * 60, 0), (800 + i * 60, 1.1), (950 + i * 60, 1));
            grow.BeginAnimation(ScaleTransform.ScaleXProperty, spring);
            grow.BeginAnimation(ScaleTransform.ScaleYProperty, spring);
            drop.BeginAnimation(TranslateTransform.YProperty, Path((1100, 0), (2000, 240)));
            loop.BeginAnimation(UIElement.OpacityProperty, Path((0, 0), (400 + i * 60, 0), (420 + i * 60, 1), (1600, 1), (2050, 0)));
        }
        Scatter(layer, new Rect(at.X + 130, at.Y, 40, at.Height), 26, Ink(60, 56, 62), 420, 20, -40, 220);
    }

    /// <summary>Tracking lines and snow, as a tape starts; <paramref name="then"/> runs when the picture has settled.</summary>
    public static void TapeStatic(FrameworkElement over, Action then)
    {
        if (Layer(over) is not { } layer)
        {
            then();
            return;
        }
        Sounds.Play("static");
        var whole = new Rect(0, 0, layer.ActualWidth, layer.ActualHeight);
        var random = new Random(5);
        const int wide = 160, tall = 100;
        var snow = new Image { Stretch = Stretch.Fill };
        RenderOptions.SetBitmapScalingMode(snow, BitmapScalingMode.NearestNeighbor);
        var frames = Enumerable.Range(0, 5).Select(_ =>
        {
            var grey = new byte[wide * tall];
            for (var i = 0; i < grey.Length; i++)
                grey[i] = (byte)random.Next(20, 150 + (i / wide % 2) * 60);
            return BitmapSource.Create(wide, tall, 96, 96, PixelFormats.Gray8, null, grey, wide);
        }).ToList();
        snow.Source = frames[0];
        var frame = 0;
        var flicker = new System.Windows.Threading.DispatcherTimer { Interval = Ms(45) };
        flicker.Tick += (_, _) => snow.Source = frames[++frame % frames.Count];
        flicker.Start();
        Put(layer, snow, whole, 1150);
        snow.BeginAnimation(UIElement.OpacityProperty, Path((0, 0), (120, 0.94), (800, 0.9), (1100, 0)));

        for (var i = 0; i < 3; i++) // the tracking bands rolling up
        {
            var band = new Rectangle { Fill = Ink(255, 255, 255, (byte)(60 + i * 30)) };
            var roll = new TranslateTransform();
            band.RenderTransform = roll;
            Put(layer, band, new Rect(0, whole.Height, whole.Width, 8 + i * 14), 1100);
            roll.BeginAnimation(TranslateTransform.YProperty, Move(-i * 60, -whole.Height - 60, 900, i * 90));
        }
        var play = new TextBlock { Text = "PLAY \u25B6", Foreground = Brushes.White, FontSize = 34, FontFamily = new FontFamily("Consolas"), Effect = Shadow(3) };
        Put(layer, play, new Rect(48, 40, 240, 48), 1150);
        var wait = new System.Windows.Threading.DispatcherTimer { Interval = Ms(800) };
        wait.Tick += (_, _) =>
        {
            wait.Stop();
            flicker.Stop();
            then();
        };
        wait.Start();
    }

    /// <summary>The shelf packed away: things drop into a cardboard box, the flaps shut and tape goes over them.</summary>
    public static void PackAway(FrameworkElement over)
    {
        if (Layer(over) is not { } layer)
            return;
        var middle = new Point(layer.ActualWidth / 2, layer.ActualHeight / 2 + 40);
        var random = new Random();
        Color[] spines = [Color.FromRgb(160, 60, 50), Color.FromRgb(52, 92, 130), Color.FromRgb(70, 120, 80), Color.FromRgb(190, 150, 70), Color.FromRgb(90, 70, 120)];
        for (var i = 0; i < 9; i++)
        {
            var thing = new Border { Background = new SolidColorBrush(spines[i % spines.Length]), CornerRadius = new CornerRadius(3), BorderBrush = Ink(255, 255, 255, 80), BorderThickness = new Thickness(1) };
            var drop = new TranslateTransform();
            var tilt = new RotateTransform(random.Next(-25, 25), 13, 70);
            thing.RenderTransform = new TransformGroup { Children = { tilt, drop } };
            Put(layer, thing, new Rect(middle.X - 130 + i * 27, middle.Y - 20, 26, 130), 1500);
            drop.BeginAnimation(TranslateTransform.YProperty, Path((0, -layer.ActualHeight), (i * 90, -layer.ActualHeight), (i * 90 + 320, 0)));
            tilt.BeginAnimation(RotateTransform.AngleProperty, Path((i * 90, tilt.Angle), (i * 90 + 360, 0)));
        }
        var card = Ink(176, 134, 84);
        var box = new Border { Background = card, BorderBrush = Ink(120, 88, 52), BorderThickness = new Thickness(3), Child = new TextBlock { Text = "DISCTOP \u00B7 SHELF\nTHIS WAY UP", Foreground = Ink(74, 52, 28), FontSize = 18, FontWeight = FontWeights.Bold, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
        var leave = new TranslateTransform();
        box.RenderTransform = leave;
        Put(layer, box, new Rect(middle.X - 160, middle.Y + 20, 320, 160), 2700);
        leave.BeginAnimation(TranslateTransform.XProperty, Path((1900, 0), (2600, layer.ActualWidth)));
        foreach (var side in new[] { -1, 1 })
        {
            var flap = new Border { Background = Ink(190, 148, 96), BorderBrush = Ink(120, 88, 52), BorderThickness = new Thickness(2) };
            var fold = new RotateTransform(side * 125, side < 0 ? 0 : 160, 14);
            var go = new TranslateTransform();
            flap.RenderTransform = new TransformGroup { Children = { fold, go } };
            Put(layer, flap, new Rect(middle.X + (side < 0 ? -160 : 0), middle.Y + 8, 160, 14), 2700);
            fold.BeginAnimation(RotateTransform.AngleProperty, Path((1150, side * 125), (1450, 0)));
            go.BeginAnimation(TranslateTransform.XProperty, Path((1900, 0), (2600, layer.ActualWidth)));
        }
        var tape = new Rectangle { Fill = Ink(232, 206, 150, 200) };
        var run = new ScaleTransform(0, 1);
        var away = new TranslateTransform();
        tape.RenderTransform = new TransformGroup { Children = { run, away } };
        Put(layer, tape, new Rect(middle.X - 172, middle.Y + 9, 344, 12), 2700);
        run.BeginAnimation(ScaleTransform.ScaleXProperty, Path((1500, 0), (1820, 1)));
        away.BeginAnimation(TranslateTransform.XProperty, Path((1900, 0), (2600, layer.ActualWidth)));
        var sound = new System.Windows.Threading.DispatcherTimer { Interval = Ms(1380) };
        sound.Tick += (_, _) =>
        {
            sound.Stop();
            Sounds.Play("box");
        };
        sound.Start();
    }

    /// <summary>A stage behind a song from a concert's setlist: lamps and beams that flare with the music, and a crowd that jumps on
    /// the beat. <paramref name="level"/> is the loudness now, 0 to 1.</summary>
    public static Canvas Stage(Func<double> level)
    {
        var stage = new Canvas { IsHitTestVisible = false, ClipToBounds = true };
        Color[] colours = [Color.FromRgb(255, 190, 110), Color.FromRgb(120, 170, 255), Color.FromRgb(235, 120, 200), Color.FromRgb(120, 230, 200), Color.FromRgb(255, 120, 110)];
        var beams = new List<(Polygon Beam, RotateTransform Swing, Ellipse Lamp)>();
        foreach (var colour in colours)
        {
            var swing = new RotateTransform();
            var beam = new Polygon
            {
                Points = [new(-7, 0), new(7, 0), new(120, 1100), new(-120, 1100)],
                Fill = new LinearGradientBrush(Color.FromArgb(125, colour.R, colour.G, colour.B), Color.FromArgb(0, colour.R, colour.G, colour.B), 90),
                RenderTransform = swing,
            };
            var lamp = new Ellipse { Width = 56, Height = 56, Fill = new RadialGradientBrush(Color.FromArgb(255, colour.R, colour.G, colour.B), Color.FromArgb(0, colour.R, colour.G, colour.B)) };
            Canvas.SetTop(lamp, -28);
            stage.Children.Add(beam);
            stage.Children.Add(lamp);
            beams.Add((beam, swing, lamp));
        }

        var rows = new List<(System.Windows.Shapes.Path Heads, TranslateTransform Jump)>();
        foreach (var row in new[] { 0, 1 })
        {
            var random = new Random(7 + row);
            var heads = new GeometryGroup { FillRule = FillRule.Nonzero };
            for (var x = 0.0; x < 2600; x += 34 + random.Next(16))
            {
                var y = random.Next(22);
                heads.Children.Add(new EllipseGeometry(new Point(x, y + 14), 13, 14));
                heads.Children.Add(new EllipseGeometry(new Point(x, y + 50), 24, 27));
                if (random.Next(6) == 0) // an arm in the air
                    heads.Children.Add(new RectangleGeometry(new Rect(x + 14, y - 24, 7, 70), 3, 3, new RotateTransform(16, x + 14, y + 40)));
            }
            var jump = new TranslateTransform();
            var shape = new System.Windows.Shapes.Path { Data = heads, Fill = Ink(6, 6, 9, (byte)(row == 0 ? 130 : 200)), RenderTransform = jump };
            stage.Children.Add(shape);
            rows.Add((shape, jump));
        }

        double usual = 0, kick = 0, clock = 0;
        var last = TimeSpan.Zero;
        void Frame(object? sender, EventArgs e)
        {
            var now = ((RenderingEventArgs)e).RenderingTime;
            var dt = last == TimeSpan.Zero ? 0.016 : Math.Min(0.1, (now - last).TotalSeconds);
            if (dt <= 0)
                return;
            last = now;
            var loud = Math.Clamp(level(), 0, 1);
            usual += (loud - usual) * Math.Min(1, dt * 1.5);
            kick = Math.Max(kick * Math.Exp(-dt * 6), Math.Clamp((loud - usual) * 6, 0, 1)); // a beat is a jump above the usual
            clock += dt * (0.6 + loud);
            for (var i = 0; i < beams.Count; i++)
            {
                var (beam, swing, lamp) = beams[i];
                var x = stage.ActualWidth * (0.08 + 0.21 * i);
                Canvas.SetLeft(beam, x);
                Canvas.SetLeft(lamp, x - 28);
                swing.Angle = Math.Sin(clock * (0.9 + 0.17 * i) + i * 1.9) * 27;
                beam.Opacity = 0.25 + 0.35 * loud + 0.4 * kick;
                lamp.Opacity = 0.35 + 0.65 * kick;
            }
            for (var row = 0; row < rows.Count; row++)
            {
                Canvas.SetTop(rows[row].Heads, stage.ActualHeight - 62 + row * 16);
                rows[row].Jump.Y = -kick * (16 - row * 6) + Math.Sin(clock * 5 + row * 2) * 1.5;
            }
        }
        stage.IsVisibleChanged += (_, _) =>
        {
            CompositionTarget.Rendering -= Frame;
            last = TimeSpan.Zero;
            stage.Opacity = ThemeManager.Profile.Effects ? 1 : 0;
            if (stage.IsVisible && Alive(stage))
                CompositionTarget.Rendering += Frame;
        };
        return stage;
    }
}
