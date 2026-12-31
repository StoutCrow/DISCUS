using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using DiscusDesktop.Core;
using DiscusDesktop.Core.Metadata;
using Track = DiscusDesktop.Core.Track;

namespace DiscusDesktop.App;

/// <summary>The liner notes under an album's songs: what the files themselves say, and what MusicBrainz, the Cover Art
/// Archive and Wikipedia add. Whatever nobody knows is left out.</summary>
public partial class LinerNotesView : UserControl
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };

    private readonly SongInfoClient _client = new(Http) { Background = true }; // under the songs: a page that was opened to look something up goes first
    private readonly LinerStore _store = new(Path.Combine(App.SettingsDir, "liner-notes"));
    private CancellationTokenSource _cts = new();
    private string _artist = "", _album = "";
    private int _year;
    private IReadOnlyList<Track> _songs = [];

    public LinerNotesView()
    {
        InitializeComponent();
        _client.Busy = (attempt, of) => Say(_client.Waiting(attempt, of));
    }

    internal void Stop() => _cts.Cancel();

    internal Task ShowAsync(string artist, string album, int year, IReadOnlyList<Track> songs)
    {
        (_artist, _album, _year, _songs) = (artist, album, year, songs);
        return LoadAsync(again: false);
    }

    private async Task LoadAsync(bool again)
    {
        _cts.Cancel();
        var ct = (_cts = new CancellationTokenSource()).Token;
        Clear();
        try
        {
            var local = await Task.Run(() => LocalCredits(_songs), ct);
            ct.ThrowIfCancellationRequested();
            var on = App.Settings.LinerNotes;
            var named = _artist.Length > 0 && _album.Length > 0;
            var notes = named && !(again && on) ? _store.Kept(_artist, _album) : null;
            var from = "";
            if (notes is null && on && named)
            {
                Say("Looking up the sleeve...");
                Show(null, local);
                _client.Fresh = again;
                (notes, _, from) = await _store.LookUpAsync(_client, _artist, _album, _songs.Count, _year, ct);
            }
            ct.ThrowIfCancellationRequested();
            Show(notes, local);
            Say(from.Length > 0 ? from + " Look again for the credits and pictures."
                : notes is { Found: false } ? "MusicBrainz has no release with this artist and album name."
                : notes is null && !on ? "Looking liner notes up online is turned off in Settings."
                : notes is null && local.Count == 0 ? "Nothing is known about this album." : "");
            AgainButton.Visibility = on && named ? Visibility.Visible : Visibility.Collapsed;
        }
        catch (Exception ex) when (ct.IsCancellationRequested && ex is OperationCanceledException or HttpRequestException)
        {
            // another album was opened
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            Say(SongInfoClient.Explain(ex));
            AgainButton.Visibility = Visibility.Visible;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Say($"Could not keep the liner notes: {ex.Message}");
            AgainButton.Visibility = Visibility.Visible;
        }
    }

    /// <summary>The contributors already written in the songs on this PC. Only read.</summary>
    private static List<LinerCredit> LocalCredits(IReadOnlyList<Track> songs)
    {
        var found = new List<(string, string, int)>();
        for (var i = 0; i < songs.Count; i++)
        {
            if (songs[i].Source != TrackSource.Local)
                continue;
            try
            {
                foreach (var c in SongInfoWriter.Read(songs[i].PlaybackUri).Credits)
                    found.Add((c.Role switch
                    {
                        "composer" => "Written by", "lyricist" => "Lyrics", "producer" => "Produced by", "engineer" => "Recorded by",
                        "mixer" => "Mixed by", _ => "Performed by",
                    }, c.Detail is null ? c.Name : $"{c.Name} ({c.Detail})", i + 1));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or TagLib.CorruptFileException or TagLib.UnsupportedFormatException)
            {
                // this song says nothing
            }
        }
        return LinerCredits.Group(found, songs.Count);
    }

    private void Say(string text)
    {
        StatusText.Text = text;
        StatusText.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Clear()
    {
        Say("");
        Sleeve.Visibility = AgainButton.Visibility = Visibility.Collapsed;
        foreach (var panel in new Panel[] { Pictures, FactRows, StoryRows, CreditRows, Sources })
            panel.Children.Clear();
    }

    private void Show(LinerNotes? notes, List<LinerCredit> local)
    {
        foreach (var panel in new Panel[] { Pictures, FactRows, StoryRows, CreditRows, Sources })
            panel.Children.Clear();

        foreach (var image in notes?.Images ?? [])
        {
            if (Picture(_store.PathOf(image.File)) is not { } bitmap)
                continue;
            var picture = new Image { Source = bitmap, Stretch = System.Windows.Media.Stretch.Uniform, MaxHeight = 360, HorizontalAlignment = HorizontalAlignment.Left };
            AutomationProperties.SetName(picture, $"{image.Caption} of {_album}");
            Pictures.Children.Add(picture);
            Pictures.Children.Add(Quiet(image.Caption, new Thickness(0, 4, 0, 16)));
        }

        if (notes is { Found: true })
        {
            Fact("First released", notes.FirstReleased);
            Fact("This edition", notes.Edition);
            Fact(notes.Labels.Count > 1 ? "Labels" : "Label", string.Join("\n", notes.Labels));
        }

        foreach (var part in notes?.Story ?? [])
        {
            if (part.Heading.Length > 0)
                StoryRows.Children.Add(Heading(part.Heading));
            StoryRows.Children.Add(new TextBlock { Text = part.Text, TextWrapping = TextWrapping.Wrap, LineHeight = 20, Margin = new Thickness(0, 0, 0, 16) });
        }

        // what the files say comes first and is marked as theirs; a line both know is shown once
        var online = notes?.Credits ?? [];
        var own = local.Where(l => !online.Any(o => o.Role == l.Role && ArtistAlbums.Key(o.Name) == ArtistAlbums.Key(l.Name))).ToList();
        Credits("Credits", online);
        Credits(online.Count > 0 ? "Also in your files" : "Credits from your files", own);

        if (notes is { Url.Length: > 0, Source.Length: > 0 })
            Source(notes.Source, $"Release details from {notes.Source}", notes.Url);
        else if (notes is { Url.Length: > 0 })
            Source("MusicBrainz", "Release details and credits from MusicBrainz", notes.Url);
        if (notes is { StoryUrl.Length: > 0 })
            Source("Wikipedia", "Story from Wikipedia, CC BY-SA 4.0", notes.StoryUrl);
        if (notes is { Images.Count: > 0 })
            Source("Cover Art Archive", "Pictures from the Cover Art Archive", notes.Url + "/cover-art");

        Sleeve.Visibility = Pictures.Children.Count + FactRows.Children.Count + StoryRows.Children.Count + CreditRows.Children.Count > 0
            ? Visibility.Visible : Visibility.Collapsed;
        Arrange(Sleeve.ActualWidth);
    }

    private void Credits(string title, IReadOnlyList<LinerCredit> credits)
    {
        if (credits.Count == 0)
            return;
        CreditRows.Children.Add(Heading(title));
        foreach (var role in credits.GroupBy(c => c.Role))
        {
            var row = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(128) });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.Children.Add(Quiet(role.Key, new Thickness(0, 0, 12, 0)));
            var names = new TextBlock
            {
                Text = string.Join("\n", role.Select(c => c.Tracks.Length == 0 ? c.Name
                    : $"{c.Name}  ({(c.Tracks.Contains(',') || c.Tracks.Contains('-') ? "tracks" : "track")} {c.Tracks})")),
                TextWrapping = TextWrapping.Wrap,
            };
            Grid.SetColumn(names, 1);
            row.Children.Add(names);
            CreditRows.Children.Add(row);
        }
    }

    private void Fact(string name, string value)
    {
        if (value.Length == 0)
            return;
        FactRows.Children.Add(Quiet(name, default));
        FactRows.Children.Add(new TextBlock { Text = value, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) });
    }

    private static TextBlock Heading(string text) =>
        new() { Text = text, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };

    private static TextBlock Quiet(string text, Thickness margin)
    {
        var block = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = margin, FontSize = 12 };
        block.SetResourceReference(TextBlock.ForegroundProperty, "SubtleFg");
        return block;
    }

    private void Source(string name, string label, string url)
    {
        var button = new Button { Content = label, Margin = new Thickness(0, 0, 8, 8), ToolTip = $"Open on {name}" };
        button.SetResourceReference(StyleProperty, "Btn");
        button.Click += (_, _) =>
        {
            try
            {
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose();
            }
            catch (System.ComponentModel.Win32Exception) // no browser to open it with
            {
                Say($"The page is at {url}");
            }
        };
        Sources.Children.Add(button);
    }

    private static BitmapImage? Picture(string path)
    {
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.UriSource = new Uri(path);
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = 500;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or FileFormatException or UriFormatException)
        {
            return null;
        }
    }

    private void Sleeve_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.WidthChanged)
            Arrange(e.NewSize.Width);
    }

    /// <summary>Two facing sides; one above the other when narrow, and one alone when the other is empty.</summary>
    private void Arrange(double width)
    {
        var left = Pictures.Children.Count + FactRows.Children.Count > 0;
        var right = StoryRows.Children.Count + CreditRows.Children.Count > 0;
        var stacked = !left || !right || (width > 0 && width < 520);
        Left.Visibility = left ? Visibility.Visible : Visibility.Collapsed;
        Right.Visibility = right ? Visibility.Visible : Visibility.Collapsed;
        Grid.SetColumnSpan(Left, stacked ? 2 : 1);
        Grid.SetRow(Right, stacked ? 1 : 0);
        Grid.SetColumn(Right, stacked ? 0 : 1);
        Grid.SetColumnSpan(Right, stacked ? 2 : 1);
        Right.BorderThickness = new Thickness(stacked ? 0 : 1, 0, 0, 0);
        Right.Padding = new Thickness(stacked ? 0 : 24, stacked && left ? 16 : 0, 0, 0);
    }

    private void Again_Click(object sender, RoutedEventArgs e) => _ = LoadAsync(again: true);
}
