using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using DiscusDesktop.Core;

namespace DiscusDesktop.App;

/// <summary>Squares up a photo from four clicked corners, or paints out its background.</summary>
internal sealed class FixWindow : Window
{
    private readonly Image _image = new() { Stretch = Stretch.Uniform };
    private readonly Canvas _over = new() { Background = Brushes.Transparent };
    private readonly Polyline _line = new() { Stroke = Brushes.White, StrokeThickness = 2 };
    private readonly List<Point> _corners = [];
    private readonly byte[] _pixels;
    private readonly int _width, _height;
    private (byte[] Pixels, int Width, int Height)? _done;

    public byte[]? Result { get; private set; }

    public FixWindow(string path, bool background)
    {
        (Title, Width, Height, WindowStartupLocation, ShowInTaskbar) =
            (background ? "Remove background" : "Straighten photo", 900, 700, WindowStartupLocation.CenterOwner, false);
        SetResourceReference(BackgroundProperty, "BackdropBrush");
        SetResourceReference(ForegroundProperty, "TextFg");
        SetResourceReference(FontFamilyProperty, "UiFont");

        var photo = new BitmapImage();
        photo.BeginInit();
        photo.CacheOption = BitmapCacheOption.OnLoad;
        photo.UriSource = new Uri(path);
        photo.EndInit();
        var plain = new FormatConvertedBitmap(photo, PixelFormats.Bgra32, null, 0);
        (_width, _height) = (plain.PixelWidth, plain.PixelHeight);
        _pixels = new byte[_width * _height * 4];
        plain.CopyPixels(_pixels, _width * 4, 0);
        _image.Source = photo;

        var ask = new TextBlock
        {
            Text = background ? "Move the slider until only the thing is left. This works on a fairly plain background."
                : "Click the four corners of the thing: top left, top right, bottom right, bottom left.",
            Margin = new Thickness(0, 0, 0, 10), TextWrapping = TextWrapping.Wrap,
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

        var picture = new Grid { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        picture.Children.Add(_image);
        Slider? slider = null;
        Button use = null!;
        if (background)
        {
            slider = new Slider { Minimum = 4, Maximum = 120, Value = 30, Width = 260, VerticalAlignment = VerticalAlignment.Center };
            System.Windows.Automation.AutomationProperties.SetName(slider, "How much counts as background");
            row.Children.Add(slider);
        }
        else
        {
            picture.Children.Add(_over);
            _over.Children.Add(_line);
            _over.MouseLeftButtonDown += (_, e) =>
            {
                if (_corners.Count == 4)
                    return;
                _corners.Add(e.GetPosition(_over));
                _line.Points = [.. _corners];
                if (_corners.Count < 4)
                    return;
                _line.Points.Add(_corners[0]);
                var scale = _width / _over.ActualWidth;
                _done = PictureTools.Straighten(_pixels, _width, _height, [.. _corners.Select(c => (c.X * scale, c.Y * scale))]);
                Show_();
                _over.Visibility = Visibility.Collapsed;
                use.IsEnabled = true;
            };
            Add("Start again", () =>
            {
                _corners.Clear();
                _line.Points = [];
                _done = null;
                _image.Source = photo;
                _over.Visibility = Visibility.Visible;
                use.IsEnabled = false;
            });
        }
        use = Add("Use this", () =>
        {
            var (pixels, width, height) = _done!.Value;
            var encoder = new JpegBitmapEncoder { QualityLevel = 90 };
            encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4)));
            using var bytes = new MemoryStream();
            encoder.Save(bytes);
            Result = bytes.ToArray();
            DialogResult = true;
        });
        Add("Cancel", () => { }).IsCancel = true;
        use.IsEnabled = false;
        if (slider is not null)
        {
            var waiting = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
            void Clear()
            {
                // the colour behind a whole item on the shelf, so that it stands free there
                _done = (PictureTools.ClearBackground(_pixels, _width, _height, (int)slider.Value, (0xF6, 0xF5, 0xF2)), _width, _height);
                Show_();
                use.IsEnabled = true;
            }
            waiting.Tick += (_, _) =>
            {
                waiting.Stop();
                Clear();
            };
            slider.ValueChanged += (_, _) =>
            {
                waiting.Stop();
                waiting.Start();
            };
            Loaded += (_, _) => Clear();
        }

        var page = new DockPanel { Margin = new Thickness(20) };
        DockPanel.SetDock(ask, Dock.Top);
        DockPanel.SetDock(row, Dock.Bottom);
        page.Children.Add(ask);
        page.Children.Add(row);
        page.Children.Add(picture);
        Content = page;
    }

    private void Show_()
    {
        var (pixels, width, height) = _done!.Value;
        _image.Source = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);
    }
}
