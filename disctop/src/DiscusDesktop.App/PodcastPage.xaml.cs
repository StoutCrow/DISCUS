using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DiscusDesktop.Core;

namespace DiscusDesktop.App;

/// <summary>The Podcasts tab: subscriptions, the free search, and one show's episodes. A subscribed show keeps its last list,
/// so a dead feed still shows its episodes. Feeds are fetched only when a show is opened here.</summary>
public partial class PodcastPage : UserControl
{
    private sealed class Row(Episode episode, string line) : INotifyPropertyChanged
    {
        private string _line = line;

        public event PropertyChangedEventHandler? PropertyChanged;
        public Episode Episode => episode;
        public string Line
        {
            get => _line;
            set
            {
                if (_line == value)
                    return;
                _line = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Line)));
            }
        }
        public string PlayName => $"Play {Episode.Title}";
        public string MoreName => $"More for {Episode.Title}";
        public override string ToString() => $"{Episode.Title}, {Line}";
    }

    private readonly MainWindow _main;
    private List<Show>? _results;
    private Show? _show;
    private string _asked = "";
    private int _token;
    private List<Episode>? _listed; // whose rows are on screen

    public PodcastPage(MainWindow main)
    {
        InitializeComponent();
        _main = main;
        Draw();
    }

    internal void Draw()
    {
        var subscribed = _show is not null && _main.AirSaved.Subscribed(_show.Feed) is not null;
        Header.Visibility = _show is null ? Visibility.Collapsed : Visibility.Visible;
        FindBar.Visibility = _show is null ? Visibility.Visible : Visibility.Collapsed;
        Episodes.Visibility = Header.Visibility;
        Results.Visibility = _show is null && _results is not null ? Visibility.Visible : Visibility.Collapsed;
        Tiles.Visibility = _show is null && _results is null ? Visibility.Visible : Visibility.Collapsed;
        BackButton.Visibility = _show is null && _results is null ? Visibility.Collapsed : Visibility.Visible;
        BackButton.Content = _show is not null && _results is not null ? "\u2039  Results" : "\u2039  Podcasts";
        Heading.Text = _show is not null ? "" : _results is null ? "Your podcasts" : $"Podcasts for \u201C{_asked}\u201D";

        if (_show is { } show)
        {
            HeaderArt.Url = show.Art;
            ShowTitle.Text = show.Title;
            ShowSubtitle.Text = string.Join(" \u00B7 ", new[] { show.Author, Count(show.Episodes.Count) }.Where(s => !string.IsNullOrEmpty(s)));
            SubscribeButton.Content = subscribed ? "Unsubscribe" : "Subscribe";
            PlayButton.IsEnabled = show.Episodes.Count > 0;
            if (ReferenceEquals(_listed, show.Episodes))
                DrawPlaces();
            else
            {
                var keep = (Episodes.SelectedItem as Row)?.Episode.Id;
                var rows = show.Episodes.Select(e => new Row(e, Line(show, e))).ToList();
                Episodes.ItemsSource = rows;
                Episodes.SelectedItem = rows.Find(r => r.Episode.Id == keep);
                _listed = show.Episodes;
            }
            Empty.Text = show.Episodes.Count > 0 || Status.Text.Length > 0 ? "" : "This feed has no episodes to play.";
            return;
        }
        Tiles.ItemsSource = _main.AirSaved.Shows.OrderBy(s => s.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
        Results.ItemsSource = _results;
        Empty.Text = _results is { Count: 0 } ? "No podcasts found. Try another word."
            : _results is null && _main.AirSaved.Shows.Count == 0
                ? "No podcasts yet. Search above, or add one by its feed address, then press Subscribe." : "";
    }

    /// <summary>How far each episode got, changed in place: this runs while one plays, and must not move the list or the focus.</summary>
    internal void DrawPlaces()
    {
        if (_show is { } show && ReferenceEquals(_listed, show.Episodes))
            foreach (Row row in Episodes.Items)
                row.Line = Line(show, row.Episode);
    }

    internal bool GoBack()
    {
        if (_show is null && _results is null)
            return false;
        Back_Click(this, new RoutedEventArgs());
        return true;
    }

    private static string Count(int n) => n == 0 ? "" : n == 1 ? "1 episode" : $"{n} episodes";

    private string Line(Show show, Episode e)
    {
        var at = _main.AirSaved.Progress(show.Feed, e);
        var parts = new List<string>();
        if (e.Published is { } date)
            parts.Add(date.LocalDateTime.ToString(date.Year == DateTime.Now.Year ? "d MMM" : "d MMM yyyy", CultureInfo.CurrentCulture));
        if (at is { Seconds: > 0 } && e.Seconds > at.Seconds)
            parts.Add($"{Math.Max(1, (int)((e.Seconds - at.Seconds) / 60))} min left");
        else if (e.Seconds > 0)
            parts.Add($"{Math.Max(1, (int)Math.Round(e.Seconds / 60))} min");
        if (at is { Played: true, Seconds: 0 })
            parts.Add("Played");
        else if (at is { Seconds: > 0 } && e.Seconds <= at.Seconds)
            parts.Add("Started");
        return string.Join(" \u00B7 ", parts);
    }

    // ---- finding ----

    internal async void Search(string query)
    {
        query = query.Trim();
        if (query.Length == 0)
            return;
        Query.Text = _asked = query;
        var token = ++_token;
        Status.Text = "Searching...";
        Empty.Text = "";
        try
        {
            var found = await _main.Airwaves.FindShowsAsync(query);
            if (token != _token)
                return;
            _results = found;
            _show = null;
            Status.Text = "";
            Draw();
        }
        catch (Exception ex) when (MainWindow.IsAirTrouble(ex))
        {
            if (token == _token)
                Status.Text = "Podcast search could not be reached. Press Search to try again.";
        }
    }

    private void Search_Click(object sender, RoutedEventArgs e) => Search(Query.Text);

    private void Query_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
            Search(Query.Text);
    }

    private void Query_TextChanged(object sender, TextChangedEventArgs e) =>
        QueryHint.Visibility = Query.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;

    private void Add_Click(object sender, RoutedEventArgs e)
    {
        if (PromptWindow.AskName(_main, "Add a podcast", "The podcast's feed address:", "", "Add") is not { } address)
            return;
        address = address.Contains("://") ? address : "https://" + address;
        Open(new Show(address, address, null, null, []), subscribe: true);
    }

    // ---- one show ----

    /// <summary>Shows what is known at once, then reads the feed again.</summary>
    internal async void Open(Show show, bool subscribe = false)
    {
        var token = ++_token;
        var kept = _main.AirSaved.Subscribed(show.Feed);
        _show = kept ?? show;
        Status.Text = "Reading the feed...";
        Episodes.SelectedIndex = -1;
        Draw();
        try
        {
            var fresh = await _main.Airwaves.FeedAsync(show.Feed);
            if (token != _token)
                return;
            Status.Text = "";
            _show = subscribe || kept is not null ? Save(() => _main.AirSaved.Subscribe(fresh)) ?? fresh : fresh;
            Draw();
        }
        catch (Exception ex) when (MainWindow.IsAirTrouble(ex))
        {
            if (token != _token)
                return;
            if (subscribe && kept is null)
            {
                _show = null; // nothing was added
                Draw();
            }
            Status.Text = $"Could not read the feed. {ex.Message}" + (kept is { Episodes.Count: > 0 } ? " Showing the last list." : "");
            Empty.Text = "";
        }
    }

    private T? Save<T>(Func<T> change) where T : class
    {
        try
        {
            return change();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Status.Text = $"Not saved: {ex.Message}";
            return null;
        }
    }

    private void Save(Action change) => Save<object>(() => { change(); return this; });

    private void Subscribe_Click(object sender, RoutedEventArgs e)
    {
        if (_show is not { } show)
            return;
        if (_main.AirSaved.Subscribed(show.Feed) is null)
            Save(() => _main.AirSaved.Subscribe(show));
        else
            Save(() => _main.AirSaved.Unsubscribe(show.Feed));
        Draw();
    }

    private void Refresh_Click(object sender, RoutedEventArgs e)
    {
        if (_show is { } show)
            Open(show);
    }

    private void Back_Click(object sender, RoutedEventArgs e)
    {
        _token++;
        Status.Text = "";
        if (_show is not null)
            _show = null;
        else
            _results = null;
        Draw();
        (_results is null ? Tiles : Results).Focus();
    }

    private void Shows_Click(object sender, MouseButtonEventArgs e)
    {
        if ((e.OriginalSource as FrameworkElement)?.DataContext is Show show)
            Open(show);
    }

    private void Shows_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && ((ListBox)sender).SelectedItem is Show show)
        {
            Open(show);
            Episodes.Focus(); // the list it was pressed in has gone
            e.Handled = true;
        }
    }

    // ---- episodes ----

    private void Play(Episode episode)
    {
        if (_show is { } show)
            _main.PlayEpisode(show, episode);
    }

    /// <summary>The one left half way, or else the newest not yet heard.</summary>
    private void PlayShow_Click(object sender, RoutedEventArgs e)
    {
        if (_show is not { Episodes.Count: > 0 } show)
            return;
        Play(show.Episodes.FirstOrDefault(x => _main.AirSaved.Progress(show.Feed, x) is { Seconds: > 0 })
            ?? show.Episodes.FirstOrDefault(x => _main.AirSaved.Progress(show.Feed, x) is not { Played: true })
            ?? show.Episodes[0]);
    }

    private void Play_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is Row row)
            Play(row.Episode);
    }

    private void More_Click(object sender, RoutedEventArgs e)
    {
        if (_show is not { } show || sender is not Button { DataContext: Row row } button)
            return;
        var played = _main.AirSaved.Progress(show.Feed, row.Episode)?.Played == true;
        var item = new MenuItem { Header = played ? "Mark as not played" : "Mark as played" };
        item.Click += (_, _) =>
        {
            Save(() => _main.AirSaved.SetPlayed(show.Feed, row.Episode, !played));
            Draw();
        };
        var menu = new ContextMenu { PlacementTarget = button };
        menu.Items.Add(item);
        menu.IsOpen = true;
    }

    private void Episodes_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left && !MainWindow.OnButton(e.OriginalSource) && (e.OriginalSource as FrameworkElement)?.DataContext is Row row)
            Play(row.Episode);
    }

    private void Episodes_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && Episodes.SelectedItem is Row row)
        {
            Play(row.Episode);
            e.Handled = true;
        }
    }
}
