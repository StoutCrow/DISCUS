using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using DiscusDesktop.Core;
using DiscusDesktop.Core.Subsonic;

namespace DiscusDesktop.App;

/// <summary>Shows what a backup would change here, kind by kind, before anything is changed.</summary>
public partial class RestoreWindow : Window
{
    private readonly MainWindow _main;
    private readonly string _file;
    private readonly SubsonicClient? _client;
    private readonly CancellationTokenSource _closed = new();
    private readonly List<(CheckBox Box, RestoreRow Row)> _choices = [];
    private ServerPlan? _plan;
    private bool _writing;

    internal RestoreWindow(MainWindow main, string file, SubsonicClient? client)
    {
        InitializeComponent();
        Owner = main;
        (_main, _file, _client) = (main, file, client);
        About.Text = Path.GetFileNameWithoutExtension(file);
        Loaded += async (_, _) => await ReadAsync();
        Closed += (_, _) => _closed.Cancel();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        e.Cancel = _writing; // closing half way through a write would hide how it ended
        base.OnClosing(e);
    }

    private async Task ReadAsync()
    {
        Status.Text = "Reading the backup...";
        try
        {
            var (backup, rows) = await Task.Run(() =>
            {
                var opened = Backup.Open(_file);
                return (opened, BackupRestore.Preview(opened, App.SettingsDir, LocalLibraryCache.Load(App.LocalCachePath)));
            });
            var when = DateTimeOffset.FromUnixTimeMilliseconds(Math.Clamp(backup.Info.CreatedAt, 0, 253_000_000_000_000)).LocalDateTime;
            About.Text = $"Backup of {(backup.Info.App == "discus" ? "your phone" : "a PC")}, {when:d MMMM yyyy, HH:mm}";
            var notes = new List<string>();
            if (backup.Has("playlists.json") || backup.Has("likes.json"))
                if (_client is null)
                    notes.Add("You are not signed in to your server, so its playlists and favorites cannot be restored now. Sign in, then restore again.");
                else
                    rows.InsertRange(0, await ServerAsync(backup, _client, notes));
            if (_closed.IsCancellationRequested)
                return;
            foreach (var row in rows)
                Show(row);
            if (rows.Where(r => r is { New: 0, Different: 0, NotFound: 0, Problem: null }).Select(r => r.Name).ToList() is { Count: > 0 } same)
                notes.Insert(0, $"Nothing to change: {string.Join(", ", same)}.");
            if (rows.Sum(r => r.NotFound) is var missing and > 0)
                notes.Add($"{missing} songs were not found. If your music is not here yet, add the music folder first. You can also restore again later: nothing is added twice.");
            if (backup.Info.NotSaved is { Count: > 0 } notSaved)
                notes.Add($"Not in this backup:\n{string.Join("\n", notSaved)}");
            if (backup.Info.LeftOut is { Count: > 0 } leftOut)
                notes.Add($"Left out because their links are private, so add them again yourself:\n{string.Join("\n", leftOut)}");
            notes.Add("Passwords and pairings are never in a backup. On a new PC, sign in to your server, pair your phone and connect Spotify again.");
            foreach (var note in notes)
                Rows.Children.Add(new TextBlock { Text = note, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 0) });
            UseBackup.Visibility = rows.Any(r => r.Different > 0 && !OnServer(r)) ? Visibility.Visible : Visibility.Collapsed;
            Status.Text = _choices.Count > 0 ? "Nothing has changed yet. Untick what you want to leave as it is." : "Everything in this backup is here already.";
            UpdateButton();
        }
        catch (OperationCanceledException) when (_closed.IsCancellationRequested)
        {
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Status.Text = ex.Message;
        }
        catch (Exception ex) when (ex is NullReferenceException or InvalidOperationException or ArgumentException or FormatException)
        {
            Status.Text = "This file is damaged or is not a backup."; // it opens, but what is in it makes no sense
        }
    }

    private async Task<List<RestoreRow>> ServerAsync(Backup backup, SubsonicClient client, List<string> notes)
    {
        try
        {
            var progress = new Progress<(int Done, int Of)>(p =>
            {
                if (_plan is null)
                    Status.Text = $"Looking for songs on your server... {p.Done} of {p.Of}";
            });
            _plan = await ServerRestore.PlanAsync(backup, client, progress, _closed.Token);
            notes.AddRange(_plan.Skipped.Select(s => $"Left alone. {s}."));
            return
            [
                new RestoreRow(ServerRestore.MarksKind, "Favorites, likes and dislikes on your server", _plan.Marks, _plan.MarksDifferent, _plan.MarksNotFound),
                new RestoreRow(ServerRestore.PlaylistsKind, "Playlists on your server", _plan.Playlists.Count, 0, _plan.PlaylistSongsNotFound),
            ];
        }
        catch (Exception ex) when (!_closed.IsCancellationRequested && MainWindow.IsServerProblem(ex))
        {
            notes.Add("Your server did not answer, so its playlists and favorites cannot be restored now. Try again later.");
            return [];
        }
    }

    private static bool OnServer(RestoreRow row) => row.Kind is ServerRestore.MarksKind or ServerRestore.PlaylistsKind;

    private void Show(RestoreRow row)
    {
        if (row is { New: 0, Different: 0, NotFound: 0, Problem: null })
            return; // named together below
        var parts = new List<string>();
        if (row.Problem is { } problem)
            parts.Add(problem);
        else if (row.Kind == ServerRestore.PlaylistsKind)
        {
            if (_plan!.Playlists.Count(p => p.Id is null) is var made and > 0)
                parts.Add($"{made} to make");
            if (_plan.Playlists.Count(p => p.Id is not null) is var grown and > 0)
                parts.Add($"{grown} to add missing songs to");
        }
        else if (row.New > 0)
            parts.Add(row.Kind == "settings" ? $"{row.New} to change" : $"{row.New} to add");
        if (row.Different > 0)
            parts.Add($"{row.Different} different here{(OnServer(row) ? "" : " (choose below which to keep)")}");
        if (row.NotFound > 0)
            parts.Add($"{row.NotFound} songs not found");
        var something = row.Problem is null && (row.New > 0 || row.Different > 0 && !OnServer(row));
        var text = new StackPanel();
        text.Children.Add(new TextBlock { Text = row.Name, TextWrapping = TextWrapping.Wrap });
        var detail = new TextBlock { Text = string.Join(", ", parts), TextWrapping = TextWrapping.Wrap };
        detail.SetResourceReference(TextBlock.ForegroundProperty, "SubtleFg");
        text.Children.Add(detail);
        if (!something)
        {
            text.Margin = new Thickness(0, 6, 0, 6);
            Rows.Children.Add(text);
            return;
        }
        var box = new CheckBox { Content = text, IsChecked = true, Margin = new Thickness(0, 6, 0, 6) };
        AutomationProperties.SetName(box, $"{row.Name}: {detail.Text}");
        box.Click += Choice_Click;
        _choices.Add((box, row));
        Rows.Children.Add(box);
    }

    private void Choice_Click(object sender, RoutedEventArgs e) => UpdateButton();

    /// <summary>The ticked kinds that would change something.</summary>
    private List<RestoreRow> Chosen() => _choices.Where(c => c.Box.IsChecked == true && (c.Row.New > 0 || UseBackup.IsChecked == true && c.Row.Different > 0))
        .Select(c => c.Row).ToList();

    private void UpdateButton() => RestoreButton.IsEnabled = !_writing && Chosen().Count > 0;

    private async void Restore_Click(object sender, RoutedEventArgs e)
    {
        var chosen = Chosen();
        if (_main.WhyNotReopen(this) is { } why)
        {
            PromptWindow.Tell(this, "Restore", why);
            return;
        }
        _writing = true;
        Rows.IsEnabled = UseBackup.IsEnabled = RestoreButton.IsEnabled = false;
        try
        {
            var here = chosen.Where(r => !OnServer(r)).Select(r => r.Kind).ToList();
            var there = chosen.Where(OnServer).Select(r => r.Kind).ToList();
            Status.Text = "Restoring...";
            BackupRestore.Forget(App.SettingsDir);
            if (there.Count == 0)
                ServerRestore.Forget(App.SettingsDir);
            else
            {
                var progress = new Progress<(int Done, int Of)>(p =>
                {
                    if (_writing)
                        Status.Text = $"Restoring on your server... {p.Done} of {p.Of}";
                });
                BackupRestore.Remember(App.SettingsDir, await ServerRestore.ApplyAsync(_plan!, there, _client!, App.Settings.ServerUrl ?? "", App.SettingsDir, progress));
            }
            if (here.Count > 0)
                BackupRestore.Stage(App.SettingsDir, _file, new RestoreChoices(here, UseBackup.IsChecked == true));
            _writing = false;
            if (_main.ReopenOrWait(this) is { } later)
                Status.Text = later;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException || MainWindow.IsServerProblem(ex))
        {
            _writing = false;
            Status.Text = ex is IOException or UnauthorizedAccessException ? $"The restore stopped: {ex.Message}"
                : "The restore stopped because your server did not answer. Nothing on this PC was changed. Open the backup again to do the rest, or undo what was done in Settings, Backup.";
        }
    }
}