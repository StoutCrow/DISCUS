using System.Diagnostics;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using DiscusDesktop.Core;
using DiscusDesktop.Core.Metadata;

namespace DiscusDesktop.App;

/// <summary>An artist's page: bio, the albums the library lacks (each opens Get music, with that add-on) and similar artists. Nothing is looked
/// up until the person turns that on, here or in Settings.</summary>
public partial class ArtistPage : UserControl
{
    /// <summary>What was found, kept until Discus closes so going back does not ask again. A part that failed is null.</summary>
    private sealed class Found
    {
        public required ArtistDetails Details { get; init; }
        public bool BioAsked { get; set; }
        public ArtistBio? Bio { get; set; }
        public IReadOnlyList<string>? Similar { get; set; }
    }

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };
    private static readonly Dictionary<string, Found> Known = [];

    private readonly MainWindow _main;
    private readonly LibraryService _service;
    private readonly SongInfoClient _client = new(Http);
    private readonly Stack<string> _back = new();
    private CancellationTokenSource _cts = new();
    private string _name = "", _bioUrl = "";
    private LibraryGroup? _mine;
    private Dictionary<string, LibraryGroup> _library = [];
    private string _releaseFilter = "all";
    private (ArtistDetails Details, IReadOnlyList<string> Owned, bool ServerRead, string Source)? _lastAlbums;

    internal ArtistPage(MainWindow main, LibraryService service)
    {
        InitializeComponent();
        (_main, _service) = (main, service);
        _client.Busy = (attempt, of) => StatusText.Text = _client.Waiting(attempt, of);
    }

    /// <summary>The page was closed: whatever is still being looked up is dropped.</summary>
    internal void Stop()
    {
        _cts.Cancel();
        _back.Clear();
        _name = "";
    }

    internal string Shown => _name;

    /// <summary>Opens the page of another artist; the one before stays behind Back.</summary>
    internal void Open(string name)
    {
        if (_name.Length > 0 && ArtistAlbums.Key(_name) != ArtistAlbums.Key(name))
            _back.Push(_name);
        _ = ShowAsync(name);
    }

    private async Task ShowAsync(string name)
    {
        _cts.Cancel();
        var ct = (_cts = new CancellationTokenSource()).Token;
        _name = name;
        NameText.Text = name;
        AboutText.Text = StatusText.Text = "";
        foreach (var part in new UIElement[] { OfferBlock, BioBlock, AlbumBlock, SimilarBlock, RetryButton, SongsButton })
            part.Visibility = Visibility.Collapsed;
        Scroller.ScrollToTop();
        try
        {
            StatusText.Text = "Reading your library...";
            var artists = (await _service.ArtistsAsync(ct)).Groups;
            ct.ThrowIfCancellationRequested();
            _library = artists.DistinctBy(g => ArtistAlbums.Key(g.Name)).ToDictionary(g => ArtistAlbums.Key(g.Name));
            _mine = _library.GetValueOrDefault(ArtistAlbums.Key(name));
            SongsButton.Visibility = _mine is null ? Visibility.Collapsed : Visibility.Visible;
            var (owned, serverRead) = await _service.AlbumNamesAsync(name, _mine?.ServerId, ct);
            ct.ThrowIfCancellationRequested();
            StatusText.Text = "";
            if (!App.Settings.ArtistLookup)
            {
                OfferBlock.Visibility = Visibility.Visible;
                return;
            }
            await LookUpAsync(name, owned, serverRead, ct);
        }
        catch (Exception ex) when (ct.IsCancellationRequested && ex is OperationCanceledException or HttpRequestException)
        {
            // another artist was opened, or the page closed
        }
        catch (Exception ex) when (IsNetwork(ex))
        {
            StatusText.Text = SongInfoClient.Explain(ex);
            RetryButton.Visibility = Visibility.Visible;
        }
    }

    private static bool IsNetwork(Exception ex) => ex is HttpRequestException or TaskCanceledException or JsonException;

    private async Task LookUpAsync(string name, IReadOnlyList<string> owned, bool serverRead, CancellationToken ct)
    {
        var key = ArtistAlbums.Key(name);
        if (!Known.TryGetValue(key, out var found))
        {
            StatusText.Text = "Looking the artist up...";
            var answer = await _client.FindArtistAsync(name, owned, ct);
            if (answer.Found is not { } details)
            {
                StatusText.Text = "MusicBrainz and Deezer have no artist with this name.";
                return;
            }
            ct.ThrowIfCancellationRequested();
            if (answer.Source.Length > 0)
            {
                // not kept, so Retry and the next visit ask MusicBrainz again
                ShowAlbums(details, owned, serverRead, answer.Source);
                ShowSimilar(await Part(() => _client.SimilarArtistsAsync(details.Artist.Id, ct: ct), answer.Source, [], ct) ?? []);
                StatusText.Text = answer.Note + " The bio needs MusicBrainz.";
                RetryButton.Visibility = Visibility.Visible;
                return;
            }
            Known[key] = found = new Found { Details = details };
        }
        ct.ThrowIfCancellationRequested();
        AboutText.Text = found.Details.Artist.About;

        // top to bottom, so nothing moves under the pointer once it shows
        var failed = new List<string>();
        if (!found.BioAsked)
        {
            StatusText.Text = "Reading the bio...";
            found.Bio = await Part(() => _client.BioAsync(found.Details.Artist.Id, ct), "Wikipedia or ListenBrainz (the bio)", failed, ct);
            found.BioAsked = failed.Count == 0;
        }
        if (found.Bio is { } bio)
        {
            (BioText.Text, _bioUrl) = (bio.Text, bio.Url);
            BioBlock.Visibility = Visibility.Visible;
        }
        ShowAlbums(found.Details, owned, serverRead);
        found.Similar ??= await Part(() => _client.SimilarArtistsAsync(found.Details.Artist.Id, ct: ct), "ListenBrainz (similar artists)", failed, ct);
        ShowSimilar(found.Similar ?? []);
        StatusText.Text = failed.Count > 0 ? $"Could not reach {string.Join(" and ", failed)}." : found.Bio is null ? "Wikipedia has no article linked to this artist." : "";
        RetryButton.Visibility = failed.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>One service that is away leaves the rest of the page standing.</summary>
    private static async Task<T?> Part<T>(Func<Task<T>> ask, string service, List<string> failed, CancellationToken ct) where T : class?
    {
        try
        {
            return await ask();
        }
        catch (Exception ex) when (IsNetwork(ex) && !ct.IsCancellationRequested)
        {
            failed.Add(service);
            return null;
        }
    }

    private void ReleaseFilter_Checked(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton { Tag: string tag } || _releaseFilter == tag)
            return;
        _releaseFilter = tag;
        if (_lastAlbums is { } a)
            ShowAlbums(a.Details, a.Owned, a.ServerRead, a.Source);
    }

    private void ShowAlbums(ArtistDetails details, IReadOnlyList<string> owned, bool serverRead, string source = "MusicBrainz")
    {
        _lastAlbums = (details, owned, serverRead, source);
        var missing = ArtistAlbums.Missing(details.Albums, owned, DateTime.Today)
            .Where(a => ReleaseClassifier.MatchesFilter(a.Kind, _releaseFilter)).ToList();
        AlbumRows.Children.Clear();
        foreach (var album in missing)
        {
            var get = new Button { Content = "Get", Margin = new Thickness(12, 0, 0, 0), ToolTip = "Search for this album in Get music" };
            get.SetResourceReference(StyleProperty, "Btn");
            AutomationProperties.SetName(get, $"Get music: {album.Title}");
            get.Click += (_, _) =>
            {
                if (AddOns.GetMusic?.FindAlbum(details.Artist.Name, album.Title) == false)
                    AlbumNote.Text = "Get music is busy. Try again when it has finished.";
            };
            DockPanel.SetDock(get, Dock.Right);
            var year = new TextBlock { Text = album.Year, Width = 44, VerticalAlignment = VerticalAlignment.Center };
            year.SetResourceReference(TextBlock.ForegroundProperty, "SubtleFg");
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            if (AddOns.GetMusic is not null)
                row.Children.Add(get);
            row.Children.Add(year);
            if (album.Kind is ReleaseKind.EP or ReleaseKind.Single)
            {
                var badge = new Border
                {
                    Padding = new Thickness(5, 1, 5, 1),
                    Margin = new Thickness(0, 0, 8, 0),
                    CornerRadius = new CornerRadius(4),
                    BorderThickness = new Thickness(1),
                    VerticalAlignment = VerticalAlignment.Center,
                    Child = new TextBlock { Text = ReleaseClassifier.Badge(album.Kind), FontSize = 11, FontWeight = FontWeights.SemiBold },
                };
                badge.SetResourceReference(Border.BorderBrushProperty, "DividerBrush");
                row.Children.Add(badge);
            }
            var open = new Button { Content = new TextBlock { Text = album.Title, TextWrapping = TextWrapping.Wrap }, Margin = new Thickness(0),
                HorizontalAlignment = HorizontalAlignment.Left, ToolTip = "Open this album" };
            open.SetResourceReference(StyleProperty, "Btn");
            open.Background = System.Windows.Media.Brushes.Transparent;
            AutomationProperties.SetName(open, $"Open {album.Title}");
            open.Click += async (_, _) =>
            {
                if (!await _main.ShowAlbum(details.Artist.Name, album.Title))
                    AlbumNote.Text = "Your server could not be read just now.";
            };
            row.Children.Add(open);
            AlbumRows.Children.Add(row);
        }
        AlbumNote.Text = (missing.Count > 0 ? $"{(source == "MusicBrainz" ? "Studio albums and soundtracks" : "Albums")} that {source} lists and your library doesn't have."
                : details.Albums.Count > 0 ? $"None. You have every studio album that {source} lists." : $"{source} lists no studio albums.")
            + (!serverRead && App.Settings.ServerUrl is { Length: > 0 } ? " Your server could not be read, so an album that is only there shows as missing." : "");
        AlbumBlock.Visibility = Visibility.Visible;
    }

    private void ShowSimilar(IReadOnlyList<string> names)
    {
        SimilarPanel.Children.Clear();
        foreach (var name in names)
        {
            var have = _library.ContainsKey(ArtistAlbums.Key(name));
            var b = new Button
            {
                Content = new TextBlock { Text = name, FontWeight = have ? FontWeights.Bold : FontWeights.Normal }, Margin = new Thickness(0, 0, 6, 6),
            };
            b.SetResourceReference(StyleProperty, "Btn");
            AutomationProperties.SetName(b, have ? $"{name}, in your library" : name);
            b.Click += (_, _) => Open(name);
            SimilarPanel.Children.Add(b);
        }
        SimilarNote.Text = names.Any(n => _library.ContainsKey(ArtistAlbums.Key(n))) ? "The ones in bold are in your library." : "";
        SimilarBlock.Visibility = names.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Back_Click(object sender, RoutedEventArgs e)
    {
        if (_back.Count > 0)
            _ = ShowAsync(_back.Pop());
        else
            _main.CloseArtistPage();
    }

    private void Retry_Click(object sender, RoutedEventArgs e) => _ = ShowAsync(_name);

    private void Songs_Click(object sender, RoutedEventArgs e)
    {
        if (_mine is { } artist)
            _main.ShowArtistSongs(artist);
    }

    private void Offer_Click(object sender, RoutedEventArgs e)
    {
        App.Settings.ArtistLookup = true;
        App.SaveSettings();
        _ = ShowAsync(_name);
    }

    private void Bio_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo(_bioUrl) { UseShellExecute = true })?.Dispose();
        }
        catch (System.ComponentModel.Win32Exception) // no browser to open it with
        {
            StatusText.Text = $"The article is at {_bioUrl}";
        }
    }
}
