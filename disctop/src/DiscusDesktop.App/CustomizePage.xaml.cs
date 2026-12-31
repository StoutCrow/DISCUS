using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using DiscusDesktop.Core;

namespace DiscusDesktop.App;

/// <summary>Settings, Customize. Every change applies at once.</summary>
public partial class CustomizePage : UserControl
{
    private const string HexHelp = "Six hex digits, for example #2868C7";
    private bool _filling;

    public CustomizePage()
    {
        InitializeComponent();
        HexBox.KeyDown += (_, e) => { if (e.Key == Key.Enter) TakeHex(); };
        HexBox.LostFocus += (_, _) => TakeHex();
        Loaded += (_, _) => Fill();
    }

    /// <summary>Raised after Reset, so the page round this one can show the app icon that is chosen again.</summary>
    internal static event Action? WasReset;

    private static MainWindow Main => (MainWindow)Application.Current.MainWindow;

    private void Fill()
    {
        _filling = true;
        var s = App.Settings;

        AccentPanel.Children.Clear();
        Swatch(AccentPanel, "Accent", "From the cover", null, s.AccentColor is null, () => SetAccent(null));
        foreach (var (name, hex) in Customise.Accents)
            Swatch(AccentPanel, "Accent", name, hex, string.Equals(s.AccentColor, hex, StringComparison.OrdinalIgnoreCase), () => SetAccent(hex));
        HexBox.Text = s.AccentColor ?? "";

        ReactivityPanel.Children.Clear();
        foreach (var r in Enum.GetValues<Reactivity>())
            Swatch(ReactivityPanel, "Reactivity", r.ToString(), null, s.Reactivity == r, () => SetLook(() => s.Reactivity = r));
        CoverPanel.Children.Clear();
        foreach (var (style, name) in new[] { (CoverStyle.Framed, "Framed"), (CoverStyle.Glow, "Ambient glow"), (CoverStyle.Disc, "Spinning disc") })
            Swatch(CoverPanel, "Cover", name, null, s.CoverStyle == style, () => SetLook(() => s.CoverStyle = style));

        FinishPanel.Children.Clear();
        foreach (var f in Customise.Finishes)
            Swatch(FinishPanel, "Finish", f.Name, Hex(Middle(f.Dark, f.Light)), Customise.Finish(s.DeckFinish) == f, () => SetDeck(() => s.DeckFinish = f.Id));
        RecordPanel.Children.Clear();
        foreach (var r in Customise.Records)
            Swatch(RecordPanel, "Record", r.Name, Hex(r.Id == "black" ? 0x1A1A1C : Middle(r.Dark, r.Light)), Customise.Record(s.RecordColour) == r,
                () => SetDeck(() => s.RecordColour = r.Id));

        SidebarPanel.Children.Clear();
        foreach (var button in Main.OptionalSidebar)
            Shown(SidebarPanel, (System.Windows.Automation.AutomationProperties.GetName(button) is { Length: > 0 } name ? name : (string)button.Content).TrimEnd('.'), button.Name, () => App.Settings.HiddenSidebar);
        TabPanel.Children.Clear();
        foreach (var tab in Main.LibraryTabs)
            Shown(TabPanel, (string)tab.Content, (string)tab.Tag, () => App.Settings.HiddenTabs);
        KeepOneTab();
        _filling = false;
    }

    /// <summary>A choice with its colour beside its name, so it does not rest on colour alone.</summary>
    private void Swatch(Panel panel, string group, string name, string? hex, bool chosen, Action pick)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal };
        if (Customise.ParseColour(hex) is var (r, g, b))
        {
            var dot = new Ellipse { Width = 14, Height = 14, Margin = new Thickness(0, 0, 6, 0), Fill = new SolidColorBrush(Color.FromRgb(r, g, b)), StrokeThickness = 1 };
            dot.SetResourceReference(Shape.StrokeProperty, "SubtleFg");
            content.Children.Add(dot);
        }
        content.Children.Add(new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center });
        var choice = new RadioButton { Content = content, GroupName = group, Style = (Style)FindResource("Segment"), IsChecked = chosen };
        AutomationProperties.SetName(choice, $"{group}: {name}");
        choice.Checked += (_, _) =>
        {
            if (!_filling)
                pick();
        };
        panel.Children.Add(choice);
    }

    private void Shown(Panel panel, string text, string id, Func<List<string>> hidden)
    {
        var box = new CheckBox { Content = text, IsChecked = !hidden().Contains(id), Margin = new Thickness(0, 6, 0, 0), Width = 180 };
        // Checked, not Click: a screen reader sets it without clicking.
        box.Checked += (_, _) => Apply();
        box.Unchecked += (_, _) => Apply();
        panel.Children.Add(box);

        void Apply()
        {
            if (_filling)
                return;
            hidden().Remove(id);
            if (box.IsChecked != true)
                hidden().Add(id);
            App.SaveSettings();
            Main.ApplyLayout();
            KeepOneTab();
        }
    }

    /// <summary>The last library section cannot be turned off.</summary>
    private void KeepOneTab()
    {
        var boxes = TabPanel.Children.OfType<CheckBox>().ToArray();
        var last = boxes.Count(b => b.IsChecked == true) == 1;
        foreach (var box in boxes)
            box.IsEnabled = !(last && box.IsChecked == true);
    }

    private void SetAccent(string? hex)
    {
        App.Settings.AccentColor = hex;
        HexBox.Text = hex ?? "";
        HexHint.Text = HexHelp;
        App.SaveSettings();
        ThemeManager.RefreshAccent();
    }

    private void TakeHex()
    {
        var text = HexBox.Text.Trim();
        if (text.Length == 0 || string.Equals(text, App.Settings.AccentColor, StringComparison.OrdinalIgnoreCase))
            return;
        if (Customise.ParseColour(text) is not var (r, g, b))
        {
            HexHint.Text = "Not a color. " + HexHelp;
            return;
        }
        SetAccent($"#{r:X2}{g:X2}{b:X2}");
        Fill(); // a typed colour may be one of the swatches, or none
    }

    private static void SetLook(Action set)
    {
        set();
        App.SaveSettings();
        Main.ApplyBehind();
    }

    private static void SetDeck(Action set)
    {
        set();
        App.SaveSettings();
        Main.RepaintDecks();
    }

    private void Reset_Click(object sender, RoutedEventArgs e)
    {
        Customise.Reset(App.Settings);
        App.SaveSettings();
        ThemeManager.RefreshAccent();
        AppIcons.Apply();
        Main.RepaintDecks();
        Main.ApplyLayout();
        WasReset?.Invoke();
        HexHint.Text = HexHelp;
        Fill();
    }

    private static int Middle(int a, int b) => (((a >> 16) + (b >> 16)) / 2 << 16) | ((((a >> 8) & 255) + ((b >> 8) & 255)) / 2 << 8) | (((a & 255) + (b & 255)) / 2);

    private static string Hex(int rgb) => $"#{rgb:X6}";
}
