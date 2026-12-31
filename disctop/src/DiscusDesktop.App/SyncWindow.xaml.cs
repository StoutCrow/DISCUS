using System.ComponentModel;
using System.Diagnostics;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using DiscusDesktop.Core;
using DiscusDesktop.Core.Subsonic;
using DiscusDesktop.Core.Sync;

namespace DiscusDesktop.App;

/// <summary>Copies a playlist to or from another server or Spotify: compare first, then apply what is ticked.</summary>
public partial class SyncWindow : Window
{
    private readonly LibraryGroup? _playlist;
    private readonly LibraryService _service;
    private readonly HttpClient _http;
    private readonly MainWindow _main;
    private readonly CancellationTokenSource _closed = new();
    private readonly List<(CheckBox Box, SyncRow Row)> _choices = [];
    private readonly List<(CheckBox Box, int Index)> _removals = [];
    private (SyncPlan Plan, IPlaylistTarget Target)? _ready;
    private int _unread; // songs of the source playlist that could not be read
    private bool _writing;

    /// <param name="playlist">The playlist selected in the app; null when there is none, and then songs can only be brought here.</param>
    public SyncWindow(Window owner, LibraryGroup? playlist, LibraryService service, HttpClient http)
    {
        InitializeComponent();
        Owner = owner;
        _main = (MainWindow)owner;
        Title = playlist is null ? "Bring a playlist here" : $"Sync {playlist.Name}";
        (_playlist, _service, _http) = (playlist, service, http);
        Send.IsEnabled = playlist is not null;
        Bring.IsEnabled = service.Client is not null;
        if (!Send.IsEnabled)
            Bring.IsChecked = true;
        if (App.Settings is { SyncServerUrl: { Length: > 0 } url, SyncUsername: { Length: > 0 } user })
        {
            UrlBox.Text = url;
            UserBox.Text = user;
            PassBox.Password = CredentialStore.Read(Target(url, user), user) ?? "";
        }
        ClientIdBox.Text = App.Settings.SpotifyClientId ?? "";
        RedirectBox.Text = SpotifyAuth.RedirectUri;
        ShowDisconnect();
        UrlBox.TextChanged += (_, _) => Forget();
        UserBox.TextChanged += (_, _) => Forget();
        PassBox.PasswordChanged += (_, _) => Forget();
        ClientIdBox.TextChanged += (_, _) =>
        {
            Forget();
            ShowDisconnect();
        };
        SourceInitialized += (_, _) => ThemeManager.ApplyTitleBar(this);
        Loaded += (_, _) => (UrlBox.Text.Length == 0 ? (Control)UrlBox : CompareButton).Focus();
        Closed += (_, _) => _closed.Cancel();
    }

    // its own name, so it can never overwrite the main login
    private static string Target(string url, string user) => $"sync:{user}@{url}";

    private void Choice_Changed(object sender, RoutedEventArgs e)
    {
        if (ApplyButton is null)
            return; // still loading
        var spotify = Spotify.IsChecked == true;
        ServerFields.Visibility = spotify ? Visibility.Collapsed : Visibility.Visible;
        SpotifyFields.Visibility = spotify ? Visibility.Visible : Visibility.Collapsed;
        Forget();
    }

    /// <summary>A preview only stands for what was on screen when it was made.</summary>
    private void Forget()
    {
        if (ApplyButton is null)
            return;
        _ready = null;
        _choices.Clear();
        _removals.Clear();
        Results.Children.Clear();
        SelectionButtons.Visibility = Visibility.Collapsed;
        ApplyButton.IsEnabled = false;
        Status.Text = "";
    }

    private void ShowDisconnect() => DisconnectButton.Visibility =
        CredentialStore.Read(SpotifyLogin.Name, ClientIdBox.Text.Trim()) is null ? Visibility.Collapsed : Visibility.Visible;

    private void Disconnect_Click(object sender, RoutedEventArgs e)
    {
        CredentialStore.Delete(SpotifyLogin.Name);
        Forget();
        ShowDisconnect();
        Status.Text = "Disconnected. The saved Spotify sign-in was removed from this PC.";
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        e.Cancel = _writing; // closing half way through a write would hide how it ended
        base.OnClosing(e);
    }

    private async void Compare_Click(object sender, RoutedEventArgs e) => await RunAsync(async () =>
    {
        var other = await ConnectAsync();
        if (Bring.IsChecked != true)
        {
            var songs = await OursAsync();
            await PreviewAsync(songs, other, _playlist!.Name);
            return;
        }
        var lists = await other.PlaylistsAsync(_closed.Token);
        // the one with the selected playlist's name comes first
        Pick(other, lists.OrderByDescending(p => p.Name.Equals(_playlist?.Name, StringComparison.OrdinalIgnoreCase)).ToList());
    });

    /// <summary>Runs one step with the form locked and any failure said in words.</summary>
    private async Task RunAsync(Func<Task> step)
    {
        Forget();
        Form.IsEnabled = false;
        BusyBar.Visibility = Visibility.Visible;
        Status.Text = "Reading...";
        try
        {
            await step();
        }
        catch (OperationCanceledException) when (_closed.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            Status.Text = Explain(ex);
        }
        finally
        {
            BusyBar.Visibility = Visibility.Collapsed;
            Form.IsEnabled = true;
        }
    }

    private async Task<IPlaylistTarget> ConnectAsync()
    {
        if (Spotify.IsChecked == true)
            return await ConnectSpotifyAsync();
        var url = SubsonicClient.NormalizeUrl(UrlBox.Text);
        var user = UserBox.Text.Trim();
        var pass = PassBox.Password;
        if (url.Length == 0 || user.Length == 0 || pass.Length == 0)
            throw new SyncException("Enter the other server's address, user name and password.");
        var client = new SubsonicClient(_http, new SubsonicCredentials { ServerUrl = url, Username = user, Password = pass });
        await client.PingAsync(_closed.Token);
        Keep(Target(url, user), user, pass);
        App.Settings.SyncServerUrl = url;
        App.Settings.SyncUsername = user;
        App.SaveSettings();
        return new SubsonicPlaylists(client);
    }

    private async Task<IPlaylistTarget> ConnectSpotifyAsync()
    {
        var spotify = await SpotifyLogin.ConnectAsync(_http, ClientIdBox.Text.Trim(), text => Status.Text = text, _closed.Token);
        ShowDisconnect();
        return spotify;
    }

    private static void Keep(string target, string user, string secret)
    {
        try
        {
            CredentialStore.Save(target, user, secret);
        }
        catch (InvalidOperationException ex)
        {
            throw new SyncException($"The sign-in could not be saved: {ex.Message}");
        }
    }

    private void Pick(IPlaylistTarget other, IReadOnlyList<SyncPlaylist> lists)
    {
        Status.Text = lists.Count == 0 ? "No playlists there that can be read." : "Choose the playlist to bring here.";
        foreach (var list in lists)
        {
            var button = new Button { Content = $"{list.Name}  ({list.Count})", Style = (Style)FindResource("MenuBtn") };
            System.Windows.Automation.AutomationProperties.SetName(button, list.Name);
            button.Click += async (_, _) => await RunAsync(() => BringAsync(other, list));
            Results.Children.Add(button);
        }
    }

    private async Task BringAsync(IPlaylistTarget other, SyncPlaylist list)
    {
        var songs = await other.SongsAsync(list.Id, _closed.Token);
        if (songs.Count == 0)
            throw new SyncException($"{list.Name} has no songs that can be read.");
        _unread = Math.Max(0, list.Count - songs.Count);
        await PreviewAsync(songs, new SubsonicPlaylists(_service.Client!), list.Name);
    }

    private async Task<IReadOnlyList<SyncSong>> OursAsync()
    {
        var playlist = _playlist!;
        var result = await _service.PlaylistTracksAsync(playlist, _closed.Token);
        // an empty answer with a message is a failed read, not an empty playlist
        if (result.Tracks.Count == 0)
            throw new SyncException(result.Message ?? "This playlist is empty.");
        _unread = playlist.ServerId is null ? M3u.Read(playlist.LocalPath ?? "").Count - result.Tracks.Count : 0;
        return result.Tracks.Select(SyncSong.From).ToList();
    }

    private async Task PreviewAsync(IReadOnlyList<SyncSong> songs, IPlaylistTarget target, string name)
    {
        var job = _main.Syncs.Start("playlist", $"Comparing {name}");
        var progress = new Progress<int>(n =>
        {
            if (Form.IsEnabled)
                return;
            Status.Text = $"Looking for songs... {n} of {songs.Count}";
            job.Report($"Comparing {name}: {n} of {songs.Count}", n, songs.Count);
        });
        SyncPlan plan;
        try
        {
            plan = await PlaylistSync.PlanAsync(songs, target, name, progress, _closed.Token);
        }
        finally
        {
            job.Drop(); // the window shows what it found, or what went wrong
        }
        _ready = (plan, target);
        Form.IsEnabled = true;
        Show(plan, target.CanRemove);
    }

    private void Show(SyncPlan plan, bool canRemove)
    {
        Group("Will be added", plan.Rows.Where(r => r.Match == SyncMatch.Add), ticked: true);
        Group("Not sure: tick to add the song shown", plan.Rows.Where(r => r.Match == SyncMatch.Unsure), ticked: false);
        Lines("Not found there", plan.Rows.Where(r => r.Match == SyncMatch.Missing).Select(r => Label(r.Source.Title, r.Source.Artist)));
        // a song that could not be read might be any of the extras
        if (canRemove && _unread == 0 && plan.Extras.Count > 0)
        {
            Heading("Only in the playlist being updated: tick to remove", plan.Extras.Count);
            foreach (var (index, song) in plan.Extras)
                _removals.Add((Tick(Label(song.Title, song.Artist), false), index));
        }
        var there = plan.Rows.Count(r => r.Match == SyncMatch.Present);
        Status.Text = string.Join(" ", new[]
        {
            plan.TargetId is null ? $"{plan.Name} does not exist there yet and will be created." : $"{there} of {plan.Rows.Count} already there.",
            _unread > 0 ? $"{_unread} entries could not be read, so nothing can be removed." : "",
        }.Where(s => s.Length > 0));
        SelectionButtons.Visibility = _choices.Count > 0 || _removals.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateApply();
    }

    private static string Label(string title, string? artist) => string.IsNullOrWhiteSpace(artist) ? title : $"{title}, {artist}";

    private void Heading(string text, int count)
    {
        var heading = new TextBlock { Text = $"{text} ({count})", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 12, 0, 4), TextWrapping = TextWrapping.Wrap };
        System.Windows.Automation.AutomationProperties.SetHeadingLevel(heading, System.Windows.Automation.AutomationHeadingLevel.Level2);
        Results.Children.Add(heading);
    }

    private void Group(string title, IEnumerable<SyncRow> rows, bool ticked)
    {
        var list = rows.ToList();
        if (list.Count == 0)
            return;
        Heading(title, list.Count);
        foreach (var row in list)
        {
            var text = Label(row.Source.Title, row.Source.Artist);
            if (!ticked)
                text += $"\nas {Label(row.Found!.Title, row.Found.Artist)} · {row.Found.Album} · {row.Found.DurationText}";
            _choices.Add((Tick(text, ticked), row));
        }
    }

    private CheckBox Tick(string text, bool ticked)
    {
        var box = new CheckBox { Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap }, IsChecked = ticked, Margin = new Thickness(0, 2, 0, 2) };
        System.Windows.Automation.AutomationProperties.SetName(box, text);
        box.Click += (_, _) => UpdateApply();
        Results.Children.Add(box);
        return box;
    }

    private void Lines(string title, IEnumerable<string> lines)
    {
        var list = lines.ToList();
        if (list.Count == 0)
            return;
        Heading(title, list.Count);
        foreach (var line in list)
            Results.Children.Add(new TextBlock { Text = line, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 2) });
    }

    private void UpdateApply()
    {
        var any = _choices.Any(c => c.Box.IsChecked == true) || _removals.Any(c => c.Box.IsChecked == true);
        var all = (_choices.Count > 0 || _removals.Count > 0)
            && _choices.All(c => c.Box.IsChecked == true)
            && _removals.All(c => c.Box.IsChecked == true);
        ApplyButton.IsEnabled = _ready is not null && any;
        SelectAllButton.IsEnabled = !all;
        SelectNoneButton.IsEnabled = any;
    }

    private void SelectAll_Click(object sender, RoutedEventArgs e) => SetAllChecked(true);

    private void SelectNone_Click(object sender, RoutedEventArgs e) => SetAllChecked(false);

    private void SetAllChecked(bool isChecked)
    {
        foreach (var (box, _) in _choices)
            box.IsChecked = isChecked;
        foreach (var (box, _) in _removals)
            box.IsChecked = isChecked;
        UpdateApply();
    }

    private async void Apply_Click(object sender, RoutedEventArgs e)
    {
        if (_ready is not var (plan, target))
            return;
        // by reference: the same song listed twice is two rows that look alike
        var add = _choices.Where(c => c.Box.IsChecked == true).Select(c => c.Row).ToHashSet(ReferenceEqualityComparer.Instance)
            .Cast<SyncRow>().ToList();
        var remove = _removals.Where(c => c.Box.IsChecked == true).Select(c => c.Index).ToList();
        _writing = true;
        Form.IsEnabled = ApplyButton.IsEnabled = false;
        BusyBar.Visibility = Visibility.Visible;
        string result;
        var job = _main.Syncs.Start("playlist", $"Syncing {plan.Name}");
        try
        {
            var (added, removed) = await PlaylistSync.ApplyAsync(plan, target, add, remove);
            result = $"Done. {added} added, {removed} removed.";
            job.Finish($"{plan.Name} synced: {added} added, {removed} removed");
        }
        catch (Exception ex)
        {
            result = $"{Explain(ex)} Compare again to see what is left to do.";
            job.Fail($"{plan.Name} did not sync: {Explain(ex)}");
        }
        finally
        {
            BusyBar.Visibility = Visibility.Collapsed;
            _writing = false;
        }
        Forget();
        Form.IsEnabled = true;
        Status.Text = result;
    }

    private static string Explain(Exception ex) => ex switch
    {
        SyncException s => s.Message,
        SubsonicException s => s.Message,
        OperationCanceledException => "No answer in time.",
        HttpRequestException => "Could not reach it. Check the address and your connection.",
        UriFormatException => "That address is not valid. Use the form https://host/music.",
        _ => $"Sync failed: {ex.Message}",
    };
}
