using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace DiscusDesktop.App;

/// <summary>One photo of several things: a box is dragged around each in turn, and each gets its own cut of it.</summary>
internal sealed class CutWindow : Window
{
    private readonly Image _image = new() { Stretch = Stretch.Uniform };
    private readonly Canvas _over = new() { Background = Brushes.Transparent, Cursor = Cursors.Cross };
    private readonly Rectangle _box = new() { Stroke = Brushes.White, StrokeThickness = 2, Fill = new SolidColorBrush(Color.FromArgb(50, 255, 255, 255)) };
    private readonly TextBlock _ask = new() { Margin = new Thickness(0, 0, 0, 10), TextWrapping = TextWrapping.Wrap };
    private readonly IReadOnlyList<string> _names;
    private readonly BitmapImage _photo = new();
    private readonly Button _use;
    private Point? _from;
    private int _at;

    /// <summary>A JPEG for each name, null for one that was skipped.</summary>
    public byte[]?[] Results { get; }

    /// <summary>With no names given: what was boxed and named, to be added.</summary>
    public List<(string Name, byte[] Jpeg)> Named { get; } = [];
    private readonly TextBox _name = new() { Width = 240, VerticalAlignment = VerticalAlignment.Center };
    private bool Naming => _names.Count == 0;

    public CutWindow(string path, IReadOnlyList<string> names)
    {
        _names = names;
        Results = new byte[]?[names.Count];
        (Title, Width, Height, WindowStartupLocation, ShowInTaskbar) = ("Cut out each", 900, 700, WindowStartupLocation.CenterOwner, false);
        SetResourceReference(BackgroundProperty, "BackdropBrush");
        SetResourceReference(ForegroundProperty, "TextFg");
        SetResourceReference(FontFamilyProperty, "UiFont");

        _photo.BeginInit();
        _photo.CacheOption = BitmapCacheOption.OnLoad;
        _photo.UriSource = new Uri(path);
        _photo.EndInit();
        _image.Source = _photo;

        var picture = new Grid { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        picture.Children.Add(_image);
        picture.Children.Add(_over);
        _over.MouseLeftButtonDown += (_, e) =>
        {
            _from = e.GetPosition(_over);
            _over.CaptureMouse();
            if (!_over.Children.Contains(_box))
                _over.Children.Add(_box);
            Drag(_from.Value);
        };
        _over.MouseMove += (_, e) =>
        {
            if (_over.IsMouseCaptured)
                Drag(e.GetPosition(_over));
        };
        _over.MouseLeftButtonUp += (_, _) =>
        {
            _over.ReleaseMouseCapture();
            _use!.IsEnabled = _box.Width >= 12 && _box.Height >= 12;
        };

        var row = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
        Button Add(string text, Action click)
        {
            var button = new Button { Content = text, Margin = new Thickness(8, 0, 0, 0) };
            button.SetResourceReference(StyleProperty, "Btn");
            button.Click += (_, _) => click();
            row.Children.Add(button);
            return button;
        }
        if (Naming)
        {
            System.Windows.Automation.AutomationProperties.SetName(_name, "Name of the thing in the box");
            row.Children.Add(new TextBlock { Text = "Name", Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center });
            row.Children.Add(_name);
        }
        _use = Add(Naming ? "Add it" : "Use this box", Use);
        _use.IsDefault = true;
        if (!Naming)
            Add("Skip", Next);
        Add(Naming ? "Done" : "Stop here", () => DialogResult = true).IsCancel = true;

        var page = new DockPanel { Margin = new Thickness(20) };
        DockPanel.SetDock(_ask, Dock.Top);
        DockPanel.SetDock(row, Dock.Bottom);
        page.Children.Add(_ask);
        page.Children.Add(row);
        page.Children.Add(picture);
        Content = page;
        Ask();
    }

    private void Drag(Point to)
    {
        var (x, y) = (Math.Clamp(to.X, 0, _over.ActualWidth), Math.Clamp(to.Y, 0, _over.ActualHeight));
        var from = _from!.Value;
        Canvas.SetLeft(_box, Math.Min(x, from.X));
        Canvas.SetTop(_box, Math.Min(y, from.Y));
        (_box.Width, _box.Height) = (Math.Abs(x - from.X), Math.Abs(y - from.Y));
    }

    private void Ask()
    {
        _ask.Text = Naming
            ? "Drag a box around one thing, type its name and press Add it. Then the next one. Press Done at the end."
                + (Named.Count > 0 ? $"  Added: {string.Join(", ", Named.Select(n => n.Name))}." : "")
            : $"Drag a box around: {_names[_at]}  ({_at + 1} of {_names.Count})";
        _over.Children.Remove(_box);
        _use.IsEnabled = false;
    }

    private void Use()
    {
        var scale = _photo.PixelWidth / _over.ActualWidth;
        var left = (int)(Canvas.GetLeft(_box) * scale);
        var top = (int)(Canvas.GetTop(_box) * scale);
        var wide = Math.Min((int)(_box.Width * scale), _photo.PixelWidth - left);
        var high = Math.Min((int)(_box.Height * scale), _photo.PixelHeight - top);
        if (wide < 1 || high < 1 || Naming && _name.Text.Trim().Length == 0)
        {
            if (Naming)
                _name.Focus();
            return;
        }
        var piece = new CroppedBitmap(_photo, new Int32Rect(left, top, wide, high));
        Moments.Snip(_over, piece, new Rect(Canvas.GetLeft(_box), Canvas.GetTop(_box), _box.Width, _box.Height));
        var encoder = new JpegBitmapEncoder { QualityLevel = 90 };
        encoder.Frames.Add(BitmapFrame.Create(piece));
        using var bytes = new MemoryStream();
        encoder.Save(bytes);
        if (Naming)
        {
            Named.Add((_name.Text.Trim(), bytes.ToArray()));
            _name.Clear();
            Ask();
            return;
        }
        Results[_at] = bytes.ToArray();
        Next();
    }

    private void Next()
    {
        if (++_at < _names.Count)
            Ask();
        else
            DialogResult = true;
    }
}
