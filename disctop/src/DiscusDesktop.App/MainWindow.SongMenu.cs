using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DiscusDesktop.Core;
using Track = DiscusDesktop.Core.Track;

namespace DiscusDesktop.App;

// The one menu a song has, wherever it is shown: lists, search, the queue, the player, Home and mixtapes. It is right for one song
// and for several picked together. Something new for songs is added here, and is then everywhere.
public partial class MainWindow
{
    /// <summary>What the place a menu is opened in adds to it.</summary>
    internal sealed record SongPlace
    {
        /// <summary>Plays the song in the list it is in. Without it the menu has no Play (the song that is on already).</summary>
        public Action? Play { get; init; }
        /// <summary>The open playlist, and where in it the songs are.</summary>
        public LibraryGroup? Playlist { get; init; }
        /// <summary>Where in the queue the songs are; null outside the queue.</summary>
        public IReadOnlyList<int>? Queued { get; init; }
        public IReadOnlyList<int> Rows { get; init; } = [];
        /// <summary>What only this place offers, at the top.</summary>
        public IReadOnlyList<(string Text, Action Run)> First { get; init; } = [];
    }

    private const string Divider = "-", ArtistPageText = "Artist page...";
    private Point? _pointed; // where the right button was let go: menus open there, not at the far end of a wide row

    private void InitSongMenu()
    {
        PreviewMouseRightButtonUp += (_, e) => _pointed = e.GetPosition((UIElement)Content);
        PreviewMouseLeftButtonDown += (_, _) => _pointed = null;
        PreviewKeyDown += (_, _) => _pointed = null;

        // ...and on the song that is on, whichever way it is shown
        foreach (var shown in new FrameworkElement[] { NowCard, MiniPlayer, FullPlayer })
            shown.MouseRightButtonUp += (_, e) =>
            {
                if (_playback.Current is not { } song || e.Handled)
                    return;
                e.Handled = true;
                ShowSongMenu(shown == FullPlayer ? FullMoreButton : shown, [song], new());
            };
        UpNextCard.PreviewMouseRightButtonUp += (_, e) =>
        {
            if (NextUp is not { } song)
                return;
            e.Handled = true;
            ShowSongMenu(UpNextCard, [song], new() { Play = () => RunAsync(_playback.NextAsync) });
        };
    }

    /// <summary>The picked rows of a list, top to bottom.</summary>
    private static (List<Track> Songs, List<int> Rows) Picked(ListBox list)
    {
        if (list.SelectedItems.Count < 2)
            return list.SelectedItem is Track one ? ([one], [list.SelectedIndex]) : ([], []);
        var picked = list.SelectedItems.OfType<Track>().ToHashSet(ReferenceEqualityComparer.Instance);
        var (songs, rows) = (new List<Track>(), new List<int>());
        for (var i = 0; i < list.Items.Count; i++)
            if (picked.Contains(list.Items[i]))
            {
                songs.Add((Track)list.Items[i]);
                rows.Add(i);
            }
        return (songs, rows);
    }

    /// <summary>A row acted on by itself takes the selection, unless it is one of several picked.</summary>
    private static void PickRow(ListBox list, ListBoxItem row)
    {
        if (row.IsSelected)
            return;
        list.SelectedItem = null;
        row.IsSelected = true;
    }

    private void ShowTrackListMenu(FrameworkElement anchor)
    {
        var (songs, rows) = Picked(TrackList);
        ShowSongMenu(anchor, songs, new() { Play = PlaySelected, Playlist = SelectedPlaylist, Rows = rows });
    }

    private void ShowQueueMenu(FrameworkElement anchor)
    {
        var (songs, rows) = Picked(QueueList);
        ShowSongMenu(anchor, songs, new() { Play = () => RunAsync(() => _playback.PlayAtAsync(rows[0])), Queued = rows });
    }

    internal void ShowSongMenu(FrameworkElement anchor, IReadOnlyList<Track> songs, SongPlace place)
    {
        if (songs.Count > 0)
            ShowMenu(anchor, SongItems(anchor, songs, place), songs.Count == 1 ? songs[0] : null, songs.Count == 1 ? null : $"{songs.Count} songs");
    }

    private static string NameOf(IReadOnlyList<Track> songs) => songs.Count == 1 ? songs[0].Title : $"{songs.Count} songs";

    private List<(string Text, Action Run)> SongItems(FrameworkElement anchor, IReadOnlyList<Track> songs, SongPlace place)
    {
        var one = songs.Count == 1 ? songs[0] : null;
        var items = new List<(string Text, Action Run)>(place.First);
        void Line()
        {
            if (items.Count > 0 && items[^1].Text != Divider)
                items.Add((Divider, () => { }));
        }
        void Sub(string text, Func<List<(string Text, Action Run)>> inner) => items.Add(($"{text}  \u25B8", () =>
            ShowMenu(anchor, [("\u2039  Back", () => ShowSongMenu(anchor, songs, place)), (Divider, () => { }), .. inner()], one, one is null ? $"{songs.Count} songs" : null)));

        // ---- play ----
        Line();
        if (place.Play is { } play)
            items.Add(("Play", play));
        items.Add(("Play next", () => { _playback.PlayNext(songs); SaidInSearch($"{NameOf(songs)} will play next."); }));
        items.Add(("Add to queue", () => { _playback.Enqueue(songs); SaidInSearch($"Added {NameOf(songs)} to the queue."); }));

        // ---- the list it is in ----
        if (place.Queued is { } at)
        {
            if (one is not null && at[0] > 0)
                items.Add(("Move up  (Alt+Up)", () => MoveInQueue(at[0], at[0] - 1)));
            if (one is not null && at[0] + 1 < _playback.Queue.Count)
                items.Add(("Move down  (Alt+Down)", () => MoveInQueue(at[0], at[0] + 1)));
            items.Add(("Remove from queue  (Delete)", () => RunAsync(() => RemoveFromQueueAsync(at))));
        }
        if (place.Playlist is { ServerId: not null, ReadOnly: false } playlist && place.Rows.Count > 0)
        {
            if (one is not null)
                AddPlaylistEdits(items, playlist, place.Rows[0]);
            items.Add(("Remove from this playlist  (Delete)", () => RunAsync(() => RemoveFromPlaylistAsync(playlist, place.Rows))));
        }

        // ---- what you think of it ----
        Line();
        var starred = songs.All(t => t.Starred);
        items.Add((starred ? "Remove from favorites" : "Add to favorites", () => RunAsync(() => StarAsync(songs, !starred))));
        if (one is not null)
            AddTasteItems(items, one);
        else
        {
            items.Add(("Like", () => RunAsync(() => MarkAllAsync(songs, Mark.Liked))));
            items.Add(("Dislike", () => RunAsync(() => MarkAllAsync(songs, Mark.Disliked))));
        }
        if (songs.All(t => t.Source == TrackSource.Local ? _service.Ratings is not null : _client is not null))
            Sub(one is { Rating: > 0 } ? $"Rating: {new string('\u2605', one.Rating)}" : "Rate", () => RatingItems(songs));

        // ---- put it somewhere ----
        Line();
        items.Add(("Add to playlist  \u25B8", () => RunAsync(() => PickPlaylistAsync(anchor, songs, place))));
        AddTapeItem(items, anchor, () => Task.FromResult(songs));
        items.Add(("Add to remix studio", () => ShowStudio(songs)));
        if (one is not null)
            items.Add(("Photos and videos", () => ShowSongPhotos(one)));
        if (one is not null)
            items.Add(("Write a note...", () => WriteNote(one)));
        if (one is not null && (one.Source == TrackSource.Local ? one.Id : one.Copy?.Id) is { } onDisk && System.IO.File.Exists(onDisk))
            items.Add(("Play on a TV", () => PlayOnTv(onDisk)));

        // ---- where it comes from ----
        Line();
        if (one is not null)
            AddGoTo(items, one);
        else if (songs.DistinctBy(t => (UnifiedLibrary.Normalize(t.AlbumBy), UnifiedLibrary.Normalize(t.Album))).Count() == 1)
            AddGoTo(items, songs[0]);

        // ---- more songs like it ----
        Line();
        items.Add((one is null ? "Start a mix from these" : "Start a mix  (Ctrl+Shift+M)", () =>
            RunAsync(() => one is not null ? StartMixAsync(one) : NewMixAsync(songs, songs[0], NameOf(songs)))));
        if (one is not null)
        {
            items.Add(("Start Auto DJ from this song", () => RunAsync(() => StartDjAsync(one))));
            if (place.Queued is not null)
                AddMixItems(items, one);
        }

        // ---- the song itself ----
        Line();
        AddInfoItems(items, songs);
        if (one is not null)
            Sub("More", () => MoreItems(anchor, one, place));
        else
            items.Add(("Burn to CD...", () => OpenBurnWindow(songs)));
        return items;
    }

    /// <summary>Changing what the songs say about themselves. </summary>
    private void AddInfoItems(List<(string Text, Action Run)> items, IReadOnlyList<Track> songs)
    {
        items.Add(("Edit info...", () => ShowMetadata(songs)));
        if (songs is [var one])
            items.Add(("Find song info...", () => ShowSongInfo(one)));
    }

    private List<(string Text, Action Run)> MoreItems(FrameworkElement anchor, Track song, SongPlace place)
    {
        var more = new List<(string Text, Action Run)>();
        if (!string.IsNullOrWhiteSpace(song.Album))
        {
            more.Add(("Find album info...", () => ShowAlbumInfo(song)));
            more.Add(("Export preservation bundle...", () => RunAsync(async () =>
            {
                var artist = string.IsNullOrWhiteSpace(song.AlbumBy) ? (song.Artist ?? "") : song.AlbumBy;
                var detail = DiscDetails.Lookup()("cd", artist, song.Album)
                    ?? DiscDetails.Lookup()("record", artist, song.Album)
                    ?? DiscDetails.Lookup()("tape", artist, song.Album);
                var disc = Discs.Find("cd", artist, song.Album)
                    ?? Discs.Find("record", artist, song.Album)
                    ?? Discs.Find("tape", artist, song.Album);
                var msg = await ExportPreservationBundleAsync(
                    disc?.Format ?? "digital",
                    artist,
                    song.Album,
                    disc?.Year,
                    detail?.Genre,
                    disc?.Barcode,
                    disc?.ReleaseId,
                    detail,
                    coverPictureUrl: null,
                    owner: this);
                if (msg is not null)
                    SaidInSearch(msg);
            })));
        }
        AddShare(more, song);
        AddVersion(more, song, anchor);
        more.Add(("Compare versions / masters...", () => OpenCompareVersions(song)));
        more.Add(("Music video...", () => OpenMusicVideo(song)));
        more.Add(("Time the lyrics...", () => RunAsync(() => ShowLyricTimingAsync(song))));
        var playing = _playback.State != PlaybackState.Stopped ? _playback.Current : null;
        if (!Practising && playing is not null && PlaybackController.Same(playing, song))
            more.Add(("Sing and practice", OpenPractice));
        if (playing is not null && !PlaybackController.Same(playing, song))
            more.Add(("Transition from the playing song to this one...", () => EditTransition(playing, song)));
        if (place.Queued is [var i])
        {
            if (i + 1 < _playback.Queue.Count)
                more.Add(("Transition into the next song...", () => EditTransition(_playback.Queue[i], _playback.Queue[i + 1])));
            more.Add(("Save queue as playlist...", () => RunAsync(SaveQueueAsync)));
        }
        more.Add(("Burn to CD...", () => OpenBurnWindow([song])));
        return more;
    }

    private void BurnCdButton_Click(object sender, RoutedEventArgs e) =>
        OpenBurnWindow(_playback.Queue.ToList());

    private void RipCdButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var win = new CdRipWindow(this, _http);
            win.Show();
            win.Activate();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Could not open Read / Rip CD window:\n{ex.Message}", "Read / Rip CD", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    internal void OpenBurnWindow(IReadOnlyList<Track> songs)
    {
        try
        {
            var win = new BurnWindow(this, songs, ResolveLocalPaths);
            win.Show();
            win.Activate();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Could not open Burn CD window:\n{ex.Message}", "Burn to CD", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    internal void OpenMusicVideo(Track song)
    {
        try
        {
            var store = new MusicVideosStore(App.SettingsDir);
            var win = new MusicVideoWindow(this, song, store);
            win.Show();
            win.Activate();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Could not open Music video window:\n{ex.Message}", "Music video", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    internal void OpenCompareVersions(Track song)
    {
        try
        {
            var versions = VersionCompare.GroupVersions(song, _service.AllSongs());
            var win = new CompareVersionsWindow(
                this,
                song,
                versions,
                t => _playback.ResolveUri?.Invoke(t) ?? t.PlaybackUri,
                t => _loudness.Get(LoudnessKey(t, _playback.ResolveUri?.Invoke(t) ?? t.PlaybackUri)),
                () => { AirHold(); _playback.Pause(); },
                () => _playback.Volume,
                pair => ShowStudio(pair));
            win.Show();
            win.Activate();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Could not open Version comparator:\n{ex.Message}", "Compare versions", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private IReadOnlyList<BurnTrack> ResolveLocalPaths(IReadOnlyList<Track> songs)
    {
        var result = new List<BurnTrack>(songs.Count);
        foreach (var song in songs)
        {
            string? path = null;
            if (song.Source == TrackSource.Local)
            {
                if (System.IO.File.Exists(song.PlaybackUri))
                    path = song.PlaybackUri;
            }
            else
            {
                path = (App.Settings.VersionChoices.GetValueOrDefault(song.Id) ? LocalFileFor(song) : null)
                    ?? _offline.Resolve(song)
                    ?? LocalFileFor(song)
                    ?? (_service.LocalCopy(song) is { } copy && System.IO.File.Exists(copy.PlaybackUri) ? copy.PlaybackUri : null);
            }

            var bytes = path is not null ? new System.IO.FileInfo(path).Length : 0L;
            result.Add(new BurnTrack(song, path, bytes));
        }
        return result;
    }

    /// <summary>The search covers the line under the list where things are said, so it says them itself.</summary>
    private void SaidInSearch(string text)
    {
        if (_find is not { IsVisible: true })
            return;
        _findNotice = text;
        FindAgain();
    }

    // ---- several songs at once ----

    private async Task StarAsync(IReadOnlyList<Track> songs, bool on)
    {
        string? error = null;
        var done = 0;
        foreach (var song in songs.Where(t => t.Starred != on).ToList())
        {
            error = await _service.ToggleStarAsync(song);
            if (error is not null)
                break;
            done++;
        }
        UpdateStarButton();
        UpdateBarStar();
        UpdateTasteButtons();
        if (_section == Section.Starred && !on && done > 0)
            ShowView();
        SayInList(error is null ? on ? $"Added {NameOf(songs)} to favorites." : $"Removed {NameOf(songs)} from favorites."
            : done > 0 ? $"{done} of {songs.Count} done. {error}" : error);
    }

    private async Task MarkAllAsync(IReadOnlyList<Track> songs, Mark mark)
    {
        string? error = null;
        foreach (var song in songs.Where(t => !t.Starred && _service.MarkOf(t) != mark).ToList()) // a heart counts for more
            if ((error = await _service.SetMarkAsync(song, mark)) is not null)
                break;
        UpdateTasteButtons();
        SayInList(error ?? (mark == Mark.Liked ? $"Liked {NameOf(songs)}." : $"Disliked {NameOf(songs)}. Mixes will leave them out."));
    }

    private List<(string Text, Action Run)> RatingItems(IReadOnlyList<Track> songs) => Enumerable.Range(0, 6).Reverse().Select(n =>
        ((n == 0 ? "No rating" : new string('\u2605', n)) + (songs.All(t => t.Rating == n) ? "  (now)" : ""), (Action)(() => RunAsync(() => RateAsync(songs, n))))).ToList();

    private async Task RateAsync(IReadOnlyList<Track> songs, int stars)
    {
        try
        {
            foreach (var song in songs)
                await _service.RateAsync(song, stars);
            SayInList(stars == 0 ? $"Took the rating off {NameOf(songs)}." : $"Rated {NameOf(songs)} {stars} of 5.");
        }
        catch (Exception ex) when (ex is System.Net.Http.HttpRequestException or DiscusDesktop.Core.Subsonic.SubsonicException or TaskCanceledException
            or System.IO.IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            SayInList($"Could not save the rating: {ex.Message}");
        }
    }

    /// <summary>The playlists the songs can go in. The menu itself opened without waiting for the server; this step may take a moment.</summary>
    private async Task PickPlaylistAsync(FrameworkElement anchor, IReadOnlyList<Track> songs, SongPlace? place, string? name = null)
    {
        void Show(List<(string Text, Action Run)> rows) =>
            ShowMenu(anchor, place is null ? rows : [("\u2039  Back", () => ShowSongMenu(anchor, songs, place)), (Divider, () => { }), .. rows],
                songs.Count == 1 && name is null ? songs[0] : null, name ?? (songs.Count == 1 ? null : $"{songs.Count} songs"));
        var ask = _service.PlaylistsAsync();
        System.Windows.Controls.Primitives.Popup? waiting = null;
        if (await Task.WhenAny(ask, Task.Delay(150)) != ask)
        {
            Show([("Reading your playlists...", () => { })]);
            waiting = _menu;
        }
        var lists = (await ask).Groups;
        if (waiting is { IsOpen: false })
            return; // clicked away while the server was slow
        // a server playlist takes the server's songs only; one made on this PC takes any
        var server = _client is not null && songs.Any(OnServer);
        var rows = lists.Where(l => l is { ServerId: not null, ReadOnly: false, Kind: GroupKind.Playlist } && (l.IsOwn || server) && l.Key != place?.Playlist?.Key)
            .Select(l => (l.Name, (Action)(() => RunAsync(() => AddToPlaylistAsync(l, songs))))).ToList();
        rows.Insert(0, ("New playlist...", () => RunAsync(() => NewPlaylistAsync(songs))));
        Show(rows);
    }

    private static bool OnServer(Track t) => t.Source == TrackSource.Server || t.Copy is not null;

    private async Task AddToPlaylistAsync(LibraryGroup playlist, IReadOnlyList<Track> songs)
    {
        var fit = playlist.IsOwn ? songs : songs.Where(OnServer).ToList();
        string? error = null;
        var done = 0;
        foreach (var song in fit)
        {
            error = await _service.AddToPlaylistAsync(playlist, song);
            if (error is not null)
                break;
            done++;
        }
        if (done > 0 && SelectedPlaylist is { } open && open.Key == playlist.Key)
            await RefreshPlaylistsAsync(playlist.Key);
        var left = songs.Count - fit.Count;
        SayInList(error is not null ? done > 0 ? $"Added {done} of {fit.Count}. {error}" : error
            : $"Added {NameOf(fit)} to {playlist.Name}." + (left > 0 ? $" {left} {(left == 1 ? "is" : "are")} only on this PC, and a server playlist can't hold {(left == 1 ? "it" : "them")}." : ""));
    }
}
