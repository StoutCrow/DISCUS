using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DiscusDesktop.Core;

namespace DiscusDesktop.App;

/// <summary>A small photo editor: filters (the person's own too), adjustments, curve, colour bands, stacked effects,
/// crop, a brush to limit where they show, words and shapes. Nothing is written over: it hands back a new JPEG
/// without metadata, or saves a copy.</summary>
internal sealed partial class PhotoEditWindow : Window
{
    private const int PreviewSize = 900, MostSize = 4000, Steps = 100;

    private static readonly (string Name, double Ratio)[] Shapes =
        [("As it is", 0), ("Square", 1), ("4:3", 4.0 / 3), ("3:4", 3.0 / 4), ("16:9", 16.0 / 9), ("2:3", 2.0 / 3)];

    private static readonly (string Name, string Path)[] Stickers =
    [
        ("Star", "M50,0 L61,35 98,35 68,57 79,91 50,70 21,91 32,57 2,35 39,35 Z"),
        ("Heart", "M50,90 C-20,45 10,-5 50,25 C90,-5 120,45 50,90 Z"),
        ("Circle", "M50,0 A50,50 0 1 1 49.9,0 Z M50,10 A40,40 0 1 0 50.1,10 Z"),
        ("Arrow", "M0,38 L60,38 60,15 100,50 60,85 60,62 0,62 Z"),
        ("Sparkle", "M50,0 C55,35 65,45 100,50 C65,55 55,65 50,100 C45,65 35,55 0,50 C35,45 45,35 50,0 Z"),
        ("Bubble", "M5,5 L95,5 95,70 45,70 20,95 25,70 5,70 Z"),
        ("Triangle", "M50,0 L100,92 0,92 Z"),
        ("Square", "M0,0 L100,0 100,100 0,100 Z M10,10 L10,90 90,90 90,10 Z"),
        ("Lightning", "M58,0 L18,56 46,56 38,100 82,40 52,40 Z"),
        ("Note", "M38,8 L90,0 90,70 A16,13 0 1 1 78,58 L78,18 50,23 50,82 A16,13 0 1 1 38,70 Z"),
        ("Disc", "M50,0 A50,50 0 1 1 49.9,0 Z M50,38 A12,12 0 1 0 50.1,38 Z"),
        ("Moon", "M60,0 A50,50 0 1 0 100,70 A40,40 0 0 1 60,0 Z"),
        ("Tick", "M0,55 L14,41 36,63 86,13 100,27 36,91 Z"),
        ("Cross", "M14,0 L50,36 86,0 100,14 64,50 100,86 86,100 50,64 14,100 0,86 36,50 0,14 Z"),
    ];

    private static readonly string[] Fonts = ["Segoe UI", "Georgia", "Times New Roman", "Courier New", "Impact", "Comic Sans MS", "Segoe Script", "Consolas"];

    private static readonly int[] Swatches =
        [0x101010, 0x707070, 0xF2F0EA, 0xFFFFFF, 0xC62828, 0xE8483C, 0xF08A24, 0xFFD27A, 0x4F7D4A, 0x0F2A1D, 0x009688, 0x073B4C, 0x1D3F8F, 0x3D7BD9, 0x2B1340, 0x8E44AD];

    private readonly Image _image = new() { Stretch = Stretch.Uniform, Margin = new Thickness(12), Focusable = false };
    private readonly TextBlock _said = new() { TextWrapping = TextWrapping.Wrap };
    private readonly ComboBox _filter = new(), _effect = new(), _band = new(), _shape = new(), _area = new(), _mark = new(), _font = new();
    private readonly CheckBox _erase = new() { Content = "Erase paint", Margin = new Thickness(0, 4, 0, 4) };
    private readonly Canvas _curve = new() { Width = 260, Height = 160, Background = Brushes.Transparent, Margin = new Thickness(0, 0, 0, 8), Cursor = Cursors.Hand };
    private int _curvePoint = -1;
    private readonly ListBox _layers = new() { MaxHeight = 90 };
    private readonly TextBox _name = new(), _words = new() { Text = "Your words" };
    private readonly List<Action> _show = []; // each puts one control where the edit says
    private readonly Dictionary<string, (RadioButton Tab, StackPanel Page)> _tabs = [];
    private readonly Stack<PhotoEdit> _undo = new();
    private readonly Stack<PhotoEdit> _redo = new();
    private readonly PhotoFilterStore _own = new(App.SettingsDir);
    private readonly int _longest;

    private PhotoEdit _edit = new();
    private BitmapSource? _source, _small;
    private (object? Key, long At) _last;
    private int _layer, _bandPicked, _picked = -1, _ink, _inkSlot = 2, _previewWidth, _previewHeight;
    private double _brush = 0.08;
    private object? _stroke;
    private bool _busy, _again, _setting, _before, _dragging;

    /// <summary>What was made, when <paramref name="use"/> was pressed.</summary>
    public byte[]? Result { get; private set; }

    /// <param name="use">The words on the button that hands the picture back; null to offer only saving a copy.</param>
    public PhotoEditWindow(string? path, string? use = null, int longest = MostSize)
    {
        _longest = longest;
        Title = "Photo editor";
        (Width, Height, MinWidth, MinHeight) = (1100, 700, 800, 560);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FontSize = 13;
        SetResourceReference(BackgroundProperty, "BackdropBrush");
        SetResourceReference(ForegroundProperty, "TextFg");
        SetResourceReference(FontFamilyProperty, "UiFont");
        SourceInitialized += (_, _) => ThemeManager.ApplyTitleBar(this);

        var tabs = new WrapPanel { Margin = new Thickness(0, 12, 16, 6) };
        var pages = new Grid();
        StackPanel Page(string name)
        {
            var page = new StackPanel { Margin = new Thickness(0, 4, 16, 8), Visibility = Visibility.Collapsed };
            var tab = new RadioButton { Content = name, Margin = new Thickness(0, 0, 2, 2) };
            tab.SetResourceReference(StyleProperty, "Segment");
            tab.GroupName = "PhotoTool";
            tab.Checked += (_, _) => page.Visibility = Visibility.Visible;
            tab.Unchecked += (_, _) => page.Visibility = Visibility.Collapsed;
            tabs.Children.Add(tab);
            pages.Children.Add(page);
            _tabs[name] = (tab, page);
            return page;
        }

        var filterPage = Page("Filter");
        Row(filterPage, "Look", _filter);
        Slide(filterPage, "Strength", 0, 1, e => e.Strength, (e, v) => e with { Strength = v });
        Head(filterPage, "Save as my filter");
        Row(filterPage, "Name", _name);
        Buttons(filterPage, ("Save", SaveFilter), ("Delete", DeleteFilter));
        FillFilters("Original");
        _filter.SelectionChanged += (_, _) => PickFilter();

        var adjust = Page("Adjust");
        void Own(string words, double least, Func<PhotoLook, double> get, Func<PhotoLook, double, PhotoLook> set) =>
            Slide(adjust, words, least, 1, e => get(e.Own), (e, v) => e with { Own = set(e.Own, v) });
        Own("Exposure", -1, l => l.Exposure, (l, v) => l with { Exposure = v });
        Own("Contrast", -1, l => l.Contrast, (l, v) => l with { Contrast = v });
        Own("Saturation", -1, l => l.Saturation, (l, v) => l with { Saturation = v });
        Own("Warmth", -1, l => l.Warmth, (l, v) => l with { Warmth = v });
        Own("Highlights", -1, l => l.Highlights, (l, v) => l with { Highlights = v });
        Own("Shadows", -1, l => l.Shadows, (l, v) => l with { Shadows = v });
        Own("Fade", 0, l => l.Fade, (l, v) => l with { Fade = v });
        Own("Vignette", 0, l => l.Vignette, (l, v) => l with { Vignette = v });
        Own("Grain", 0, l => l.Grain, (l, v) => l with { Grain = v });
        Own("Sharpen", 0, l => l.Sharpen, (l, v) => l with { Sharpen = v });
        Own("Blur", 0, l => l.Blur, (l, v) => l with { Blur = v });
        Own("Black, white", 0, l => l.Mono, (l, v) => l with { Mono = v });
        Own("Sepia", 0, l => l.Sepia, (l, v) => l with { Sepia = v });
        Own("Duotone", 0, l => l.Duotone, (l, v) => l with { Duotone = v });
        Own("Posterize", 0, l => l.Posterize, (l, v) => l with { Posterize = v });
        Own("Pixelate", 0, l => l.Pixelate, (l, v) => l with { Pixelate = v });
        Own("Colour split", 0, l => l.Shift, (l, v) => l with { Shift = v });

        var curves = Page("Curve");
        Head(curves, "Curve: drag the points");
        BuildCurve(curves);
        string[] points = ["Blacks", "Darks", "Middle", "Lights", "Whites"];
        for (var i = 0; i < points.Length; i++)
        {
            var at = i;
            Slide(curves, points[i], 0, 1, e => e.Curve[at], (e, v) => e with { Curve = Replaced(e.Curve, at, v) });
        }
        Head(curves, "One colour at a time");
        _band.ItemsSource = PhotoEdit.BandNames;
        _band.SelectedIndex = 0;
        _band.SelectionChanged += (_, _) => { _bandPicked = _band.SelectedIndex; _last = default; Show(); };
        Row(curves, "Colour", _band);
        void Band(string words, Func<PhotoBand, double> get, Func<PhotoBand, double, PhotoBand> set) =>
            Slide(curves, words, -1, 1, e => get(e.Bands[_bandPicked]), (e, v) => e with { Bands = Replaced(e.Bands, _bandPicked, set(e.Bands[_bandPicked], v)) });
        Band("Hue", b => b.Hue, (b, v) => b with { Hue = v });
        Band("Saturation", b => b.Saturation, (b, v) => b with { Saturation = v });
        Band("Brightness", b => b.Light, (b, v) => b with { Light = v });

        BuildEffects(Page("Effect"));

        var crop = Page("Crop");
        _shape.ItemsSource = Shapes.Select(s => s.Name).ToList();
        _shape.SelectionChanged += (_, _) => { if (!_setting) Change(_edit with { Shape = _shape.SelectedIndex }); };
        _show.Add(() => _shape.SelectedIndex = _edit.Shape);
        Row(crop, "Shape", _shape);
        Slide(crop, "Zoom in", 0, 0.8, e => e.Zoom, (e, v) => e with { Zoom = v });
        Slide(crop, "Left, right", -1, 1, e => e.Across, (e, v) => e with { Across = v });
        Slide(crop, "Up, down", -1, 1, e => e.Down, (e, v) => e with { Down = v });
        Slide(crop, "Straighten", -15, 15, e => e.Straighten, (e, v) => e with { Straighten = v });
        Buttons(crop, ("Turn", () => Change(_edit with { Turns = (_edit.Turns + 1) % 4 })), ("Flip", () => Change(_edit with { Flipped = !_edit.Flipped })));

        var area = Page("Area");
        _area.ItemsSource = new[] { "Everywhere", "Only where painted", "All but where painted" };
        _area.SelectionChanged += (_, _) => { if (!_setting) Change(_edit with { Area = _area.SelectedIndex }); };
        _show.Add(() => _area.SelectedIndex = _edit.Area);
        Row(area, "Changes show", _area);
        var brush = Bar(0.01, 0.3, _brush);
        brush.ValueChanged += (_, e) => _brush = e.NewValue;
        Row(area, "Brush size", brush);
        area.Children.Add(_erase);
        Slide(area, "Soft edge", 0, 1, e => e.Soft, (e, v) => e with { Soft = v });
        Buttons(area, ("Clear paint", () => Change(_edit with { Strokes = [] })));
        Note(area, "Pick where the changes show, then drag on the picture.");

        BuildMarks(Page("Text"));

        var bottom = new StackPanel { Margin = new Thickness(0, 0, 16, 12) };
        var actions = new WrapPanel();
        if (use is not null)
            actions.Children.Add(Button(use, async () =>
            {
                actions.IsEnabled = false; // one press
                var jpeg = await Make();
                actions.IsEnabled = true;
                if (jpeg is null || !IsVisible) // closed meanwhile
                    return;
                Result = jpeg;
                DialogResult = true;
            }));
        actions.Children.Add(Button("Save a copy...", SaveCopy));
        actions.Children.Add(Button("Open...", Pick));
        bottom.Children.Add(actions);
        var history = new WrapPanel();
        history.Children.Add(Button("Undo", () => Step(_undo, _redo)));
        history.Children.Add(Button("Redo", () => Step(_redo, _undo)));
        var before = Button("Hold for before", () => { });
        before.PreviewMouseLeftButtonDown += (_, _) => { _before = true; Draw(); };
        before.PreviewMouseLeftButtonUp += (_, _) => { _before = false; Draw(); };
        before.LostMouseCapture += (_, _) => { _before = false; Draw(); };
        before.PreviewKeyDown += (_, e) => { if (e.Key == Key.Space) { _before = true; Draw(); } };
        before.PreviewKeyUp += (_, e) => { if (e.Key == Key.Space) { _before = false; Draw(); } };
        history.Children.Add(before);
        history.Children.Add(Button("Reset", () => Change(new PhotoEdit())));
        bottom.Children.Add(history);
        bottom.Children.Add(_said);

        var right = new DockPanel { Width = 330 };
        DockPanel.SetDock(tabs, Dock.Top);
        right.Children.Add(tabs);
        DockPanel.SetDock(bottom, Dock.Bottom);
        right.Children.Add(bottom);
        right.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = pages });
        var all = new DockPanel();
        DockPanel.SetDock(right, Dock.Right);
        all.Children.Add(right);
        all.Children.Add(_image);
        Content = all;

        _image.MouseLeftButtonDown += Press;
        _image.MouseMove += Drag;
        _image.MouseLeftButtonUp += (_, _) => _image.ReleaseMouseCapture();
        _image.LostMouseCapture += (_, _) => { _stroke = null; _dragging = false; _last = default; };
        PreviewKeyDown += (_, e) =>
        {
            if (Keyboard.Modifiers != ModifierKeys.Control || Keyboard.FocusedElement is TextBox)
                return;
            if (e.Key == Key.Z)
                Step(_undo, _redo);
            else if (e.Key == Key.Y)
                Step(_redo, _undo);
            else
                return;
            e.Handled = true;
        };

        _tabs["Filter"].Tab.IsChecked = true;
        Show();
        if (path is not null)
            Open(path);
        else
            _said.Text = "Open a picture to start.";
    }

    // five points to drag, with the line through them
    private void BuildCurve(Panel page)
    {
        var line = new System.Windows.Shapes.Polyline { StrokeThickness = 2 };
        line.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "TextFg");
        var border = new System.Windows.Shapes.Rectangle { Width = 260, Height = 160, StrokeThickness = 1 };
        border.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "DividerBrush");
        _curve.Children.Add(border);
        _curve.Children.Add(line);
        var dots = Enumerable.Range(0, 5).Select(_ => new System.Windows.Shapes.Ellipse { Width = 10, Height = 10 }).ToList();
        foreach (var dot in dots)
        {
            dot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "TextFg");
            _curve.Children.Add(dot);
        }
        void Move(Point at)
        {
            if (_curvePoint >= 0)
                Change(_edit with { Curve = Replaced(_edit.Curve, _curvePoint, Math.Clamp(1 - at.Y / 160, 0, 1)) }, _curve);
        }
        _curve.MouseLeftButtonDown += (_, e) =>
        {
            var at = e.GetPosition(_curve);
            _curvePoint = Math.Clamp((int)Math.Round(at.X / 260 * 4), 0, 4);
            _curve.CaptureMouse();
            _last = default;
            Move(at);
        };
        _curve.MouseMove += (_, e) => { if (e.LeftButton == MouseButtonState.Pressed) { _last = (_curve, Environment.TickCount64); Move(e.GetPosition(_curve)); } };
        _curve.MouseLeftButtonUp += (_, _) => _curve.ReleaseMouseCapture();
        _curve.LostMouseCapture += (_, _) => { _curvePoint = -1; _last = default; };
        _show.Add(() =>
        {
            var table = _edit.Table();
            line.Points = [.. Enumerable.Range(0, 53).Select(i => new Point(i * 5, 160 - table[Math.Min(255, i * 5)] / 255.0 * 160))];
            for (var i = 0; i < 5; i++)
            {
                Canvas.SetLeft(dots[i], i * 65 - 5);
                Canvas.SetTop(dots[i], 160 - _edit.Curve[i] * 160 - 5);
            }
        });
        page.Children.Add(_curve);
    }

    private void BuildEffects(StackPanel page)
    {
        _effect.ItemsSource = PhotoEffect.All.Select(x => x.Name).ToList();
        _effect.SelectionChanged += (_, _) =>
        {
            if (_setting || _effect.SelectedIndex < 0)
                return;
            var name = PhotoEffect.All[_effect.SelectedIndex].Name;
            if (_edit.Effects.Length == 0)
            {
                if (name != "None")
                    Change(_edit with { Effects = [new(name)] });
            }
            else
                Change(_edit with { Effects = name == "None" ? Without(_edit.Effects, _layer) : Replaced(_edit.Effects, _layer, _edit.Effects[_layer] with { Name = name }) });
        };
        Row(page, "Style", _effect);
        PhotoEffect? Layer(PhotoEdit e) => e.Effects.Length == 0 ? null : e.Effects[Math.Clamp(_layer, 0, e.Effects.Length - 1)];
        Slider Part(string words, double least, double most, double plain, Func<PhotoEffect, double> get, Func<PhotoEffect, double, PhotoEffect> set) =>
            Slide(page, words, least, most, e => Layer(e) is { } l ? get(l) : plain,
                (e, v) => Layer(e) is { } l ? e with { Effects = Replaced(e.Effects, _layer, set(l, v)) } : e);
        var amount = Part("Amount", 0, 1, 1, x => x.Strength, (x, v) => x with { Strength = v });
        var size = Part("Size", 0, 1, 0.3, x => x.Size, (x, v) => x with { Size = v });
        var angle = Part("Angle", -90, 90, 0, x => x.Angle, (x, v) => x with { Angle = v });

        var colours = new StackPanel();
        var slot = new WrapPanel();
        string[] slots = ["Dark", "Middle", "Light"];
        for (var i = 0; i < 3; i++)
        {
            var at = i;
            var pick = new RadioButton { Content = slots[i], IsChecked = i == _inkSlot };
            pick.SetResourceReference(StyleProperty, "Segment");
            pick.GroupName = "PhotoInk";
            pick.Checked += (_, _) => _inkSlot = at;
            slot.Children.Add(pick);
        }
        colours.Children.Add(slot);
        var sets = new ComboBox { Margin = new Thickness(0, 4, 0, 4), ItemsSource = PhotoEffect.Palettes.Select(x => x.Name).ToList() };
        System.Windows.Automation.AutomationProperties.SetName(sets, "Colour set");
        sets.SelectionChanged += (_, _) =>
        {
            if (_setting || sets.SelectedIndex < 0 || Layer(_edit) is not { } l)
                return;
            var p = PhotoEffect.Palettes[sets.SelectedIndex];
            Change(_edit with { Effects = Replaced(_edit.Effects, _layer, l with { Dark = p.Dark, Middle = p.Middle, Light = p.Light }) });
        };
        colours.Children.Add(sets);
        colours.Children.Add(Palette(colour =>
        {
            if (Layer(_edit) is { } l)
                Change(_edit with { Effects = Replaced(_edit.Effects, _layer, _inkSlot == 0 ? l with { Dark = colour } : _inkSlot == 1 ? l with { Middle = colour } : l with { Light = colour }) });
        }));
        page.Children.Add(colours);

        Head(page, "Stack (top of the list goes on first)");
        System.Windows.Automation.AutomationProperties.SetName(_layers, "Stacked effects");
        _layers.SelectionChanged += (_, _) => { if (!_setting && _layers.SelectedIndex >= 0) { _layer = _layers.SelectedIndex; _last = default; Show(); } };
        page.Children.Add(_layers);
        Buttons(page,
            ("Add another", () =>
            {
                if (_edit.Effects.Length is 0 or >= PhotoEdit.MostEffects)
                {
                    _said.Text = _edit.Effects.Length == 0 ? "Pick a style first." : $"{PhotoEdit.MostEffects} effects at most.";
                    return;
                }
                _layer = _edit.Effects.Length;
                Change(_edit with { Effects = [.. _edit.Effects, new("CRT screen")] });
            }),
            ("Remove", () => { if (_edit.Effects.Length > 0) Change(_edit with { Effects = Without(_edit.Effects, _layer) }); }),
            ("Move up", () =>
            {
                if (_layer < 1 || _layer >= _edit.Effects.Length)
                    return;
                var moved = Replaced(Replaced(_edit.Effects, _layer - 1, _edit.Effects[_layer]), _layer, _edit.Effects[_layer - 1]);
                _layer--;
                Change(_edit with { Effects = moved });
            }));

        // only the controls the picked effect listens to can be moved
        _show.Add(() =>
        {
            _layer = Math.Clamp(_layer, 0, Math.Max(0, _edit.Effects.Length - 1));
            var layer = Layer(_edit);
            var kind = PhotoEffect.All.FirstOrDefault(k => k.Name == layer?.Name);
            _effect.SelectedIndex = PhotoEffect.All.Select(k => k.Name).ToList().IndexOf(layer?.Name ?? "None");
            (amount.IsEnabled, size.IsEnabled, angle.IsEnabled, colours.IsEnabled) = (layer is not null, kind.Size, kind.Angle, kind.Inks);
            sets.SelectedIndex = PhotoEffect.Palettes.ToList().FindIndex(p => layer is not null && (p.Dark, p.Middle, p.Light) == (layer.Dark, layer.Middle, layer.Light));
            _layers.ItemsSource = _edit.Effects.Select((x, i) => $"{i + 1}. {x.Name}").ToList();
            _layers.SelectedIndex = layer is null ? -1 : _layer;
        });
    }

    private void BuildMarks(StackPanel page)
    {
        Row(page, "Words", _words);
        _words.TextChanged += (_, _) =>
        {
            if (!_setting && Picked is { Shape: "" } mark)
                Change(_edit with { Marks = Replaced(_edit.Marks, _picked, mark with { Words = _words.Text }) }, _words);
        };
        _font.ItemsSource = Fonts;
        _font.SelectedIndex = 0;
        _font.SelectionChanged += (_, _) =>
        {
            if (!_setting && Picked is { Shape: "" } mark && _font.SelectedItem is string font)
                Change(_edit with { Marks = Replaced(_edit.Marks, _picked, mark with { Font = font }) });
        };
        Row(page, "Font", _font);
        Buttons(page, ("Add words", () => AddMark(new(_words.Text, "", 0.5, 0.5, 0.09, Swatches[_ink], (string)_font.SelectedItem))));
        var stickers = new WrapPanel();
        foreach (var (name, data) in Stickers)
        {
            var shape = new System.Windows.Shapes.Path { Data = Geometry.Parse(data), Stretch = Stretch.Uniform, Width = 18, Height = 18 };
            shape.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "TextFg");
            var button = Button(name, () => AddMark(new("", name, 0.5, 0.5, 0.18, Swatches[_ink])));
            button.Content = shape;
            button.ToolTip = name;
            System.Windows.Automation.AutomationProperties.SetName(button, name + " sticker");
            stickers.Children.Add(button);
        }
        page.Children.Add(stickers);
        _mark.SelectionChanged += (_, _) => { if (!_setting) { _picked = _mark.SelectedIndex; _last = default; Show(); } };
        Row(page, "Selected", _mark);
        var size = Slide(page, "Size", 0.02, 0.6, e => _picked >= 0 && _picked < e.Marks.Length ? e.Marks[_picked].Size : 0.09,
            (e, v) => _picked >= 0 && _picked < e.Marks.Length ? e with { Marks = Replaced(e.Marks, _picked, e.Marks[_picked] with { Size = v }) } : e);
        page.Children.Add(Palette(colour =>
        {
            _ink = Array.IndexOf(Swatches, colour);
            if (Picked is { } mark)
                Change(_edit with { Marks = Replaced(_edit.Marks, _picked, mark with { Colour = colour }) });
        }));
        Buttons(page, ("Remove", () =>
        {
            if (Picked is null)
                return;
            var marks = Without(_edit.Marks, _picked);
            _picked = marks.Length - 1;
            Change(_edit with { Marks = marks });
        }));
        Note(page, "Drag words and shapes on the picture to move them.");
        _show.Add(() =>
        {
            _picked = Math.Min(_picked, _edit.Marks.Length - 1);
            _mark.ItemsSource = _edit.Marks.Select((m, i) => $"{i + 1}. {(m.Shape.Length > 0 ? m.Shape : m.Words)}").ToList();
            _mark.SelectedIndex = _picked;
            size.IsEnabled = Picked is not null;
            if (Picked is { Shape: "" } words)
            {
                _font.SelectedItem = words.Font;
                if (_words.Text != words.Words)
                    _words.Text = words.Words;
            }
        });
    }

    private PhotoMark? Picked => _picked >= 0 && _picked < _edit.Marks.Length ? _edit.Marks[_picked] : null;

    private void AddMark(PhotoMark mark)
    {
        _picked = _edit.Marks.Length;
        Change(_edit with { Marks = [.. _edit.Marks, mark] });
    }

    // ---- small pieces of the side panel

    private static T[] Replaced<T>(T[] list, int at, T item)
    {
        var copy = (T[])list.Clone();
        copy[Math.Clamp(at, 0, copy.Length - 1)] = item;
        return copy;
    }

    private static T[] Without<T>(T[] list, int at) => [.. list.Where((_, i) => i != at)];

    private static void Head(Panel page, string words) =>
        page.Children.Add(new TextBlock { Text = words, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 10, 0, 4), TextWrapping = TextWrapping.Wrap });

    private static void Note(Panel page, string words)
    {
        var note = new TextBlock { Text = words, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
        note.SetResourceReference(TextBlock.ForegroundProperty, "SubtleFg");
        page.Children.Add(note);
    }

    private static void Row(Panel page, string words, FrameworkElement control)
    {
        var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
        var name = new TextBlock { Text = words, Width = 96, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(name, Dock.Left);
        row.Children.Add(name);
        row.Children.Add(control);
        System.Windows.Automation.AutomationProperties.SetName(control, words);
        page.Children.Add(row);
    }

    private Button Button(string words, Action act)
    {
        var button = new Button { Content = words, Margin = new Thickness(0, 0, 8, 8) };
        button.SetResourceReference(StyleProperty, "Btn");
        button.Click += (_, _) => act();
        return button;
    }

    private void Buttons(Panel page, params (string Words, Action Do)[] buttons)
    {
        var panel = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        foreach (var (words, act) in buttons)
            panel.Children.Add(Button(words, act));
        page.Children.Add(panel);
    }

    private static WrapPanel Palette(Action<int> pick)
    {
        var panel = new WrapPanel { Margin = new Thickness(0, 4, 0, 4) };
        foreach (var colour in Swatches)
        {
            var swatch = new Button
            {
                Width = 30, Height = 24, Margin = new Thickness(0, 0, 4, 4), Cursor = Cursors.Hand,
                Background = new SolidColorBrush(ColourOf(colour)), Template = SwatchTemplate, ToolTip = $"#{colour:X6}",
            };
            System.Windows.Automation.AutomationProperties.SetName(swatch, $"Colour #{colour:X6}");
            swatch.Click += (_, _) => pick(colour);
            panel.Children.Add(swatch);
        }
        return panel;
    }

    private static readonly ControlTemplate SwatchTemplate = (ControlTemplate)System.Windows.Markup.XamlReader.Parse(
        "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='Button'>" +
        "<Border Background='{TemplateBinding Background}' BorderBrush='#808080' BorderThickness='1' CornerRadius='4'/></ControlTemplate>");

    private static Color ColourOf(int hex) => Color.FromRgb((byte)(hex >> 16), (byte)(hex >> 8), (byte)hex);

    private static Slider Bar(double least, double most, double value)
    {
        var slider = new Slider { Minimum = least, Maximum = most, Value = value, SmallChange = (most - least) / 40, LargeChange = (most - least) / 10 };
        slider.SetResourceReference(StyleProperty, "Bar");
        return slider;
    }

    private Slider Slide(Panel page, string words, double least, double most, Func<PhotoEdit, double> get, Func<PhotoEdit, double, PhotoEdit> set)
    {
        var slider = Bar(least, most, Math.Clamp(get(_edit), least, most));
        slider.ValueChanged += (_, e) => { if (!_setting) Change(set(_edit, e.NewValue), slider); };
        _show.Add(() => slider.Value = get(_edit));
        Row(page, words, slider);
        return slider;
    }

    // ---- saved filters

    private void FillFilters(string picked)
    {
        var was = _setting;
        _setting = true;
        _filter.ItemsSource = PhotoLook.Filters.Select(f => f.Name).Concat(_own.Filters.Keys.Order()).ToList();
        _filter.SelectedItem = picked;
        _setting = was;
    }

    private void PickFilter()
    {
        if (_setting || _filter.SelectedItem is not string name)
            return;
        var at = _filter.SelectedIndex;
        if (at < PhotoLook.Filters.Count)
            Change(_edit with { Filter = name });
        else if (_own.Filters.TryGetValue(name, out var recipe))
        {
            _name.Text = name;
            Change(_edit.With(recipe));
            _setting = true;
            _filter.SelectedItem = name; // it is shown by its own name, not the one it was built on
            _setting = false;
        }
    }

    private void SaveFilter()
    {
        var name = _name.Text.Trim();
        if (name.Length == 0 || PhotoLook.Filters.Any(f => f.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
        {
            _said.Text = "Give it a name of its own.";
            return;
        }
        var replaced = _own.Filters.ContainsKey(name);
        _own.Filters[name] = _edit.Recipe();
        _said.Text = _own.Save() is { } error ? $"Could not save: {error}" : $"{(replaced ? "Updated" : "Saved")} \"{name}\".";
        FillFilters(name);
    }

    private void DeleteFilter()
    {
        if (_filter.SelectedItem is not string name || !_own.Filters.ContainsKey(name))
        {
            _said.Text = "Pick one of your own filters to delete it.";
            return;
        }
        if (MessageBox.Show(this, $"Delete the filter \"{name}\"?", "Photo editor", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
            return;
        _own.Filters.Remove(name);
        _said.Text = _own.Save() is { } error ? $"Could not save: {error}" : $"Deleted \"{name}\".";
        FillFilters(_edit.Filter);
    }

    // ---- the edit and its history

    /// <param name="key">Changes with the same key close together are one step to undo.</param>
    private void Change(PhotoEdit next, object? key = null)
    {
        var now = Environment.TickCount64;
        if (key is null || !ReferenceEquals(key, _last.Key) || now - _last.At > 800)
        {
            _undo.Push(_edit);
            if (_undo.Count > Steps)
            {
                var kept = _undo.Take(Steps).Reverse().ToList();
                _undo.Clear();
                kept.ForEach(_undo.Push);
            }
        }
        _last = (key, now);
        _redo.Clear();
        _edit = next;
        Show();
    }

    private void Step(Stack<PhotoEdit> from, Stack<PhotoEdit> to)
    {
        if (from.Count == 0)
            return;
        to.Push(_edit);
        _edit = from.Pop();
        _last = default;
        Show();
    }

    private void Show()
    {
        var was = _setting;
        _setting = true;
        foreach (var show in _show)
            show();
        if (_filter.SelectedItem is not string name || !_own.Filters.ContainsKey(name))
            _filter.SelectedItem = _edit.Filter;
        _setting = was;
        Draw();
    }

    // ---- the picture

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
        _undo.Clear();
        _redo.Clear();
        (_edit, _last, _picked, _layer) = (new(), default, -1, 0);
        _said.Text = "";
        Show();
    }

    private static BitmapSource Scaled(BitmapSource picture, int longest)
    {
        var scale = Math.Min(1.0, (double)longest / Math.Max(picture.PixelWidth, picture.PixelHeight));
        BitmapSource result = scale < 1 ? new TransformedBitmap(picture, new ScaleTransform(scale, scale)) : picture;
        result.Freeze();
        return result;
    }

    /// <summary>Where the crop and turns put a picture of this size: its size after, and how its turned pixels land.</summary>
    private static (double W, double H, int Width, int Height, Matrix Place) Frame(PhotoEdit edit, double pictureWidth, double pictureHeight)
    {
        var (w, h) = edit.Turns % 2 == 0 ? (pictureWidth, pictureHeight) : (pictureHeight, pictureWidth);
        var ratio = Shapes[Math.Clamp(edit.Shape, 0, Shapes.Length - 1)].Ratio;
        var (cw, ch) = ratio == 0 ? (w, h) : w / h > ratio ? (h * ratio, h) : (w, w / ratio);
        // a tilted picture is enlarged until no corner is empty
        var angle = Math.Abs(edit.Straighten) * Math.PI / 180;
        var cover = Math.Cos(angle) + Math.Sin(angle) * Math.Max(w / h, h / w);
        var (vw, vh) = (cw * (1 - edit.Zoom), ch * (1 - edit.Zoom));
        var (width, height) = (Math.Max(1, (int)Math.Round(vw)), Math.Max(1, (int)Math.Round(vh)));
        var place = Matrix.Identity;
        place.ScaleAt(cover, cover, w / 2, h / 2);
        place.RotateAt(edit.Straighten, w / 2, h / 2);
        place.Translate(width / 2.0 - (w / 2 + edit.Across * (w - vw) / 2), height / 2.0 - (h / 2 + edit.Down * (h - vh) / 2));
        return (w, h, width, height, place);
    }

    // a share of the original picture <-> a share of the flipped and turned one
    private static Point Turned(PhotoEdit edit, Point p)
    {
        var (u, v) = (edit.Flipped ? 1 - p.X : p.X, p.Y);
        return (edit.Turns % 4) switch { 1 => new(1 - v, u), 2 => new(1 - u, 1 - v), 3 => new(v, 1 - u), _ => new(u, v) };
    }

    private static Point Unturned(PhotoEdit edit, Point p)
    {
        var (u, v) = (edit.Turns % 4) switch { 1 => (p.Y, 1 - p.X), 2 => (1 - p.X, 1 - p.Y), 3 => (1 - p.Y, p.X), _ => (p.X, p.Y) };
        return new(edit.Flipped ? 1 - u : u, v);
    }

    private static byte[] Rendered(Visual visual, int width, int height)
    {
        var flat = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        flat.Render(visual);
        var pixels = new byte[width * height * 4];
        flat.CopyPixels(pixels, width * 4, 0);
        return pixels;
    }

    // crop, turn, brush and words are drawn by WPF, on the window's thread; the colours are worked out off it
    private static (byte[] Pixels, int Width, int Height) Shaped(PhotoEdit edit, BitmapSource picture)
    {
        var turned = new TransformGroup();
        turned.Children.Add(new ScaleTransform(edit.Flipped ? -1 : 1, 1));
        turned.Children.Add(new RotateTransform(edit.Turns * 90));
        var from = new TransformedBitmap(picture, turned);
        var frame = Frame(edit, picture.PixelWidth, picture.PixelHeight);
        var drawn = new DrawingVisual();
        using (var dc = drawn.RenderOpen())
        {
            dc.PushTransform(new MatrixTransform(frame.Place));
            dc.DrawImage(from, new Rect(0, 0, frame.W, frame.H));
        }
        return (Rendered(drawn, frame.Width, frame.Height), frame.Width, frame.Height);
    }

    private static byte[] Mask(PhotoEdit edit, double pictureWidth, double pictureHeight)
    {
        var frame = Frame(edit, pictureWidth, pictureHeight);
        var drawn = new DrawingVisual();
        using (var dc = drawn.RenderOpen())
        {
            dc.DrawRectangle(Brushes.Black, null, new Rect(-200, -200, frame.Width + 400, frame.Height + 400));
            foreach (var stroke in edit.Strokes)
            {
                var ink = stroke.Erase ? Brushes.Black : Brushes.White;
                var points = new List<Point>();
                for (var i = 0; i + 1 < stroke.Points.Length; i += 2)
                {
                    var t = Turned(edit, new(stroke.Points[i], stroke.Points[i + 1]));
                    points.Add(frame.Place.Transform(new Point(t.X * frame.W, t.Y * frame.H)));
                }
                var wide = stroke.Size * Math.Max(frame.W, frame.H) * frame.Place.Transform(new Vector(1, 0)).Length;
                if (points.Count == 1)
                    dc.DrawEllipse(ink, null, points[0], wide / 2, wide / 2);
                var pen = new Pen(ink, wide) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
                for (var i = 1; i < points.Count; i++)
                    dc.DrawLine(pen, points[i - 1], points[i]);
            }
        }
        var soft = edit.Soft * 0.03 * Math.Max(frame.Width, frame.Height);
        if (soft >= 1)
            drawn.Effect = new System.Windows.Media.Effects.BlurEffect { Radius = soft };
        var pixels = Rendered(drawn, frame.Width, frame.Height);
        var mask = new byte[frame.Width * frame.Height];
        for (var i = 0; i < mask.Length; i++)
            mask[i] = pixels[i * 4 + 2];
        return mask;
    }

    private static (Geometry Shape, Rect Box) Outline(PhotoMark mark, int width, int height)
    {
        var size = mark.Size * Math.Max(width, height);
        var centre = new Point(mark.X * width, mark.Y * height);
        Geometry shape;
        if (mark.Shape.Length > 0)
        {
            var geometry = Geometry.Parse(Stickers.First(s => s.Name == mark.Shape).Path).Clone();
            geometry.Transform = new MatrixTransform(size / 100, 0, 0, size / 100, centre.X - size / 2, centre.Y - size / 2);
            shape = geometry;
        }
        else
        {
            var text = new FormattedText(mark.Words.Length > 0 ? mark.Words : " ", System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                new Typeface(new FontFamily(mark.Font), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal), size, Brushes.Black, 1);
            shape = text.BuildGeometry(new(centre.X - text.Width / 2, centre.Y - text.Height / 2));
            return (shape, new(centre.X - text.Width / 2, centre.Y - text.Height / 2, text.Width, text.Height));
        }
        return (shape, new(centre.X - size / 2, centre.Y - size / 2, size, size));
    }

    private static BitmapSource Picture(byte[] pixels, int width, int height, IEnumerable<PhotoMark> marks)
    {
        BitmapSource picture = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);
        if (marks.Any())
        {
            var drawn = new DrawingVisual();
            using (var dc = drawn.RenderOpen())
            {
                dc.DrawImage(picture, new Rect(0, 0, width, height));
                foreach (var mark in marks)
                    dc.DrawGeometry(new SolidColorBrush(ColourOf(mark.Colour)), null, Outline(mark, width, height).Shape);
            }
            var flat = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            flat.Render(drawn);
            picture = flat;
        }
        picture.Freeze();
        return picture;
    }

    private async Task<BitmapSource> Render(PhotoEdit edit, BitmapSource from)
    {
        var (pixels, width, height) = Shaped(edit, from);
        var mask = edit.Area == 0 ? [] : Mask(edit, from.PixelWidth, from.PixelHeight);
        var done = await Task.Run(() =>
        {
            var result = edit.Colour(pixels, width, height);
            edit.Blend(pixels, result, mask);
            return result;
        });
        return Picture(done, width, height, edit.Marks);
    }

    // one preview at a time; changes made meanwhile are drawn once, after it
    private async void Draw()
    {
        if (_small is null)
            return;
        if (_busy)
        {
            _again = true;
            return;
        }
        _busy = true;
        try
        {
            do
            {
                _again = false;
                // "before" keeps the crop, so the two line up
                var shown = _before ? new PhotoEdit { Shape = _edit.Shape, Zoom = _edit.Zoom, Across = _edit.Across, Down = _edit.Down, Straighten = _edit.Straighten, Turns = _edit.Turns, Flipped = _edit.Flipped } : _edit;
                var picture = await Render(shown, _small);
                (_previewWidth, _previewHeight) = (picture.PixelWidth, picture.PixelHeight);
                _image.Source = picture;
            }
            while (_again);
        }
        catch (Exception ex) // one bad setting must not freeze the preview for good
        {
            _said.Text = $"Could not draw that: {ex.Message}";
        }
        finally
        {
            _busy = false;
        }
    }

    // ---- the mouse on the picture

    private Point? Share(MouseEventArgs e)
    {
        if (_image.ActualWidth <= 0 || _image.ActualHeight <= 0)
            return null;
        var p = e.GetPosition(_image);
        return new(p.X / _image.ActualWidth, p.Y / _image.ActualHeight);
    }

    private Point OnOriginal(Point share)
    {
        var frame = Frame(_edit, _small!.PixelWidth, _small.PixelHeight);
        var back = frame.Place;
        back.Invert();
        var p = back.Transform(new Point(share.X * frame.Width, share.Y * frame.Height));
        return Unturned(_edit, new(p.X / frame.W, p.Y / frame.H));
    }

    private void Press(object sender, MouseButtonEventArgs e)
    {
        if (_small is null || Share(e) is not { } at)
            return;
        if (_tabs["Area"].Tab.IsChecked == true && _edit.Area != 0)
        {
            var p = OnOriginal(at);
            _stroke = new object();
            Change(_edit with { Strokes = [.. _edit.Strokes, new([p.X, p.Y], _brush, _erase.IsChecked == true)] }, _stroke);
        }
        else if (_tabs["Text"].Tab.IsChecked == true)
        {
            var point = new Point(at.X * _previewWidth, at.Y * _previewHeight);
            var hit = Array.FindLastIndex(_edit.Marks, m => Outline(m, _previewWidth, _previewHeight).Box.Contains(point));
            if (hit < 0)
                return;
            (_picked, _dragging, _last) = (hit, true, default);
            Show();
        }
        else
            return;
        _image.CaptureMouse();
    }

    private void Drag(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || Share(e) is not { } at)
            return;
        if (_stroke is not null)
        {
            var p = OnOriginal(at);
            var last = _edit.Strokes[^1];
            _last = (_stroke, Environment.TickCount64); // a slow stroke is still one stroke
            Change(_edit with { Strokes = Replaced(_edit.Strokes, _edit.Strokes.Length - 1, last with { Points = [.. last.Points, p.X, p.Y] }) }, _stroke);
        }
        else if (_dragging && Picked is { } mark)
        {
            _last = (_image, _last.Key == _image ? Environment.TickCount64 : 0);
            Change(_edit with { Marks = Replaced(_edit.Marks, _picked, mark with { X = Math.Clamp(at.X, 0, 1), Y = Math.Clamp(at.Y, 0, 1) }) }, _image);
        }
    }

    // ---- saving

    private async Task<byte[]?> Make()
    {
        if (_source is null)
            return null;
        try
        {
            var picture = await Render(_edit, Scaled(_source, _longest));
            var jpeg = new JpegBitmapEncoder { QualityLevel = 90 };
            jpeg.Frames.Add(BitmapFrame.Create(new FormatConvertedBitmap(picture, PixelFormats.Bgr24, null, 0)));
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
        if (dialog.ShowDialog(this.Shown()) == true)
            Open(dialog.FileName);
    }

    private async void SaveCopy()
    {
        if (await Make() is not { } jpeg)
            return;
        var dialog = new Microsoft.Win32.SaveFileDialog { Filter = "JPEG picture (*.jpg)|*.jpg", FileName = "Edited picture.jpg", OverwritePrompt = true };
        if (dialog.ShowDialog(this.Shown()) != true)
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
    // one go at everything; a picture of each tab when asked for
    internal async Task<bool> SmokeAsync(Action<string>? shot)
    {
        _effect.SelectedIndex = 1; // halftone
        Change(_edit with { Flipped = true, Turns = 1, Shape = 1, Straighten = 5 });
        Change(_edit with { Effects = [.. _edit.Effects, new("CRT screen")] });
        Change(_edit with { Area = 2, Strokes = [new([0.4, 0.4, 0.6, 0.6], 0.25)] });
        AddMark(new("Discus", "", 0.5, 0.2, 0.12, 0xFFFFFF));
        AddMark(new("", "Heart", 0.75, 0.75, 0.18, 0xE8483C));
        var painted = _edit;
        var there = OnOriginal(new(0.3, 0.7));
        var back = Frame(_edit, _small!.PixelWidth, _small.PixelHeight);
        var turned = Turned(_edit, there);
        var again = back.Place.Transform(new Point(turned.X * back.W, turned.Y * back.H));
        Step(_undo, _redo);
        Step(_redo, _undo);
        foreach (var (name, (tab, _)) in _tabs)
        {
            tab.IsChecked = true;
            await Task.Delay(700);
            shot?.Invoke(name);
        }
        return ReferenceEquals(_edit, painted) && Math.Abs(again.X / back.Width - 0.3) < 0.01 && Math.Abs(again.Y / back.Height - 0.7) < 0.01
            && await Make() is { Length: > 0 };
    }
}
#endif
