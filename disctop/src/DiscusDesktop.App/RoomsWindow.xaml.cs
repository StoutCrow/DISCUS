using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using DiscusDesktop.Core.Flick;

namespace DiscusDesktop.App;

/// <summary>Sets by ear how much earlier or later each room plays. Kept for the next time.</summary>
public partial class RoomsWindow : Window
{
    private readonly MainWindow _main;
    private readonly Dictionary<string, TextBlock> _doing = [];

    internal RoomsWindow(MainWindow main)
    {
        InitializeComponent();
        _main = main;
        Owner = main;
        SourceInitialized += (_, _) => ThemeManager.ApplyTitleBar(this);
        main.RoomsChanged += Refresh;
        Closed += (_, _) =>
        {
            main.RoomsChanged -= Refresh;
            main.SaveRoomTrims();
        };
        foreach (var (place, name, _) in main.RoomPlaces())
            Places.Children.Add(Row(place, name));
        Refresh();
    }

    private void Refresh()
    {
        if (_main.RoomsPicked.Count == 0)
        {
            Close();
            return;
        }
        foreach (var (place, _, doing) in _main.RoomPlaces())
            if (_doing.TryGetValue(place, out var text))
                text.Text = doing;
    }

    private StackPanel Row(string place, string name)
    {
        var title = new TextBlock { Text = name, FontWeight = FontWeights.SemiBold };
        var doing = _doing[place] = new TextBlock { Margin = new Thickness(8, 0, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
        doing.SetResourceReference(TextBlock.ForegroundProperty, "SubtleFg");
        var value = new TextBlock { MinWidth = 96, TextAlignment = TextAlignment.Right };
        value.Typography.NumeralAlignment = FontNumeralAlignment.Tabular;
        var top = new DockPanel();
        DockPanel.SetDock(value, Dock.Right);
        top.Children.Add(value);
        DockPanel.SetDock(title, Dock.Left);
        top.Children.Add(title);
        top.Children.Add(doing);

        var slider = new Slider
        {
            Style = (Style)FindResource("Bar"), Minimum = -Rooms.MaxTrimMs, Maximum = Rooms.MaxTrimMs, SmallChange = 5, LargeChange = 20,
            TickFrequency = 5, IsSnapToTickEnabled = true, Value = MainWindow.RoomTrim(place), Margin = new Thickness(0, 4, 0, 0),
        };
        AutomationProperties.SetName(slider, $"{name}: earlier or later, in milliseconds");
        void Show() => value.Text = slider.Value == 0 ? "As it is" : $"{Math.Abs(slider.Value):0} ms {(slider.Value < 0 ? "earlier" : "later")}";
        Show();
        slider.ValueChanged += (_, _) =>
        {
            Show();
            _main.SetRoomTrim(place, (int)slider.Value);
        };
        var row = new StackPanel { Margin = new Thickness(0, 0, 0, 16) };
        row.Children.Add(top);
        row.Children.Add(slider);
        return row;
    }
}
