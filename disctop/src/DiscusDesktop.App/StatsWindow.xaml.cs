using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DiscusDesktop.Core;

namespace DiscusDesktop.App;

/// <summary>What has been played: totals, and the songs and artists played most.</summary>
public partial class StatsWindow : Window
{
    private readonly PlayHistory _history;

    internal StatsWindow(Window owner, PlayHistory history)
    {
        _history = history;
        InitializeComponent();
        Owner = owner;
        _history.Refresh();
        Source.Text = string.IsNullOrWhiteSpace(App.Settings.HistoryFolder)
            ? "Counted on this PC only. Choose a shared folder in Settings to add plays from your phone."
            : "Counted on this PC and on devices that write to your shared folder.";
        var area = SystemParameters.WorkArea;
        Height = Math.Min(Height, area.Height * 0.92);
        MinHeight = Math.Min(MinHeight, Height);
        Month.IsChecked = true;
        SourceInitialized += (_, _) => ThemeManager.ApplyTitleBar(this);
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
                Close();
        };
    }

    private void Period_Checked(object sender, RoutedEventArgs e)
    {
        var days = int.Parse((string)((RadioButton)sender).Tag);
        var s = _history.Summarize(days == 0 ? DateTime.MinValue : DateTime.Now.AddDays(-days));
        var time = s.Time.TotalHours >= 1 ? $"{(int)s.Time.TotalHours} h {s.Time.Minutes} min" : s.Time.TotalMinutes >= 1 ? $"{(int)s.Time.TotalMinutes} min" : "under a minute";
        Totals.Text = s.Plays == 0 ? "Nothing played in this time yet." : $"{s.Plays} {Word(s.Plays)}, {time}";
        SongsTitle.Visibility = ArtistsTitle.Visibility = s.Plays == 0 ? Visibility.Collapsed : Visibility.Visible;
        Songs.ItemsSource = s.Songs.Select(c => Row(
            string.IsNullOrWhiteSpace(c.Last.Song.Artist) ? c.Last.Song.Title : $"{c.Last.Song.Title} · {c.Last.Song.Artist}", c.Plays)).ToList();
        Artists.ItemsSource = s.Artists.Select(a => Row(a.Name, a.Plays)).ToList();
    }

    private static string Word(int plays) => plays == 1 ? "play" : "plays";

    private DockPanel Row(string name, int plays)
    {
        var row = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
        var count = new TextBlock { Text = $"{plays} {Word(plays)}", Margin = new Thickness(12, 0, 0, 0) };
        count.SetResourceReference(TextBlock.ForegroundProperty, "SubtleFg");
        System.Windows.Documents.Typography.SetNumeralAlignment(count, FontNumeralAlignment.Tabular);
        DockPanel.SetDock(count, Dock.Right);
        row.Children.Add(count);
        row.Children.Add(new TextBlock { Text = name, TextTrimming = TextTrimming.CharacterEllipsis });
        return row;
    }
}