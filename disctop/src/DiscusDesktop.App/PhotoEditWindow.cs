using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DiscusDesktop.Core;

namespace DiscusDesktop.App;

/// <summary>A small photo editor: filters, adjustments, crop, straighten, turn and flip. Nothing is written over:
/// it hands back a new JPEG without metadata, or saves a copy.</summary>
internal sealed partial class PhotoEditWindow : Window
{
    private const int PreviewSize = 900, MostSize = 4000;

    private static readonly (string Name, double Ratio)[] Shapes =
        [("As it is", 0), ("Square", 1), ("4:3", 4.0 / 3), ("3:4", 3.0 / 4), ("16:9", 16.0 / 9), ("2:3", 2.0 / 3)];

    private readonly Image _image = new() { Stretch = Stretch.Uniform, Margin = new Thickness(12) };
    private readonly ComboBox _filter = new(), _shape = new(), _effect = new(), _inks = new();
    private readonly Slider _amount = Bar(0, 1, 1), _size = Bar(0, 1, 0.3), _angle = Bar(-90, 90, 0);
    private readonly Slider _strength = Bar(0, 1, 1), _straighten = Bar(-15, 15, 0), _zoom = Bar(0, 0.8, 0), _across = Bar(-1, 1, 0), _down = Bar(-1, 1, 0);
    private readonly List<(Slider Slider, Func<PhotoLook, double, PhotoLook> Set)> _adjust = [];
    private readonly TextBlock _said = new() { TextWrapping = TextWrapping.Wrap };
    private readonly int _longest;
    private BitmapSource? _source, _small;
    private int _turns;
    private bool _flipped, _busy, _again, _setting;

    /// <summary>What was made, when <paramref name="use"/> was pressed.</summary>
    public byte[]? Result { get; private set; }

    /// <param name="use">The words on the button that hands the picture back; null to offer only saving a copy.</param>
    public PhotoEditWindow(string? path, string? use = null, int longest = MostSize)
    {
        _longest = longest;
        Title = "Photo editor";
        (Width, Height, MinWidth, MinHeight) = (1040, 680, 760, 520);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FontSize = 13;
        SetResourceReference(BackgroundProperty, "BackdropBrush");
        SetResourceReference(ForegroundProperty, "TextFg");
        SetResourceReference(FontFamilyProperty, "UiFont");
        SourceInitialized += (_, _) => ThemeManager.ApplyTitleBar(this);

        var side = new StackPanel { Margin = new Thickness(0, 12, 16, 12) };
        void Head(string words) => side.Children.Add(new TextBlock { Text = words, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 10, 0, 4) });
        void Row(string words, FrameworkElement control)
        {
            var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
            var name = new TextBlock { Text = words, Width = 84, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(name, Dock.Left);
            row.Children.Add(name);
            row.Children.Add(control);
            System.Windows.Automation.AutomationProperties.SetName(control, words);
            side.Children.Add(row);
        }
        WrapPanel Buttons(params (string Words, Action Do)[] buttons)
        {
            var panel = new WrapPanel();
            foreach (var (words, act) in buttons)
            {
                var button = new Button { Content = words, Margin = new Thickness(0, 0, 8, 8) };
                button.SetResourceReference(StyleProperty, "Btn");
                button.Click += (_, _) => act();
                panel.Children.Add(button);
            }
            side.Children.Add(panel);
            return panel;
        }

        Head("Filter");
        _filter.ItemsSource = PhotoLook.Filters.Select(f => f.Name).ToList();
        _filter.SelectedIndex = 0;
        _filter.SelectionChanged += (_, _) => Draw();
        Row("Look", _filter);
        Row("Strength", _strength);
        Head("Effect");
        _effect.ItemsSource = PhotoEffect.All.Select(x => x.Name).ToList();
        _effect.SelectedIndex = 0;
        _effect.SelectionChanged += (_, _) => { EffectControls(); Draw(); };
        _inks.ItemsSource = PhotoEffect.Palettes.Select(x => x.Name).ToList();
        _inks.SelectedIndex = 0;
        _inks.SelectionChanged += (_, _) => Draw();
        Row("Style", _effect);
        Row("Amount", _amount);
        Row("Size", _size);
        Row("Angle", _angle);
        Row("Colours", _inks);
        foreach (var slider in new[] { _amount, _size, _angle })
            slider.ValueChanged += (_, _) => Draw();
        EffectControls();
        Head("Crop and turn");
        _shape.ItemsSource = Shapes.Select(s => s.Name).ToList();
        _shape.SelectedIndex = 0;
        _shape.SelectionChanged += (_, _) => Draw();
        Row("Shape", _shape);
        Row("Zoom in", _zoom);
        Row("Left, right", _across);
        Row("Up, down", _down);
        Row("Straighten", _straighten);
        Buttons(("Turn", () => { _turns = (_turns + 1) % 4; Draw(); }), ("Flip", () => { _flipped = !_flipped; Draw(); }));
        Head("Adjust");
        void Adjust(string words, double least, Func<PhotoLook, double, PhotoLook> set)
        {
            var slider = Bar(least, 1, 0);
            slider.ValueChanged += (_, _) => Draw();
            _adjust.Add((slider, set));
            Row(words, slider);
        }
        Adjust("Exposure", -1, (l, v) => l with { Exposure = v });
        Adjust("Contrast", -1, (l, v) => l with { Contrast = v });
        Adjust("Saturation", -1, (l, v) => l with { Saturation = v });
        Adjust("Warmth", -1, (l, v) => l with { Warmth = v });
        Adjust("Highlights", -1, (l, v) => l with { Highlights = v });
        Adjust("Shadows", -1, (l, v) => l with { Shadows = v });
        Adjust("Fade", 0, (l, v) => l with { Fade = v });
        Adjust("Vignette", 0, (l, v) => l with { Vignette = v });
        Adjust("Grain", 0, (l, v) => l with { Grain = v });
        Adjust("Sharpen", 0, (l, v) => l with { Sharpen = v });
        Adjust("Blur", 0, (l, v) => l with { Blur = v });
        foreach (var slider in new[] { _strength, _straighten, _zoom, _across, _down })
            slider.ValueChanged += (_, _) => Draw();

        var bottom = new StackPanel { Margin = new Thickness(0, 0, 16, 12) };
        var actions = new WrapPanel();
        void Action(string words, Action act)
        {
            var button = new Button { Content = words, Margin = new Thickness(0, 0, 8, 8) };
            button.SetResourceReference(StyleProperty, "Btn");
            button.Click += (_, _) => act();
            actions.Children.Add(button);
        }
        if (use is not null)
            Action(use, async () =>
            {
                actions.IsEnabled = false; // one press
                var jpeg = await Make();
                actions.IsEnabled = true;
                if (jpeg is null || !IsVisible) // closed meanwhile
                    return;
                Result = jpeg;
                DialogResult = true;
            });
        Action("Save a copy...", SaveCopy);
        Action("Open...", Pick);
        Action("Reset", Reset);
        bottom.Children.Add(actions);
        bottom.Children.Add(_said);

        var right = new DockPanel { Width = 300 };
        DockPanel.SetDock(bottom, Dock.Bottom);
        right.Children.Add(bottom);
        right.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = side, Padding = new Thickness(0, 0, 8, 0) });
        var all = new DockPanel();
        DockPanel.SetDock(right, Dock.Right);
        all.Children.Add(right);
        all.Children.Add(_image);
        Content = all;

        if (path is not null)
            Open(path);
        else
            _said.Text = "Open a picture to start.";
    }

    // only the controls the picked effect listens to can be moved
    private void EffectControls()
    {
        var kind = PhotoEffect.All[Math.Max(0, _effect.SelectedIndex)];
        (_amount.IsEnabled, _size.IsEnabled, _angle.IsEnabled, _inks.IsEnabled) = (_effect.SelectedIndex > 0, kind.Size, kind.Angle, kind.Inks);
    }

    private PhotoEffect Effect() =>
        new(PhotoEffect.All[Math.Max(0, _effect.SelectedIndex)].Name, _amount.Value, _size.Value, _angle.Value, _inks.SelectedIndex);

    private static Slider Bar(double least, double most, double value)
    {
        var slider = new Slider { Minimum = least, Maximum = most, Value = value, SmallChange = (most - least) / 40, LargeChange = (most - least) / 10 };
        slider.SetResourceReference(StyleProperty, "Bar");
        return slider;
    }

    private void Open(string path)
    {
        if (DiaryPictures.Shrink(path, MostSize) is not { } jpeg) // upright, whatever the camera said
        {
            _said.Text = $"{Path.GetFileName(path)} is not a picture this PC can read.";
            return;
        }
        using var data = new MemoryStream(jpeg);
        _source = BitmapFrame.Create(data, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        _source.Freeze();
        _small = Scaled(_source, PreviewSize);
        Reset();
    }

    private void Reset()
    {
        _setting = true;
        (_turns, _flipped, _filter.SelectedIndex, _shape.SelectedIndex) = (0, false, 0, 0);
        (_strength.Value, _straighten.Value, _zoom.Value, _across.Value, _down.Value) = (1, 0, 0, 0, 0);
        (_effect.SelectedIndex, _inks.SelectedIndex, _amount.Value, _size.Value, _angle.Value) = (0, 0, 1, 0.3, 0);
        foreach (var (slider, _) in _adjust)
            slider.Value = 0;
        _setting = false;
        _said.Text = "";
        Draw();
    }

    private static BitmapSource Scaled(BitmapSource picture, int longest)
    {
        var scale = Math.Min(1.0, (double)longest / Math.Max(picture.PixelWidth, picture.PixelHeight));
        BitmapSource result = scale < 1 ? new TransformedBitmap(picture, new ScaleTransform(scale, scale)) : picture;
        result.Freeze();
        return result;
    }

    // crop and turn are drawn by WPF, on the window's thread; the colours are worked out off it
    private (byte[] Pixels, int Width, int Height) Shaped(BitmapSource picture)
    {
        var turned = new TransformGroup();
        turned.Children.Add(new ScaleTransform(_flipped ? -1 : 1, 1));
        turned.Children.Add(new RotateTransform(_turns * 90));
        BitmapSource from = new TransformedBitmap(picture, turned);
        double w = from.PixelWidth, h = from.PixelHeight;
        var ratio = Shapes[Math.Max(0, _shape.SelectedIndex)].Ratio;
        var (cw, ch) = ratio == 0 ? (w, h) : w / h > ratio ? (h * ratio, h) : (w, w / ratio);
        // a tilted picture is enlarged until no corner is empty
        var angle = Math.Abs(_straighten.Value) * Math.PI / 180;
        var cover = Math.Cos(angle) + Math.Sin(angle) * Math.Max(w / h, h / w);
        var (vw, vh) = (cw * (1 - _zoom.Value), ch * (1 - _zoom.Value));
        var (width, height) = (Math.Max(1, (int)Math.Round(vw)), Math.Max(1, (int)Math.Round(vh)));
        var cx = w / 2 + _across.Value * (w - vw) / 2;
        var cy = h / 2 + _down.Value * (h - vh) / 2;
        var drawn = new DrawingVisual();
        using (var dc = drawn.RenderOpen())
        {
            dc.PushTransform(new TranslateTransform(width / 2.0 - cx, height / 2.0 - cy));
            dc.PushTransform(new RotateTransform(_straighten.Value, w / 2, h / 2));
            dc.PushTransform(new ScaleTransform(cover, cover, w / 2, h / 2));
            dc.DrawImage(from, new Rect(0, 0, w, h));
        }
        var flat = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        flat.Render(drawn);
        var pixels = new byte[width * height * 4];
        flat.CopyPixels(pixels, width * 4, 0);
        return (pixels, width, height);
    }

    private PhotoLook Look()
    {
        var own = _adjust.Aggregate(new PhotoLook(), (look, a) => a.Set(look, a.Slider.Value));
        return PhotoLook.Filters[Math.Max(0, _filter.SelectedIndex)].Look.Over(own, _strength.Value);
    }

    private static BitmapSource Picture(byte[] pixels, int width, int height)
    {
        var picture = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);
        picture.Freeze();
        return picture;
    }

    // one preview at a time; changes made meanwhile are drawn once, after it
    private async void Draw()
    {
        if (_setting || _small is null)
            return;
        if (_busy)
        {
            _again = true;
            return;
        }
        _busy = true;
        do
        {
            _again = false;
            var (pixels, width, height) = Shaped(_small);
            var (look, effect) = (Look(), Effect());
            _image.Source = Picture(await Task.Run(() => effect.Apply(look.Apply(pixels, width, height), width, height)), width, height);
        }
        while (_again);
        _busy = false;
    }

    private async Task<byte[]?> Make()
    {
        if (_source is null)
            return null;
        try
        {
            var (pixels, width, height) = Shaped(Scaled(_source, _longest));
            var (look, effect) = (Look(), Effect());
            var done = await Task.Run(() => effect.Apply(look.Apply(pixels, width, height), width, height));
            var jpeg = new JpegBitmapEncoder { QualityLevel = 90 };
            jpeg.Frames.Add(BitmapFrame.Create(new FormatConvertedBitmap(Picture(done, width, height), PixelFormats.Bgr24, null, 0)));
            using var made = new MemoryStream();
            jpeg.Save(made);
            return made.ToArray();
        }
        catch (OutOfMemoryException)
        {
            _said.Text = "There is not enough memory for a picture this size.";
            return null;
        }
    }

    private void Pick()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Title = "Open a picture", Filter = "Pictures|*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.tif;*.tiff;*.webp;*.heic|All files|*.*" };
        if (dialog.ShowDialog(this) == true)
            Open(dialog.FileName);
    }

    private async void SaveCopy()
    {
        if (await Make() is not { } jpeg)
            return;
        var dialog = new Microsoft.Win32.SaveFileDialog { Filter = "JPEG picture (*.jpg)|*.jpg", FileName = "Edited picture.jpg", OverwritePrompt = true };
        if (dialog.ShowDialog(this) != true)
            return;
        try
        {
            File.WriteAllBytes(dialog.FileName, jpeg);
            _said.Text = $"Saved to {dialog.FileName}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _said.Text = $"Could not save: {ex.Message}";
        }
    }
}
#if DEBUG

internal sealed partial class PhotoEditWindow
{
    internal async Task<bool> SmokeAsync()
    {
        _filter.SelectedIndex = PhotoLook.Filters.Count - 3; // Glitch
        (_straighten.Value, _shape.SelectedIndex) = (7, 1);
        _effect.SelectedIndex = 1; // halftone
        return await Make() is { Length: > 0 };
    }
}
#endif
