using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace DiscusDesktop.App;

/// <summary>Things done by hand with what is in a case: turn the booklet's pages, wind a tape with a pencil, wipe a disc, and carry
/// a disc to the player. Each lies over the case (or the window) until it is put down.</summary>
internal static class HandsOn
{
    private static SolidColorBrush Ink(byte r, byte g, byte b, byte a = 255) => new(Color.FromArgb(a, r, g, b));

    // a sheet over the case with a title, what is in the middle, and a way back
    private static Grid Sheet(Panel host, string title, UIElement middle, params Button[] buttons)
    {
        var sheet = new Grid { Background = Ink(12, 11, 11, 244), Focusable = true };
        sheet.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        sheet.RowDefinitions.Add(new RowDefinition());
        sheet.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var head = new TextBlock { Text = title, Foreground = Ink(0xF1, 0xEA, 0xD8), FontSize = 14, Margin = new Thickness(12, 10, 12, 6), TextWrapping = TextWrapping.Wrap };
        sheet.Children.Add(head);
        var fit = new Viewbox { Child = middle, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, Margin = new Thickness(8) };
        Grid.SetRow(fit, 1);
        sheet.Children.Add(fit);
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 8) };
        var back = Button("Put it back");
        back.Click += (_, _) => host.Children.Remove(sheet);
        foreach (var button in buttons.Append(back))
            row.Children.Add(button);
        Grid.SetRow(row, 2);
        sheet.Children.Add(row);
        sheet.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape)
                return;
            host.Children.Remove(sheet);
            e.Handled = true;
        };
        sheet.MouseLeftButtonDown += (_, e) => e.Handled = true; // the case underneath does not turn
        host.Children.Add(sheet);
        sheet.Focus();
        return sheet;
    }

    private static Button Button(string text)
    {
        var button = new Button { Content = text, Margin = new Thickness(0, 0, 8, 0) };
        button.SetResourceReference(FrameworkElement.StyleProperty, "Btn");
        return button;
    }

    // ---- the booklet ----

    /// <summary>The booklet held open, two pages at a time. A page folds to the middle and the next one unfolds from it.</summary>
    public static void Booklet(Panel host, IReadOnlyList<FrameworkElement> pages)
    {
        if (pages.Count == 0)
            return;
        const double wide = 360, tall = 400;
        var spread = 0;
        var last = (pages.Count - 1) / 2;
        var left = new Border { Width = wide, Height = tall, Background = Ink(0xF6, 0xF0, 0xE0), RenderTransformOrigin = new Point(1, 0.5), RenderTransform = new ScaleTransform() };
        var right = new Border { Width = wide, Height = tall, Background = Ink(0xF1, 0xEA, 0xD8), RenderTransformOrigin = new Point(0, 0.5), RenderTransform = new ScaleTransform() };
        var open = new StackPanel { Orientation = Orientation.Horizontal, Children = { left, right } };
        var number = new TextBlock { Foreground = Ink(0xB8, 0xB0, 0xA0), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };

        void Fill()
        {
            left.Child = Page(spread * 2);
            right.Child = Page(spread * 2 + 1);
            number.Text = $"Pages {spread * 2 + 1}\u2013{Math.Min(pages.Count, spread * 2 + 2)} of {pages.Count}";
        }
        UIElement? Page(int at) => at < pages.Count ? new Viewbox { Child = pages[at], Stretch = Stretch.Uniform } : null;

        var turning = false;
        void Turn(int by)
        {
            if (turning || spread + by < 0 || spread + by > last)
                return;
            turning = true;
            Sounds.Play("cloth");
            var (folds, unfolds) = by > 0 ? (right, left) : (left, right);
            var fold = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(170)) { EasingFunction = new SineEase { EasingMode = EasingMode.EaseIn } };
            fold.Completed += (_, _) =>
            {
                spread += by;
                Fill();
                ((ScaleTransform)folds.RenderTransform).BeginAnimation(ScaleTransform.ScaleXProperty, null);
                var show = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(190)) { EasingFunction = new SineEase { EasingMode = EasingMode.EaseOut } };
                show.Completed += (_, _) => turning = false;
                ((ScaleTransform)unfolds.RenderTransform).BeginAnimation(ScaleTransform.ScaleXProperty, show);
            };
            ((ScaleTransform)folds.RenderTransform).BeginAnimation(ScaleTransform.ScaleXProperty, fold);
        }

        left.MouseLeftButtonUp += (_, _) => Turn(-1);
        right.MouseLeftButtonUp += (_, _) => Turn(1);
        left.Cursor = right.Cursor = Cursors.Hand;
        var previous = Button("\u2039 Turn back");
        previous.Click += (_, _) => Turn(-1);
        var next = Button("Turn the page \u203A");
        next.Click += (_, _) => Turn(1);
        Fill();
        var sheet = Sheet(host, "The booklet. Click a page to turn it.", open, previous, next);
        ((StackPanel)sheet.Children[2]).Children.Insert(0, number);
        sheet.KeyDown += (_, e) =>
        {
            if (e.Key is Key.Left or Key.Right)
            {
                Turn(e.Key == Key.Right ? 1 : -1);
                e.Handled = true;
            }
        };
    }

    // ---- the pencil ----

    /// <summary>A pencil through the left reel: turn it round and the tape goes back where it came from.</summary>
    public static void Rewind(Panel host, string name, string? by, Action done)
    {
        const double turns = 7;
        var body = new Canvas { Width = 600, Height = 390, Background = Brushes.Transparent };
        void At(UIElement part, double x, double y)
        {
            Canvas.SetLeft(part, x);
            Canvas.SetTop(part, y);
            body.Children.Add(part);
        }
        At(new Border { Width = 560, Height = 352, CornerRadius = new CornerRadius(22), Background = Ink(40, 38, 43), BorderBrush = Ink(255, 255, 255, 40), BorderThickness = new Thickness(2) }, 20, 20);
        var label = new Border
        {
            Width = 500, Height = 240, CornerRadius = new CornerRadius(12), Background = Ink(0xF1, 0xEA, 0xD8),
            Child = new TextBlock { Text = string.IsNullOrWhiteSpace(by) ? name : $"{name}\n{by}", Foreground = Ink(0x1E, 0x1B, 0x16), FontSize = 20, FontFamily = new FontFamily("Segoe Print, Comic Sans MS, Segoe UI"), Margin = new Thickness(20, 10, 20, 0), TextTrimming = TextTrimming.CharacterEllipsis },
        };
        At(label, 50, 46);
        At(new Border { Width = 380, Height = 130, CornerRadius = new CornerRadius(65), Background = Ink(14, 13, 12) }, 110, 138);
        foreach (var x in new[] { 80.0, 500.0 })
            At(new Ellipse { Width = 20, Height = 20, Fill = Ink(188, 190, 196) }, x - 10, 340);

        var centres = new[] { new Point(180, 203), new Point(420, 203) };
        var packs = new Ellipse[2];
        var reels = new Grid[2];
        var spins = new[] { new RotateTransform(), new RotateTransform() };
        for (var i = 0; i < 2; i++)
        {
            packs[i] = new Ellipse { Fill = Ink(64, 44, 32) };
            body.Children.Add(packs[i]);
            var reel = new Grid { Width = 76, Height = 76, RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = spins[i] };
            reel.Children.Add(new Ellipse { Fill = Ink(232, 228, 218) });
            reel.Children.Add(new Ellipse { Width = 38, Height = 38, Fill = Ink(20, 18, 18), Stroke = Ink(232, 228, 218), StrokeThickness = 7, StrokeDashArray = [1.4, 1] });
            reels[i] = reel;
            At(reel, centres[i].X - 38, centres[i].Y - 38);
        }

        // the pencil: lead in the reel, rubber out where the hand is
        var swing = new RotateTransform(-40, 0, 13);
        var pencil = new Canvas { Width = 210, Height = 26, RenderTransform = swing };
        foreach (var (x, width, brush) in new (double, double, Brush)[] { (14, 150, Ink(232, 176, 44)), (164, 14, Ink(180, 182, 188)), (178, 24, Ink(226, 120, 124)) })
        {
            var piece = new Rectangle { Width = width, Height = 20, Fill = brush };
            Canvas.SetLeft(piece, x);
            Canvas.SetTop(piece, 3);
            pencil.Children.Add(piece);
        }
        pencil.Children.Add(new Polygon { Points = [new(0, 13), new(14, 3), new(14, 23)], Fill = Ink(222, 190, 140) });
        At(pencil, centres[0].X, centres[0].Y - 13);

        var wound = 0.0;
        var said = new TextBlock { Foreground = Ink(0xB8, 0xB0, 0xA0), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
        var finished = false;
        var tick = 0.0;

        void Draw()
        {
            var part = Math.Min(1, wound / (turns * 360));
            for (var i = 0; i < 2; i++)
            {
                var size = 82 + 46 * (i == 0 ? part : 1 - part);
                (packs[i].Width, packs[i].Height) = (size, size);
                Canvas.SetLeft(packs[i], centres[i].X - size / 2);
                Canvas.SetTop(packs[i], centres[i].Y - size / 2);
            }
            said.Text = part >= 1 ? "Wound back." : $"{(int)(part * 100)}% wound";
        }

        void Wind(double degrees)
        {
            if (finished)
                return;
            wound = Math.Clamp(wound + degrees, 0, turns * 360);
            swing.Angle += degrees;
            spins[0].Angle += degrees;
            spins[1].Angle += degrees * 0.7;
            tick += Math.Abs(degrees);
            if (tick >= 60)
            {
                tick = 0;
                Sounds.Play("reel");
            }
            Draw();
            if (wound < turns * 360)
                return;
            finished = true;
            Sounds.Play("case");
            done();
        }

        double? grip = null;
        double Angle(MouseEventArgs e)
        {
            var at = e.GetPosition(body) - centres[0];
            return Math.Atan2(at.Y, at.X) * 180 / Math.PI;
        }
        body.Cursor = Cursors.Hand;
        body.MouseLeftButtonDown += (_, e) =>
        {
            grip = Angle(e);
            body.CaptureMouse();
            e.Handled = true;
        };
        body.MouseMove += (_, e) =>
        {
            if (grip is not { } from)
                return;
            var now = Angle(e);
            var turned = (now - from + 540) % 360 - 180; // the short way round
            grip = now;
            Wind(turned);
        };
        body.MouseLeftButtonUp += (_, _) =>
        {
            grip = null;
            body.ReleaseMouseCapture();
        };

        var quarter = Button("Give it a turn"); // for the keyboard
        quarter.Click += (_, _) => Wind(360);
        Draw();
        var sheet = Sheet(host, "Drag round the left reel to wind the tape back.", body, quarter);
        ((StackPanel)sheet.Children[2]).Children.Insert(0, said);
    }

    // ---- the cloth ----

    /// <summary>A dusty disc and a cloth: rub until it is clean.</summary>
    public static void Wipe(Panel host, FrameworkElement face, bool record, bool dusty, Action done)
    {
        const double size = 460;
        var body = new Grid { Width = size, Height = size, Background = Brushes.Transparent, Cursor = Cursors.Hand };
        body.Children.Add(new Ellipse { Width = size - 20, Height = size - 20, Fill = new VisualBrush(face) });
        body.Children.Add(new Ellipse { Width = record ? 12 : 56, Height = record ? 12 : 56, Fill = Ink(12, 11, 11) });

        var dirt = new Canvas { Width = size, Height = size };
        var random = new Random();
        var specks = new List<(UIElement Part, Point At)>();
        var haze = new List<(Ellipse Part, Point At)>();
        Point Somewhere()
        {
            var angle = random.NextDouble() * Math.PI * 2;
            var out_ = Math.Sqrt(random.NextDouble()) * (size / 2 - 20);
            return new Point(size / 2 + Math.Cos(angle) * out_, size / 2 + Math.Sin(angle) * out_);
        }
        void Drop(FrameworkElement part, Point at)
        {
            Canvas.SetLeft(part, at.X - part.Width / 2);
            Canvas.SetTop(part, at.Y - part.Height / 2);
            dirt.Children.Add(part);
        }
        for (var i = 0; i < (dusty ? 26 : 10); i++) // finger smudges
        {
            var at = Somewhere();
            var smear = new Ellipse { Width = 60 + random.Next(70), Height = 30 + random.Next(40), Fill = new RadialGradientBrush(Color.FromArgb(110, 200, 190, 170), Color.FromArgb(0, 200, 190, 170)) };
            Drop(smear, at);
            haze.Add((smear, at));
        }
        for (var i = 0; i < (dusty ? 520 : 160); i++)
        {
            var at = Somewhere();
            FrameworkElement speck = random.Next(14) == 0
                ? new Line { Width = 24, Height = 24, X1 = 0, Y1 = random.Next(24), X2 = 24, Y2 = random.Next(24), Stroke = Ink(222, 212, 190, 190), StrokeThickness = 1.2 } // a hair
                : new Ellipse { Width = 2 + random.Next(4), Height = 2 + random.Next(4), Fill = Ink(222, 212, 190, (byte)random.Next(130, 230)) };
            Drop(speck, at);
            specks.Add((speck, at));
        }
        body.Children.Add(dirt);

        var cloth = new Border
        {
            Width = 104, Height = 92, CornerRadius = new CornerRadius(30, 14, 34, 18), Background = new LinearGradientBrush(Color.FromRgb(86, 140, 170), Color.FromRgb(56, 98, 128), 60),
            BorderBrush = Ink(255, 255, 255, 60), BorderThickness = new Thickness(2), IsHitTestVisible = false,
        };
        var hand = new TranslateTransform(size - 110, size - 96);
        var over = new Canvas { Width = size, Height = size, Children = { cloth }, IsHitTestVisible = false };
        cloth.RenderTransform = hand;
        body.Children.Add(over);

        var total = specks.Count;
        var said = new TextBlock { Foreground = Ink(0xB8, 0xB0, 0xA0), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0), Text = "Dusty" };
        var finished = false;
        var travelled = 0.0;
        var was = new Point();

        void Clean()
        {
            if (finished)
                return;
            finished = true;
            foreach (var part in dirt.Children.OfType<UIElement>())
                part.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(400)));
            said.Text = "Clean.";
            var gleam = new Ellipse { Width = size - 20, Height = size - 20, IsHitTestVisible = false, Fill = new LinearGradientBrush([new GradientStop(Color.FromArgb(0, 255, 255, 255), 0.4), new GradientStop(Color.FromArgb(150, 255, 255, 255), 0.5), new GradientStop(Color.FromArgb(0, 255, 255, 255), 0.6)], new Point(0, 0), new Point(1, 1)) };
            var across = new TranslateTransform();
            gleam.Fill.RelativeTransform = across;
            body.Children.Add(gleam);
            across.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(-1, 1, TimeSpan.FromMilliseconds(900)) { FillBehavior = FillBehavior.HoldEnd });
            Sounds.Play("tick");
            done();
        }

        void Rub(Point at)
        {
            (hand.X, hand.Y) = (at.X - 52, at.Y - 46);
            travelled += (at - was).Length;
            was = at;
            if (travelled > 90)
            {
                travelled = 0;
                Sounds.Play("cloth");
            }
            if (finished)
                return;
            for (var i = specks.Count - 1; i >= 0; i--)
                if ((specks[i].At - at).Length < 54)
                {
                    dirt.Children.Remove(specks[i].Part);
                    specks.RemoveAt(i);
                }
            foreach (var (smear, centre) in haze)
                if ((centre - at).Length < 70)
                    smear.Opacity *= 0.86;
            said.Text = $"{100 - specks.Count * 100 / total}% clean";
            if (specks.Count <= total / 12)
                Clean();
        }

        body.MouseLeftButtonDown += (_, e) =>
        {
            was = e.GetPosition(body);
            body.CaptureMouse();
            Rub(was);
            e.Handled = true;
        };
        body.MouseMove += (_, e) =>
        {
            if (body.IsMouseCaptured)
                Rub(e.GetPosition(body));
        };
        body.MouseLeftButtonUp += (_, _) => body.ReleaseMouseCapture();

        var all = Button("Wipe it all"); // for the keyboard
        all.Click += (_, _) => Clean();
        var sheet = Sheet(host, "Hold the button down and rub with the cloth.", body, all);
        ((StackPanel)sheet.Children[2]).Children.Insert(0, said);
    }

    // ---- carrying a disc to the player ----

    /// <summary>The disc follows the pointer out of its case. Let go over the bottom of the window, where the player is, and
    /// <paramref name="dropped"/> runs; anywhere else and it goes back.</summary>
    public static void Carry(DependencyObject from, FrameworkElement disc, bool round, Action dropped)
    {
        if (Window.GetWindow(from)?.Content is not Grid root || Mouse.LeftButton != MouseButtonState.Pressed)
            return;
        var over = new Grid { Background = Brushes.Transparent, Cursor = Cursors.Hand };
        Grid.SetColumnSpan(over, Math.Max(1, root.ColumnDefinitions.Count));
        Grid.SetRowSpan(over, Math.Max(1, root.RowDefinitions.Count));
        Panel.SetZIndex(over, 4900);

        var zone = new Border
        {
            Height = 120, VerticalAlignment = VerticalAlignment.Bottom, Background = Ink(232, 168, 73, 40), BorderBrush = Ink(232, 168, 73), BorderThickness = new Thickness(0, 2, 0, 0),
            Child = new TextBlock { Text = "Drop on the player", FontSize = 18, FontWeight = FontWeights.SemiBold, Foreground = Ink(255, 244, 224), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
        };
        var move = new TranslateTransform();
        var grow = new ScaleTransform(1, 1, 90, 90);
        var held = new Shape[] { round ? new Ellipse() : new Rectangle { RadiusX = 12, RadiusY = 12 } }[0];
        (held.Width, held.Height) = (180, 180);
        held.Fill = new VisualBrush(disc);
        held.Stroke = Ink(255, 255, 255, 90);
        held.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 28, ShadowDepth = 14, Direction = 270, Opacity = 0.6 };
        held.RenderTransform = new TransformGroup { Children = { grow, move } };
        var layer = new Canvas { Children = { held } };
        over.Children.Add(zone);
        over.Children.Add(layer);
        root.Children.Add(over);

        void Put(Point at)
        {
            (move.X, move.Y) = (at.X - 90, at.Y - 90);
            var on = at.Y > over.ActualHeight - zone.Height;
            zone.Background = Ink(232, 168, 73, (byte)(on ? 120 : 40));
            grow.ScaleX = grow.ScaleY = on ? 0.6 : 1;
        }
        var finished = false;
        void End(bool drop)
        {
            if (finished)
                return;
            finished = true;
            over.ReleaseMouseCapture();
            root.Children.Remove(over);
            if (!drop)
                return;
            Sounds.Play("case");
            dropped();
        }
        root.UpdateLayout();
        Put(Mouse.GetPosition(over));
        over.MouseMove += (_, e) => Put(e.GetPosition(over));
        over.MouseLeftButtonUp += (_, e) => End(e.GetPosition(over).Y > over.ActualHeight - zone.Height);
        over.LostMouseCapture += (_, _) => End(false);
        over.CaptureMouse();
    }
}
