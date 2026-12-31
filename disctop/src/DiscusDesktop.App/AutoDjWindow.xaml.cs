using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using DiscusDesktop.Core;

namespace DiscusDesktop.App;

/// <summary>The Auto DJ page: start and stop it, say where the mood goes, and see what comes next, why, and how it comes in.</summary>
public partial class AutoDjWindow : Window
{
    private readonly MainWindow _main;
    private readonly DispatcherTimer _counting = new() { Interval = TimeSpan.FromSeconds(5) };
    private bool _drawing, _ready;

    internal AutoDjWindow(MainWindow main)
    {
        InitializeComponent();
        _main = main;
        Owner = main;
        SourceInitialized += (_, _) => ThemeManager.ApplyTitleBar(this);
        (main.DjAim switch { DjAim.CalmDown => Calmer, DjAim.BuildUp => Livelier, _ => Same }).IsChecked = true;
        _ready = true;
        main.DjChanged += DrawSoon;
        _counting.Tick += (_, _) => Count();
        _counting.Start();
        Closed += (_, _) =>
        {
            main.DjChanged -= DrawSoon;
            _counting.Stop();
        };
        Draw();
    }

    private void Start_Click(object sender, RoutedEventArgs e) => _main.RunFromPage(() => _main.StartDjAsync());

    private void Surprise_Click(object sender, RoutedEventArgs e) => _main.RunFromPage(() => _main.StartDjAsync(surprise: true));

    private void Stop_Click(object sender, RoutedEventArgs e) => _main.StopDj();

    private void Aim_Checked(object sender, RoutedEventArgs e)
    {
        if (_ready)
            _main.RunFromPage(() => _main.AimDjAsync(Enum.Parse<DjAim>((string)((RadioButton)sender).Tag)));
    }

    /// <summary>One change of the queue raises several events: drawn once for all of them.</summary>
    private void DrawSoon()
    {
        if (_drawing)
            return;
        _drawing = true;
        Dispatcher.BeginInvoke(() =>
        {
            _drawing = false;
            Draw();
        }, DispatcherPriority.Background);
    }

    private void Draw()
    {
        var on = _main.DjOn;
        StartButton.Visibility = SurpriseButton.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        StopButton.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        SurpriseButton.Visibility = !on && _main.DjWouldStartFrom is not null ? Visibility.Visible : Visibility.Collapsed;
        StartButton.Content = _main.DjWouldStartFrom is { } song && !string.IsNullOrWhiteSpace(song.Title) ? $"Start from {Short(song.Title)}" : "Start";
        Says.Text = _main.DjSays;
        Says.Visibility = Says.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        Count();
        Rows.Children.Clear();
        if (!on)
            return;
        var rows = _main.DjRows();
        for (var i = 0; i < rows.Count; i++)
        {
            if (i == 1)
                Heading("Up next");
            else if (rows[i].Now)
                Heading("Now playing");
            Rows.Children.Add(Row(rows[i]));
        }
    }

    private static string Short(string title) => title.Length > 40 ? title[..38].TrimEnd() + "\u2026" : title;

    private void Heading(string text)
    {
        var heading = new TextBlock { Text = text, FontSize = 15, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, Rows.Children.Count == 0 ? 8 : 24, 0, 4) };
        AutomationProperties.SetHeadingLevel(heading, AutomationHeadingLevel.Level2);
        Rows.Children.Add(heading);
    }

    private void Count()
    {
        var (known, unreadable, all) = _main.DjCounts();
        Known.Text = all == 0 ? "Songs that are only on your server are measured as Auto DJ comes across them."
            : known + unreadable >= all && unreadable == 0 ? $"Tempo, key and mood are known for all {all:N0} songs on this PC."
            : $"Tempo, key and mood are known for {known:N0} of {all:N0} songs on this PC."
              + (known + unreadable < all ? " The rest are measured in the background while the PC is plugged in." : "")
              + (unreadable > 0 ? $" {unreadable:N0} could not be read." : "");
    }

    private Grid Row(DjRow item)
    {
        var (song, sound) = (item.Track, item.Sound);
        var row = new Grid { Margin = new Thickness(0, 6, 0, 6) };
        foreach (var width in new[] { new GridLength(48), new GridLength(1, GridUnitType.Star), new GridLength(176), GridLength.Auto })
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = width });

        var art = new Border { Width = 48, Height = 48, VerticalAlignment = VerticalAlignment.Top };
        art.SetResourceReference(Border.CornerRadiusProperty, "ControlRadius");
        art.SetResourceReference(Border.BackgroundProperty, "CoverPlaceholderBg");
        var note = Quiet("\u266A", 18);
        note.HorizontalAlignment = HorizontalAlignment.Center;
        var picture = new Grid { Clip = new RectangleGeometry(new Rect(0, 0, 48, 48), 6, 6) };
        picture.Children.Add(note);
        picture.Children.Add(new CoverImage { Pixels = 96, Stretch = Stretch.UniformToFill, Subject = song });
        art.Child = picture;
        row.Children.Add(art);

        var text = new StackPanel { Margin = new Thickness(12, 0, 16, 0), VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = song.Title, TextTrimming = TextTrimming.CharacterEllipsis, FontWeight = item.Now ? FontWeights.SemiBold : FontWeights.Normal });
        if (!string.IsNullOrWhiteSpace(song.Artist))
            text.Children.Add(Quiet(song.Artist, 12));
        var why = string.Join(". ", new[] { item.Now ? "" : song.Why.Length > 0 ? song.Why : "You queued this", item.Into }.Where(s => s.Length > 0));
        if (why.Length > 0 && !item.Now)
        {
            if (song.Why == item.Into)
                why = item.Into; // "Your transition" is reason and blend in one
            var line = Quiet(why, 12);
            line.ToolTip = why; // it can be longer than the row
            text.Children.Add(line);
        }
        Grid.SetColumn(text, 1);
        row.Children.Add(text);

        var facts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var tempo = sound is { HasBeat: true } ? $"{sound.Bpm:0} BPM" : "";
        var first = string.Join(" \u00B7 ", new[] { tempo, DjSound.KeyName(sound?.Key ?? -1) }.Where(s => s.Length > 0));
        facts.Children.Add(new TextBlock { Text = sound is null ? "Not measured yet" : first.Length > 0 ? first : "No steady beat", FontSize = 12 });
        if (sound is not null)
        {
            var mood = Quiet(sound.Mood, 12);
            mood.VerticalAlignment = VerticalAlignment.Center;
            var line = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 0) };
            var full = new Border { Width = 72, Height = 4, CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
            full.SetResourceReference(Border.BackgroundProperty, "TrackBrush");
            var part = new Border { Width = Math.Max(4, 72 * sound.Energy), Height = 4, CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left };
            part.SetResourceReference(Border.BackgroundProperty, "SubtleFg");
            full.Child = part;
            line.Children.Add(full);
            line.Children.Add(mood);
            facts.Children.Add(line);
        }
        Grid.SetColumn(facts, 2);
        row.Children.Add(facts);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        buttons.Children.Add(Button("More like this", $"More like {song.Title}: the songs after it are chosen again", () => _main.FollowInDjAsync(song)));
        // the one that is on is passed over with Next; its place stays empty so that the columns line up
        var skip = Button("Not this", $"Take {song.Title} out", () => _main.SkipInDjAsync(song));
        skip.Margin = new Thickness(0);
        skip.Visibility = item.Now ? Visibility.Hidden : Visibility.Visible;
        buttons.Children.Add(skip);
        Grid.SetColumn(buttons, 3);
        row.Children.Add(buttons);
        AutomationProperties.SetName(row, string.Join(", ", new[] { song.Title, song.Artist, first, sound?.Mood, why }.Where(s => !string.IsNullOrEmpty(s))));
        return row;
    }

    private Button Button(string text, string says, Func<Task> run)
    {
        var button = new Button { Content = text, ToolTip = says, Style = (Style)FindResource("Btn") };
        AutomationProperties.SetName(button, says);
        button.Click += (_, _) => _main.RunFromPage(run);
        return button;
    }

    private static TextBlock Quiet(string text, double size)
    {
        var block = new TextBlock { Text = text, FontSize = size, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        block.SetResourceReference(TextBlock.ForegroundProperty, "SubtleFg");
        return block;
    }
}
