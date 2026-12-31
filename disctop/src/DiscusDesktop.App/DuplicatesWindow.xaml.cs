using System.IO;
using System.Windows;
using DiscusDesktop.Core;
using DiscusDesktop.Core.Metadata;

namespace DiscusDesktop.App;

/// <summary>Shows local tracks grouped by artist, title and duration so lower-quality copies can be previewed and moved to the Recycle Bin.</summary>
public partial class DuplicatesWindow : Window
{
    private sealed class CopyEntry(Track track, string summary, string path, bool selected)
    {
        public Track Track => track;
        public string Summary => summary;
        public string Path => path;
        public bool Selected { get; set; } = selected;
    }

    private sealed record GroupEntry(string Header, CopyEntry Best, IReadOnlyList<CopyEntry> Lowers)
    {
        public override string ToString() => Header;
    }

    private readonly MainWindow _main;
    private readonly string _root;
    private List<GroupEntry> _entries = [];

    internal DuplicatesWindow(MainWindow main, string root)
    {
        InitializeComponent();
        _main = main;
        _root = root;
        Owner = main;
        SourceInitialized += (_, _) => ThemeManager.ApplyTitleBar(this);
        Loaded += (_, _) => LoadGroups();
    }

    private string Short(string path)
    {
        try
        {
            return System.IO.Path.GetRelativePath(_root, path);
        }
        catch (ArgumentException)
        {
            return path;
        }
    }

    private static string Describe(Track track, bool isBest)
    {
        var format = string.IsNullOrWhiteSpace(track.Format)
            ? System.IO.Path.GetExtension(track.PlaybackUri).TrimStart('.').ToUpperInvariant()
            : track.Format;
        var duration = track.Duration > TimeSpan.Zero ? $"{(int)track.Duration.TotalMinutes}:{track.Duration.Seconds:00}" : "unknown length";
        var size = $"{track.Size / 1048576.0:0.0} MB";
        var role = isBest ? "Best" : "Lower";
        return $"{role}: {format} \u00b7 {duration} \u00b7 {size}";
    }

    private void LoadGroups(string? prefix = null)
    {
        var groups = DuplicateFinder.Find(_main.LocalSongs);
        _entries = groups.Select(g =>
        {
            var header = string.Join(" \u00b7 ", new[] { g.Best.Artist, g.Best.Title }.Where(s => !string.IsNullOrWhiteSpace(s)));
            var best = new CopyEntry(g.Best, Describe(g.Best, isBest: true), Short(g.Best.PlaybackUri), selected: false);
            var lowers = g.LowerCopies
                .Select(t => new CopyEntry(t, Describe(t, isBest: false), Short(t.PlaybackUri), selected: true))
                .ToList();
            return new GroupEntry(header.Length > 0 ? header : g.Key, best, lowers);
        }).ToList();

        GroupList.ItemsSource = _entries;
        var lowerCount = _entries.Sum(e => e.Lowers.Count);
        var summary = _entries.Count == 0
            ? "No duplicate or upgradeable local songs found."
            : $"Found {_entries.Count} {(_entries.Count == 1 ? "song" : "songs")} with {lowerCount} lower-quality {(lowerCount == 1 ? "copy" : "copies")}.";
        StatusText.Text = string.IsNullOrEmpty(prefix) ? summary : $"{prefix} {summary}";
        UpdateButton();
    }

    private void UpdateButton() =>
        RecycleButton.IsEnabled = _entries.Any(g => g.Lowers.Any(l => l.Selected));

    private void Copy_Checked(object sender, RoutedEventArgs e) => UpdateButton();

    private void PlayCopy_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: Track track })
            _main.PlaySongs([track]);
    }

    private void RefreshButton_Click(object sender, RoutedEventArgs e) => LoadGroups();

    private async void RecycleButton_Click(object sender, RoutedEventArgs e)
    {
        var targets = _entries
            .SelectMany(g => g.Lowers)
            .Where(l => l.Selected)
            .Select(l => l.Track.PlaybackUri)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (targets.Count == 0)
            return;

        var preview = string.Join("\n", targets.Take(12).Select(Short))
            + (targets.Count > 12 ? $"\nand {targets.Count - 12} more" : "");
        if (!PromptWindow.ConfirmRemoval(this, "Duplicate & upgradeable songs",
            $"Move {targets.Count} lower-quality {(targets.Count == 1 ? "copy" : "copies")} to the Recycle Bin?\n\n{preview}",
            "Move to Recycle Bin"))
            return;

        var moved = 0;
        var failed = new List<string>();
        foreach (var path in targets)
        {
            try
            {
                if (File.Exists(path))
                    RecycleBin.Send(path);
                moved++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                failed.Add($"{Short(path)}: {ex.Message}");
            }
        }

        await _main.RescanLocalAsync();
        var message = $"Moved {moved} to the Recycle Bin."
            + (failed.Count > 0 ? $" Could not move {failed.Count} ({failed[0]})." : "");
        LoadGroups(message);
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();
}
