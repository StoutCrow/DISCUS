using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using DiscusDesktop.Core;

namespace DiscusDesktop.App;

/// <summary>The Lyrics page in Settings: a preview that sings on its own, the main choices, and the rest under More. Every change applies at once.
/// The phone app has the same names, order and start values.</summary>
public partial class LyricSettingsPage : UserControl
{
    private static readonly int[] OwnColours = [0xF4F4F6, 0xFFC877, 0xFF9A7A, 0xFF9CC6, 0xC3A6FF, 0x8FF3FF, 0xB8FF9E];
    private readonly LyricStage _stage;
    private readonly Lyrics _sample = LrcParser.Parse(
        "[00:00.60]<00:00.60>Leave <00:01.00>the <00:01.20>lamp <00:01.70>on <00:02.00>by <00:02.25>the <00:02.45>water<00:03.20>\n" +
        "[00:03.70]<00:03.70>I <00:03.90>can <00:04.10>read <00:04.50>your <00:04.80>name <00:05.30>in <00:05.50>the <00:05.70>tide<00:07.40>\n" +
        "[00:07.90]<00:07.90>and <00:08.15>the <00:08.30>gulls <00:08.70>all <00:09.00>know <00:09.35>the <00:09.50>tune<00:10.60>")!;
    private TimeSpan _last;
    private double _clock;
    private int _line = -1;
    private bool _running;

    public LyricSettingsPage()
    {
        InitializeComponent();
        _stage = new LyricStage(Preview) { Anchor = 0.5 };
        Preview.ItemsSource = _sample.Lines.Select(l => new LyricRow(l)).ToList();
        SimpleNote.Visibility = ThemeManager.Profile.Effects ? Visibility.Collapsed : Visibility.Visible;
        Fill();
        IsVisibleChanged += (_, _) => Run(IsVisible);
        Unloaded += (_, _) => Run(false);
    }

    /// <summary>What the settings and the mode make of the lyrics: Simple never blurs.</summary>
    internal static LyricLook LookIn(FrameworkElement around)
    {
        var look = LyricLook.From(App.Settings.Lyrics, LyricDress.Host(around));
        return ThemeManager.Profile.Effects ? look : look with { Blur = false };
    }

    private void Run(bool on)
    {
        if (on == _running)
            return;
        _running = on;
        _last = default;
        if (on)
            CompositionTarget.Rendering += OnFrame;
        else
            CompositionTarget.Rendering -= OnFrame;
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        var at = ((RenderingEventArgs)e).RenderingTime;
        var dt = _last == default ? 1.0 / 60 : Math.Clamp((at - _last).TotalSeconds, 0, 0.1);
        if (dt <= 0)
            return; // the same frame, reported twice
        _last = at;
        _clock = (_clock + dt) % 12;
        // without the offset: how early or late it is can only be judged by a song
        _stage.Look = LookIn(this) with { Offset = TimeSpan.Zero };
        var heard = TimeSpan.FromSeconds(_clock);
        _stage.Frame(dt, _sample, heard);
        var line = LyricLookup.IndexAt(_sample.Lines, heard);
        if (line == _line)
            return;
        foreach (var (row, i) in Preview.Items.OfType<LyricRow>().Select((r, i) => (r, i)))
            row.IsCurrent = i == line; // Simple's text style shows the current line by itself
        _line = line;
    }

    private static LyricSettings S => App.Settings.Lyrics;

    private void Fill()
    {
        Main.Children.Clear();
        Rest.Children.Clear();
        Slide(Main, "Text size", LyricSettings.Smallest, LyricSettings.Largest, 10, S.SizePercent, v => $"{v}%", v => S.SizePercent = v);
        Choose(Main, "Colour", ["Match the player", "Match the cover", "My own"], (int)S.Colour, i =>
        {
            S.Colour = (LyricColour)i;
            _swatches!.Visibility = S.Colour == LyricColour.Own ? Visibility.Visible : Visibility.Collapsed;
        });
        Main.Children.Add(Swatches());
        Choose(Main, "Alignment", ["Match the player", "Left", "Centre", "Right"], (int)S.Align, i => S.Align = (LyricAlign)i);
        Tick(Main, "Highlight words as they're sung", S.Words, on => S.Words = on);
        Slide(Main, "Timing", -LyricSettings.MostOffsetMs, LyricSettings.MostOffsetMs, 100, S.OffsetMs, LyricSettings.OffsetText, v => S.OffsetMs = v);
        int[] lines = [0, 1, 3, 5, 7];
        Choose(Rest, "Lines shown", ["As many as fit", "1", "3", "5", "7"], Array.IndexOf(lines, S.Lines), i => S.Lines = lines[i]);
        Choose(Rest, "Font", ["Match the player", "Sans", "Serif", "Typewriter"], (int)S.Font, i => S.Font = (LyricFont)i);
        Choose(Rest, "Motion", ["Full", "Calm", "Off"], (int)S.Motion, i => S.Motion = (LyricMotionLevel)i);
        Choose(Rest, "Glow", ["Off", "Soft", "Strong"], (int)S.Glow, i => S.Glow = (LyricGlow)i);
        Tick(Rest, "Blur the other lines", S.Blur, on => S.Blur = on);
    }

    private void StartValues_Click(object sender, RoutedEventArgs e)
    {
        App.Settings.Lyrics = new LyricSettings();
        Changed();
        Fill();
    }

    private static void Changed()
    {
        App.SaveSettings(); // the player reads the settings on its next frame
        LyricsChanged?.Invoke();
    }

    /// <summary>Something on this page was changed; for the player's Simple mode, which does not look on every frame.</summary>
    internal static event Action? LyricsChanged;

    private static TextBlock Title(string text) => new() { Text = text, FontWeight = FontWeights.SemiBold, FontSize = 15 };

    private void Choose(Panel page, string name, string[] choices, int chosen, Action<int> pick)
    {
        var row = new WrapPanel();
        for (var i = 0; i < choices.Length; i++)
        {
            var index = i;
            var button = new RadioButton { Content = choices[i], GroupName = "Lyrics" + name, Style = (Style)FindResource("Segment"), IsChecked = i == chosen };
            AutomationProperties.SetName(button, $"{name}: {choices[i]}");
            button.Checked += (_, _) =>
            {
                pick(index);
                Changed();
            };
            row.Children.Add(button);
        }
        var frame = new Border { BorderThickness = new Thickness(1), Padding = new Thickness(2), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 0), Child = row };
        frame.SetResourceReference(Border.BorderBrushProperty, "DividerBrush");
        frame.SetResourceReference(Border.CornerRadiusProperty, "ControlRadius");
        page.Children.Add(new StackPanel { Margin = new Thickness(0, 14, 0, 0), Children = { Title(name), frame } });
    }

    private void Slide(Panel page, string name, int from, int to, int step, int value, Func<int, string> text, Action<int> pick)
    {
        var shown = new TextBlock { Text = text(value), TextAlignment = TextAlignment.Right };
        shown.SetResourceReference(TextBlock.ForegroundProperty, "SubtleFg");
        var slider = new Slider
        {
            Minimum = from, Maximum = to, TickFrequency = step, IsSnapToTickEnabled = true, SmallChange = step, LargeChange = 2 * step, Value = value,
            Style = (Style)FindResource("Bar"), Margin = new Thickness(0, 6, 0, 0),
        };
        AutomationProperties.SetName(slider, name);
        slider.ValueChanged += (_, e) =>
        {
            var now = (int)Math.Round(e.NewValue / step) * step;
            shown.Text = text(now);
            pick(now);
            Changed();
        };
        var head = new DockPanel();
        DockPanel.SetDock(shown, Dock.Right);
        head.Children.Add(shown);
        head.Children.Add(Title(name));
        page.Children.Add(new StackPanel { Margin = new Thickness(0, 14, 0, 0), Children = { head, slider } });
    }

    private static void Tick(Panel page, string name, bool on, Action<bool> pick)
    {
        var box = new CheckBox { Content = name, IsChecked = on, Margin = new Thickness(0, 14, 0, 0) };
        box.Click += (_, _) =>
        {
            pick(box.IsChecked == true);
            Changed();
        };
        page.Children.Add(box);
    }

    private Panel? _swatches;

    private Panel Swatches()
    {
        _swatches = new WrapPanel { Margin = new Thickness(0, 8, 0, 0), Visibility = S.Colour == LyricColour.Own ? Visibility.Visible : Visibility.Collapsed };
        string[] names = ["White", "Amber", "Coral", "Pink", "Violet", "Ice blue", "Green"];
        for (var i = 0; i < OwnColours.Length; i++)
        {
            var colour = OwnColours[i];
            var button = new RadioButton
            {
                GroupName = "LyricsOwnColour", Style = (Style)FindResource("Segment"), IsChecked = S.OwnColour == colour, ToolTip = names[i],
                Content = new System.Windows.Shapes.Ellipse { Width = 22, Height = 22, Fill = new SolidColorBrush(LyricDress.Rgb(colour)) },
            };
            AutomationProperties.SetName(button, "Lyrics colour: " + names[i]);
            button.Checked += (_, _) =>
            {
                S.OwnColour = colour;
                Changed();
            };
            _swatches.Children.Add(button);
        }
        return _swatches;
    }
}
