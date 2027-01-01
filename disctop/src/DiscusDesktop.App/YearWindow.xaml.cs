using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DiscusDesktop.Core;

namespace DiscusDesktop.App;

/// <summary>A year of listening on this PC and the phone: totals, favourites and when the listening happened. It always says
/// which days the figures cover, as the history is younger than a year.</summary>
public partial class YearWindow : Window
{
    private readonly PlayHistory _history;
    private readonly IReadOnlyList<CollectionStats.Entry> _shelf;
    private readonly PlayMonths _months;
    private readonly string _steamAsOf = "";
    private UIElement[]? _chart;

    internal YearWindow(MainWindow owner, PlayHistory history)
    {
        _history = history;
        (_shelf, _months) = owner.CountShelf();
        if (owner.Steam.ReadAt is { } read)
            _steamAsOf = $" Steam hours are as of {read.LocalDateTime:d}; Refresh in From other apps reads them again.";
        InitializeComponent();
        Owner = owner;
        _history.Refresh();
        Source.Text = (string.IsNullOrWhiteSpace(App.Settings.HistoryFolder)
            ? "Counted on this PC only. Choose a shared folder in Settings to add plays from your phone."
            : "Counted on this PC and on devices that write to your shared folder.") + " Nothing here is sent online.";
        var years = _history.Years()
            .Union(CollectionStats.GameYears(_shelf, _months))
            .Union(_shelf.Where(e => e.Work.Status == "finished" && e.Work.Day is not null).Select(e => e.Work.Day!.Value.Year))
            .OrderDescending().ToList();
        YearsBox.Visibility = years.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var year in years)
        {
            var choice = new RadioButton
            {
                Content = year.ToString(CultureInfo.CurrentCulture), Tag = year, GroupName = "Year", Style = (Style)FindResource("Segment"),
            };
            choice.Checked += (_, _) => Fill((int)choice.Tag);
            YearChoice.Children.Add(choice);
        }
        if (years.Count > 0)
            ((RadioButton)YearChoice.Children[0]).IsChecked = true;
        else
        {
            Headline.Text = "Nothing played yet";
            Source.Text += " Games count once you give one a status with a day, or play it after Disctop has seen its play time.";
            Counts.Text = "Play some music and it is counted here.";
            Span.Visibility = Visibility.Collapsed;
            SaveButtons.Visibility = Visibility.Collapsed;
        }
        SourceInitialized += (_, _) => ThemeManager.ApplyTitleBar(this);
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
                Close();
        };
    }

    private void Fill(int year)
    {
        Sections.Children.Clear();
        _chart = null;
        var summary = CollectionStats.YearInMedia(_history, _shelf, _months, year);
        var mediaRows = Section("Year in Media");
        void MediaRow(string label, string value)
        {
            var r = Row(0, new GridLength(1, GridUnitType.Star));
            r.Children.Add(Cell(label, 1));
            var v = Cell(value, 2, quiet: true);
            v.Margin = new Thickness(12, 0, 0, 0);
            r.Children.Add(v);
            mediaRows.Children.Add(r);
        }
        MediaRow("Movies & TV finished", summary.MoviesFinished.ToString(CultureInfo.CurrentCulture));
        MediaRow("Games finished", summary.GamesFinished.ToString(CultureInfo.CurrentCulture));
        MediaRow("Books finished", summary.BooksFinished.ToString(CultureInfo.CurrentCulture));
        MediaRow("Music played", summary.MusicPlays > 0 ? $"{Count(summary.MusicPlays, "play")} ({Spent(summary.MusicTime)})" : "0 plays");

        if (_history.Year(year, DateTime.Today) is not { } y)
        {
            Span.Visibility = Visibility.Collapsed; // a year with games and no music
            Headline.Text = $"{year}";
            Counts.Text = "No music played this year.";
            Games(year);
            return;
        }
        Span.Visibility = Visibility.Visible;
        Span.Text = SpanText(y);
        Headline.Text = $"{Spent(y.Time)} of music";
        Counts.Text = $"{Count(y.Plays, "play")}, {Count(y.SongCount, "song")}, {Count(y.ArtistCount, "artist")}. "
            + $"Music on {Count(y.DaysWithMusic, "day")}.";
        List("Top songs", y.Songs);
        List("Top artists", y.Artists);
        List("Top albums", y.Albums);
        Games(year);
        if (y.Periods.Count > 1)
            Chart(y);
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var year = YearChoice.Children.OfType<RadioButton>().FirstOrDefault(c => c.IsChecked == true)?.Tag;
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Save your year as a picture", Filter = "PNG picture|*.png", FileName = $"Year in music {year}.png",
        };
        if (dialog.ShowDialog(this.Shown()) != true)
            return;
        try
        {
            using var file = System.IO.File.Create(dialog.FileName);
            Picture().Save(file);
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, $"The picture could not be saved: {ex.Message}", Title);
        }
    }

    private void Tour_Click(object sender, RoutedEventArgs e)
    {
        if (YearChoice.Children.OfType<RadioButton>().FirstOrDefault(c => c.IsChecked == true)?.Tag is not int year
            || _history.Year(year, DateTime.Today, top: 26) is not { Artists.Count: > 0 } y)
        {
            MessageBox.Show(this, "No music was played that year.", Title);
            return;
        }
        Posters.Save(this.Shown(), Posters.Tour(year, y.Artists.Select(a => a.Name).ToList(), $"{Count(y.Plays, "play")} \u00b7 {Spent(y.Time)}"),
            $"Tour poster {year}");
    }

    private void Receipt_Click(object sender, RoutedEventArgs e)
    {
        var from = DateTime.Today.AddDays(-29);
        var month = _history.Summarize(from, 12);
        if (month.Plays == 0)
        {
            MessageBox.Show(this, "Nothing was played in the last 30 days.", Title);
            return;
        }
        var songs = month.Songs.Select(s => (s.Last.Song.Artist is { Length: > 0 } by ? $"{s.Last.Song.Title} - {by}" : s.Last.Song.Title, s.Plays)).ToList();
        Posters.Save(this.Shown(), Posters.Receipt($"{from:d} to {DateTime.Today:d}", songs, month.Plays, month.Time),
            $"Listening receipt {DateTime.Today:yyyy-MM-dd}", scale: 3);
    }

    /// <summary>The whole year at twice the screen size, without the day by day chart.</summary>
    private PngBitmapEncoder Picture()
    {
        const double edge = 32;
        var chart = _chart ?? [];
        foreach (var part in chart)
            part.Visibility = Visibility.Collapsed;
        try
        {
            Card.UpdateLayout();
            var size = new Size(Card.ActualWidth + 2 * edge, Card.ActualHeight + 2 * edge);
            var drawing = new DrawingVisual();
            using (var dc = drawing.RenderOpen())
            {
                dc.DrawRectangle(Background, null, new Rect(size));
                var card = new VisualBrush(Card) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top };
                dc.DrawRectangle(card, null, new Rect(edge, edge, Card.ActualWidth, Card.ActualHeight));
            }
            var bitmap = new RenderTargetBitmap((int)(size.Width * 2), (int)(size.Height * 2), 192, 192, PixelFormats.Pbgra32);
            bitmap.Render(drawing);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bitmap));
            return png;
        }
        finally
        {
            foreach (var part in chart)
                part.Visibility = Visibility.Visible;
        }
    }

    private static string SpanText(PlayHistory.YearReview y)
    {
        var from = y.From.ToString("MMMM d", CultureInfo.CurrentCulture);
        var to = y.To.ToString("MMMM d, yyyy", CultureInfo.CurrentCulture);
        var days = y.From == y.To ? to : $"{from} to {to}";
        if (y.StartedLate)
            return $"{days}. Your listening history starts on {from}, so this is not the whole year.";
        return y.Unfinished ? $"{days}. The year so far." : $"All of {y.Year}.";
    }

    private void List(string title, IReadOnlyList<PlayHistory.Top> items)
    {
        if (items.Count == 0)
            return;
        var rows = Section(title);
        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            var row = Row(28, new GridLength(1, GridUnitType.Star));
            row.Children.Add(Cell((i + 1).ToString(CultureInfo.CurrentCulture), 0, quiet: true));
            var name = Cell(item.Name, 1);
            if (!string.IsNullOrWhiteSpace(item.Detail))
            {
                var detail = new Run($"   {item.Detail}");
                detail.SetResourceReference(TextElement.ForegroundProperty, "SubtleFg");
                name.Inlines.Add(detail);
            }
            row.Children.Add(name);
            var plays = Cell(Count(item.Plays, "play"), 2, quiet: true);
            plays.Margin = new Thickness(12, 0, 0, 0);
            row.Children.Add(plays);
            row.ToolTip = string.IsNullOrWhiteSpace(item.Detail) ? item.Name : $"{item.Name}, {item.Detail}";
            rows.Children.Add(row);
        }
    }

    private void Games(int year)
    {
        var games = CollectionStats.Games(_shelf, _months, year);
        if (games.Count == 0)
            return;
        var rows = Section("Top games");
        for (var i = 0; i < games.Count; i++)
        {
            var game = games[i];
            var row = Row(28, new GridLength(1, GridUnitType.Star));
            row.Children.Add(Cell((i + 1).ToString(CultureInfo.CurrentCulture), 0, quiet: true));
            row.Children.Add(Cell(game.Title.Name, 1));
            var status = game.Day is { } day
                ? $"{TitleWork.Statuses(OwnedTitle.Game).First(s => s.Word == game.Status).Name} {day.ToString("MMM d", CultureInfo.CurrentCulture)}" : null;
            var said = Cell(string.Join(" \u00b7 ", new[] { status, game.Minutes > 0 ? PlayTime.Text(game.Minutes) : null }.Where(s => s is not null)), 2, quiet: true);
            said.Margin = new Thickness(12, 0, 0, 0);
            row.Children.Add(said);
            row.ToolTip = game.Title.Name;
            rows.Children.Add(row);
        }
        if (_months.Since is { } since)
        {
            var note = new TextBlock { Text = $"{(games.Any(g => g.Minutes > 0) ? $"Hours are those played in {year}. " : "")}Play time is counted from {since.ToString("MMMM d, yyyy", CultureInfo.CurrentCulture)}.{_steamAsOf}",
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
            note.SetResourceReference(TextBlock.ForegroundProperty, "SubtleFg");
            rows.Children.Add(note);
        }
    }

    /// <summary>Time listened per day or month, as thin bars against the longest.</summary>
    private void Chart(PlayHistory.YearReview y)
    {
        var rows = Section(y.ByDay ? "Day by day" : "Month by month");
        _chart = [Sections.Children[^2], rows]; // the heading and its rows
        var most = Math.Max(1, y.Periods.Max(p => p.Time.TotalSeconds));
        foreach (var (start, time) in y.Periods)
        {
            var label = start.ToString(y.ByDay ? "MMM d" : "MMMM", CultureInfo.CurrentCulture);
            var row = Row(88, new GridLength(1, GridUnitType.Star));
            row.Children.Add(Cell(label, 0, quiet: true));
            var share = time.TotalSeconds / most;
            var track = new Grid { VerticalAlignment = VerticalAlignment.Center };
            track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(share, GridUnitType.Star) });
            track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1 - share, GridUnitType.Star) });
            if (share > 0)
            {
                var bar = new Border { Height = 4, CornerRadius = new CornerRadius(2), MinWidth = 2 };
                bar.SetResourceReference(Border.BackgroundProperty, "AccentBrush");
                track.Children.Add(bar);
            }
            Grid.SetColumn(track, 1);
            row.Children.Add(track);
            var spent = Cell(time > TimeSpan.Zero ? Spent(time) : "none", 2, quiet: true);
            spent.MinWidth = 88;
            spent.TextAlignment = TextAlignment.Right;
            row.Children.Add(spent);
            AutomationProperties.SetName(row, $"{label}: {spent.Text}");
            rows.Children.Add(row);
        }
    }

    private StackPanel Section(string title) => Section(Sections, title);

    internal static StackPanel Section(Panel into, string title)
    {
        var heading = new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, FontSize = 15, Margin = new Thickness(0, 28, 0, 6) };
        AutomationProperties.SetHeadingLevel(heading, AutomationHeadingLevel.Level2);
        var rows = new StackPanel();
        AutomationProperties.SetName(rows, title);
        into.Children.Add(heading);
        into.Children.Add(rows);
        return rows;
    }

    internal static Grid Row(double first, GridLength middle)
    {
        var row = new Grid { Margin = new Thickness(0, 3, 0, 3), Background = System.Windows.Media.Brushes.Transparent };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(first) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = middle });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        return row;
    }

    internal static TextBlock Cell(string text, int column, bool quiet = false)
    {
        var cell = new TextBlock(new Run(text)) { TextTrimming = TextTrimming.CharacterEllipsis };
        Typography.SetNumeralAlignment(cell, FontNumeralAlignment.Tabular);
        if (quiet)
            cell.SetResourceReference(TextBlock.ForegroundProperty, "SubtleFg");
        Grid.SetColumn(cell, column);
        return cell;
    }

    private static string Spent(TimeSpan time) => time.TotalHours >= 1 ? $"{(int)time.TotalHours:N0} h {time.Minutes} min"
        : time.TotalMinutes >= 1 ? $"{(int)time.TotalMinutes} min" : "Under a minute";

    private static string Count(int n, string what) => $"{n:N0} {what}{(n == 1 ? "" : "s")}";
}
