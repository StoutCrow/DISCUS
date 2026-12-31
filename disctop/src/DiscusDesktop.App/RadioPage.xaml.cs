using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DiscusDesktop.Core;

namespace DiscusDesktop.App;

/// <summary>The Radio tab: saved stations, the free directory, and a station added by its address. Nothing is asked of the
/// internet until a search or an address is entered.</summary>
public partial class RadioPage : UserControl
{
    private sealed class Row(Station station, bool saved) : INotifyPropertyChanged
    {
        private bool _saved = saved;

        public event PropertyChangedEventHandler? PropertyChanged;
        public Station Station => station;
        public bool Saved
        {
            get => _saved;
            set
            {
                _saved = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
            }
        }
        public string Glyph => Saved ? "\uEB52" : "\uEB51";
        public string KeepName => Saved ? $"Remove {Station.Name} from saved stations" : $"Save {Station.Name}";
        public string PlayName => $"Play {Station.Name}";
        public override string ToString() => Station.Name;
    }

    private readonly MainWindow _main;
    private List<Station>? _results; // null: the saved stations show
    private string _asked = "";
    private int _token;

    public RadioPage(MainWindow main)
    {
        InitializeComponent();
        _main = main;
        Show();
    }

    /// <summary>On coming back to the tab: a station whose heart was taken away leaves the saved list only now.</summary>
    internal void Refresh()
    {
        if (_results is null)
            Show();
    }

    internal bool GoBack()
    {
        if (_results is null)
            return false;
        Back_Click(this, new RoutedEventArgs());
        return true;
    }

    private void Show()
    {
        var stations = _results ?? [.. _main.AirSaved.Stations];
        var keep = List.SelectedIndex;
        List.ItemsSource = stations.Select(s => new Row(s, _main.AirSaved.IsSaved(s))).ToList();
        List.SelectedIndex = Math.Min(keep, stations.Count - 1);
        BackButton.Visibility = _results is null ? Visibility.Collapsed : Visibility.Visible;
        Heading.Text = _results is null ? "Saved stations" : $"Stations for \u201C{_asked}\u201D";
        Empty.Text = stations.Count > 0 ? ""
            : _results is null ? "No saved stations yet. Search above, or add one by its address, then press the heart to keep it."
            : "No stations found. Try another name or style, such as jazz or news.";
    }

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
            var found = await _main.Airwaves.FindStationsAsync(query);
            if (token != _token)
                return;
            _results = found;
            Status.Text = "";
            List.SelectedIndex = -1;
            Show();
        }
        catch (Exception ex) when (MainWindow.IsAirTrouble(ex))
        {
            if (token == _token)
                Status.Text = "The station directory could not be reached. Press Search to try again.";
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

    private void Back_Click(object sender, RoutedEventArgs e)
    {
        _token++;
        _results = null;
        Status.Text = "";
        Show();
        List.Focus();
    }

    private async void Add_Click(object sender, RoutedEventArgs e)
    {
        if (PromptWindow.AskName(_main, "Add a station", "The station's address (a stream, .pls or .m3u):", "", "Add") is not { } address)
            return;
        var token = ++_token;
        Status.Text = "Reaching the station...";
        try
        {
            var station = await _main.Airwaves.StationAtAsync(address);
            Keep(station, true);
            _results = null;
            if (token == _token)
                Status.Text = $"Added {station.Name}.";
            Show();
            _main.PlayStation(station);
        }
        catch (Exception ex) when (MainWindow.IsAirTrouble(ex))
        {
            if (token == _token)
                Status.Text = $"Could not add that station. {ex.Message}";
        }
    }

    private void Keep(Station station, bool keep)
    {
        try
        {
            _main.AirSaved.Keep(station, keep);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Status.Text = $"Not saved: {ex.Message}";
        }
    }

    private void Keep_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is Row row)
        {
            Keep(row.Station, !row.Saved);
            row.Saved = _main.AirSaved.IsSaved(row.Station);
        }
    }

    private void Play_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is Row row)
            _main.PlayStation(row.Station);
    }

    private void List_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left && !MainWindow.OnButton(e.OriginalSource) && (e.OriginalSource as FrameworkElement)?.DataContext is Row row)
            _main.PlayStation(row.Station);
    }

    private void List_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && List.SelectedItem is Row row)
        {
            _main.PlayStation(row.Station);
            e.Handled = true;
        }
    }
}
