using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using DiscusDesktop.Core;
using Track = DiscusDesktop.Core.Track;

namespace DiscusDesktop.App;

// Shuffle and repeat, editing the queue, and acting on a whole album, artist, genre or playlist.
public partial class MainWindow
{
    private void InitQueue()
    {
        _playback.Shuffle = App.Settings.Shuffle;
        _playback.Repeat = App.Settings.Repeat;
        _playback.Restarted += () => { SavePlayed(); _tracker = null; }; // the same song again is a new play to count
        ShowPlayModes();
        _service.AlbumOrder = App.Settings.AlbumOrder;
        ShowAlbumOrder();
        RestoreQueue();
        _playback.Changed += SaveQueueOnChange;
        Closing += (_, _) => StoreQueue();
        InitHandoff(); // after the restore, which must not count as something this PC did

        QueueList.PreviewMouseRightButtonUp += (_, e) =>
        {
            if (ItemUnder(QueueList, e) is not { } item)
                return;
            PickRow(QueueList, item);
            e.Handled = true;
            ShowQueueMenu(item);
        };
        QueueList.PreviewKeyDown += QueueList_PreviewKeyDown;
        GroupList.PreviewMouseRightButtonUp += (_, e) =>
        {
            if (ItemUnder(GroupList, e) is not { DataContext: LibraryGroup group } item)
                return;
            e.Handled = true;
            RunAsync(() => ShowGroupMenuAsync(group, item));
        };
    }

    private static ListBoxItem? ItemUnder(ItemsControl list, MouseButtonEventArgs e) =>
        e.OriginalSource is DependencyObject d ? ItemsControl.ContainerFromElement(list, d) as ListBoxItem : null;

    private void ShuffleModeButton_Click(object sender, RoutedEventArgs e)
    {
        _playback.Shuffle = App.Settings.Shuffle = !_playback.Shuffle;
        SavePlayModes();
    }

    /// <summary>Off, then the whole queue, then this song.</summary>
    private void RepeatButton_Click(object sender, RoutedEventArgs e)
    {
        _playback.Repeat = App.Settings.Repeat = (RepeatMode)(((int)_playback.Repeat + 1) % 3);
        SavePlayModes();
    }

    private void SavePlayModes()
    {
        ShowPlayModes();
        if (App.SaveSettings() is { } error)
            ConnectionStatus.Text = error;
    }

    private void ShowPlayModes()
    {
        ShowMode(ShuffleModeButton, _playback.Shuffle, _playback.Shuffle ? "Shuffle on" : "Shuffle off");
        RepeatButton.Content = _playback.Repeat == RepeatMode.One ? "\uE8ED" : "\uE8EE";
        ShowMode(RepeatButton, _playback.Repeat != RepeatMode.Off, _playback.Repeat switch
        {
            RepeatMode.All => "Repeat the queue",
            RepeatMode.One => "Repeat this song",
            _ => "Repeat off",
        });
    }

    private static void ShowMode(Button button, bool on, string text)
    {
        // a filled background as well as brighter ink: the cover's accent can be as grey as the other icons
        button.SetResourceReference(ForegroundProperty, on ? "TextFg" : "SubtleFg");
        if (on)
            button.SetResourceReference(BackgroundProperty, "SelectionBg");
        else
            button.ClearValue(BackgroundProperty);
        button.ToolTip = text;
        AutomationProperties.SetName(button, text);
    }

    // ---- local copy and rating ----

    /// <summary>Only a file that is there: an unplugged drive keeps the last scan, and the server can still stream.</summary>
    private string? LocalFileFor(Track t) =>
        t.Source == TrackSource.Server && UsesThisPc(t) && _service.LocalCopy(t) is { } copy
            && System.IO.File.Exists(copy.PlaybackUri) ? copy.PlaybackUri : null;

    private bool UsesThisPc(Track t)
    {
        if (App.Settings.VersionChoices.TryGetValue(t.Id, out var choice))
            return choice;
        if (App.Settings.ArtistIntentMode && _service.LocalCopy(t) is { } localCopy)
        {
            var cmp = VersionCompare.CompareMasterOrder(localCopy, t);
            if (cmp != 0)
                return cmp < 0;
        }
        return App.Settings.PlayLocalFirst;
    }

    internal Dictionary<string, int> AlbumPlays() => _history.AlbumPlays();

    internal HashSet<string> PulledTodayAlbumKeys()
    {
        var keys = _history.RecentAlbumKeys(DateTime.Now.Date);
        if (_playback.Current is { Album: { Length: > 0 } album } cur)
        {
            var key = PlayHistory.AlbumKey(cur.AlbumBy, album);
            if (key.Length > 0)
                keys.Add(key);
        }
        return keys;
    }

    internal async Task SyncVideoAudioAsync(Track track, TimeSpan position)
    {
        await _playback.PlayAsync(track);
        if (position > TimeSpan.Zero)
            _player.Seek(position);
    }

    internal void PauseForVideo() => _playback.Pause();

    internal void SeekForVideo(TimeSpan position) => _player.Seek(position);

    // whose list of songs is kept: one server can have several users
    private static string LibraryOf(string url, string? user) => $"{url}|{user}";

    /// <summary>For a song that is on the server and on this PC: its two copies, which of them plays, and a way to part them.
    /// For two songs that were parted: a way back.</summary>
    private void AddVersion(List<(string Text, Action Run)> items, Track track, FrameworkElement anchor)
    {
        foreach (var other in _service.PartedFrom(track))
            items.Add(($"Join with the copy on {(other.Source == TrackSource.Local ? "this PC" : "the server")} again", () => PartCopies(track, other, false)));
        if (_service.ServerCopy(track) is not { } there || _service.LocalCopy(there) is not { } here)
            return;
        static string About(Track t) => string.Join(", ", new[] { t.Format, t.DurationText, t.Size > 0 ? $"{t.Size / 1048576.0:0.0} MB" : null }.Where(s => !string.IsNullOrEmpty(s)));
        items.Add(("On the server and this PC  \u25B8", () =>
        {
            var hasFile = System.IO.File.Exists(here.PlaybackUri);
            var local = hasFile && (track.Source == TrackSource.Local || _playback.ResolveUri?.Invoke(there) == here.PlaybackUri); // what would really play
            List<(string Text, Action Run)> copies =
            [
                ($"This PC: {About(here)}{(local ? "  (plays)" : "")}", () => { if (hasFile && !local) RunAsync(() => PickVersionAsync(there, true)); }),
                ($"Server: {About(there)}{(local ? "" : "  (plays)")}", () => { if (local && _client is not null) RunAsync(() => PickVersionAsync(there, false)); }),
                ("These are different songs", () => PartCopies(there, here, true)),
            ];
            ShowMenu(anchor, copies, track);
        }));
    }

    /// <summary>Shows a wrongly joined pair as two songs, or joins it again. No file and nothing on the server changes.</summary>
    private void PartCopies(Track a, Track b, bool part)
    {
        var (server, file) = a.Source == TrackSource.Server ? (a, b) : (b, a);
        var key = LibraryService.SplitKey(server.Id, file.Id);
        App.Settings.SplitSongs.RemoveAll(k => k == key);
        if (part)
            App.Settings.SplitSongs.Add(key);
        SavePlayModes();
        _service.FindCopies();
        _service.Dress(_playback.Queue);
        ShowView();
        SayInList(part ? $"{a.Title} is two songs now. The menu of either one joins them again." : $"{a.Title} is one song again.");
    }

    /// <summary>The server's list told of more copies: rows that show one of the two are read again.</summary>
    private void OnCopiesFound()
    {
        _service.Dress(_playback.Queue);
        if (_shown.Any(t => t.Source == TrackSource.Local && t.Copy is not null))
            ShowView();
    }

    private async Task PickVersionAsync(Track track, bool local)
    {
        App.Settings.VersionChoices[track.Id] = local;
        SavePlayModes();
        SayInList($"{track.Title} now plays from {(local ? "this PC" : "the server")}.");
        if (_playback.State != PlaybackState.Stopped && _playback.Current is { } current && PlaybackController.Same(current, track))
        {
            var (at, paused) = (_playback.Position, _playback.State == PlaybackState.Paused); // carry on where it was, from the other copy
            await _playback.PlayAtAsync(_playback.Index);
            _playback.Seek(at);
            if (paused)
                _playback.Pause();
            await UpdateNowDetailsAsync(current); // the badge and waveform belong to the copy
        }
        else
            ApplyAudioSettings(); // it may be waiting as the next song
    }

    // ---- stars on whole albums and artists ----

    private void AddGroupStar(List<(string Text, Action Run)> items, LibraryGroup group)
    {
        if (_client is not { } client || group.ServerId is null || group.Kind is not (GroupKind.Album or GroupKind.Artist))
            return;
        var what = group.Kind == GroupKind.Album ? "album" : "artist";
        items.Add((group.Starred ? $"Remove {what} from favorites" : $"Add {what} to favorites", () => RunAsync(async () =>
        {
            try
            {
                await client.StarGroupAsync(group.Kind, group.ServerId, !group.Starred);
            }
            catch (Exception ex) when (ex is System.Net.Http.HttpRequestException or DiscusDesktop.Core.Subsonic.SubsonicException or TaskCanceledException)
            {
                SayInList($"Could not change the favorite: {ex.Message}");
                return;
            }
            var at = _groups.FindIndex(g => g.Kind == group.Kind && g.ServerId == group.ServerId);
            if (at < 0)
                return;
            var selected = GroupList.SelectedIndex;
            _groups[at] = group with { Starred = !group.Starred };
            _suppressGroupSelection = true;
            ListGroups();
            GroupList.SelectedIndex = selected;
            _suppressGroupSelection = false;
        })));
    }

    // ---- what Search shows before anything is typed ----

    private const int RecentKept = 8;

    private void SearchBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
            RememberSearch();
    }

    private void RememberSearch()
    {
        if (_section == Section.Search)
            Remember(SearchBox.Text.Trim());
    }

    private void Remember(string query)
    {
        if (query.Length == 0)
            return;
        var recent = App.Settings.RecentSearches;
        recent.RemoveAll(r => string.Equals(r, query, StringComparison.CurrentCultureIgnoreCase));
        recent.Insert(0, query);
        if (recent.Count > RecentKept)
            recent.RemoveRange(RecentKept, recent.Count - RecentKept);
        SavePlayModes();
    }

    private async Task ShowSearchStartAsync(int token)
    {
        RecentPanel.Children.Clear();
        foreach (var query in App.Settings.RecentSearches)
            RecentPanel.Children.Add(Choice(query, () => SearchBox.Text = query));
        RecentBlock.Visibility = RecentPanel.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        GenrePanel.Children.Clear();
        GenreBlock.Visibility = Visibility.Collapsed;
        SearchStart.Visibility = RecentBlock.Visibility; // recent searches do not wait for the server
        var (genres, _) = await _service.GenresAsync();
        if (token != _viewToken)
            return;
        foreach (var genre in genres)
            GenrePanel.Children.Add(Choice(genre.Name, () => GoTo(Section.Genres, genre)));
        GenreBlock.Visibility = genres.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        var any = RecentPanel.Children.Count + genres.Count > 0;
        SearchStart.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
        ShowState(any ? null : "Type a song, artist or album name.");
    }

    private Button Choice(string text, Action run)
    {
        var button = new Button { Content = text, Style = (Style)FindResource("Btn"), Margin = new Thickness(0, 0, 8, 8) };
        button.Click += (_, _) => run();
        return button;
    }

    private void ClearRecent_Click(object sender, RoutedEventArgs e)
    {
        App.Settings.RecentSearches.Clear();
        SavePlayModes();
        ShowView();
    }

    // ---- album order ----

    private static string OrderName(AlbumOrder order) => order switch
    {
        AlbumOrder.Newest => "Newest",
        AlbumOrder.RecentlyPlayed => "Recently played",
        AlbumOrder.MostPlayed => "Most played",
        AlbumOrder.Random => "Random",
        AlbumOrder.Starred => "Favorites",
        _ => "Name",
    };

    private static string OrderName(SongOrder order) => order == SongOrder.Newest ? "Recently added" : order.ToString();

    /// <summary>The one button sorts the songs on Songs and the albums on Albums.</summary>
    private void ShowAlbumOrder()
    {
        if (_section == Section.Songs)
        {
            AlbumOrderButton.Content = $"Sort: {OrderName(App.Settings.SongOrder)}";
            AutomationProperties.SetName(AlbumOrderButton, $"Song order: {OrderName(App.Settings.SongOrder)}");
            return;
        }
        AlbumOrderButton.Content = $"Sort: {OrderName(_service.AlbumOrder)}";
        AutomationProperties.SetName(AlbumOrderButton, $"Album order: {OrderName(_service.AlbumOrder)}");
    }

    private void AlbumOrderButton_Click(object sender, RoutedEventArgs e)
    {
        if (_section == Section.Songs)
            ShowMenu(AlbumOrderButton, Enum.GetValues<SongOrder>().Select(order => ((order == App.Settings.SongOrder ? "\u2713 " : "") + OrderName(order), (Action)(() =>
            {
                App.Settings.SongOrder = order;
                SavePlayModes();
                ShowView();
            }))).ToList());
        else
            ShowMenu(AlbumOrderButton, Enum.GetValues<AlbumOrder>().Select(order => (OrderName(order), (Action)(() =>
        {
            _service.AlbumOrder = App.Settings.AlbumOrder = order;
            ShowAlbumOrder();
            SavePlayModes();
            ShowView();
        }))).ToList());
    }

    // ---- the queue between starts ----

    private readonly Dictionary<string, string> _streamUrls = [];
    private (int, int, PlaybackState) _stored;

    private static string QueuePath => System.IO.Path.Combine(App.SettingsDir, "queue.json");

    /// <summary>The address of a restored server song, built once: gapless playback compares it.</summary>
    private string StreamUrlFor(Track t)
    {
        if (_client is null)
            return "";
        if (!_streamUrls.TryGetValue(t.Id, out var url))
            _streamUrls[t.Id] = url = _client.BuildStreamUrl(t.Id, t.Format);
        return url;
    }

    private void RestoreQueue()
    {
        if (QueueStore.Load(QueuePath, App.Settings.ServerUrl) is { } saved)
            _playback.Restore(saved.Tracks, saved.Index, saved.Position);
    }

    private void SaveQueueOnChange()
    {
        var now = (_playback.QueueVersion, _playback.Index, _playback.State);
        if (now == _stored || _playback.Opening)
            return;
        _stored = now;
        StoreQueue();
    }

    private void StoreQueue() =>
        QueueStore.Save(QueuePath, App.Settings.ServerUrl, _playback.Queue, _playback.Index, _playback.Position);

    // ---- go to album or artist ----

    private LibraryGroup? _wanted;

    private void AddGoTo(List<(string Text, Action Run)> items, Track t)
    {
        var artist = UnifiedLibrary.Normalize(t.Artist);
        if (!string.IsNullOrWhiteSpace(t.Album))
            items.Add(("Go to album", () => GoTo(Section.Albums,
                new LibraryGroup(GroupKind.Album, $"{UnifiedLibrary.Normalize(t.AlbumBy)}|{UnifiedLibrary.Normalize(t.Album)}", t.Album, 0, t.AlbumId, t.AlbumBy))));
        if (!string.IsNullOrWhiteSpace(t.Artist))
        {
            items.Add(("Go to artist", () => GoTo(Section.Artists,
                new LibraryGroup(GroupKind.Artist, artist, t.Artist, 0, t.ArtistId))));
            items.Add((ArtistPageText, () => ShowArtist(t.Artist)));
        }
    }

    private void GoTo(Section section, LibraryGroup group)
    {
        CloseFind(restore: false);
        if (section != Section.Albums)
            _backArtist = null;
        _albumFrom = section != Section.Albums ? null : _shownPage?.Source is HomeWindow ? "Home" : IsGetMusic(_shownPage?.Source) ? "Get music" : _section == Section.Search ? "Search" : null;
        (_discVisit, _discLook) = (false, null);
        CloseFullPlayer(animate: false);
        HidePage();
        CloseArtistPage();
        _wanted = group;
        var tab = Tabs.Children.OfType<RadioButton>().Append(PlaylistsTab).First(b => (string)b.Tag == section.ToString());
        if (tab.IsChecked == true)
            ShowView();
        else
            tab.IsChecked = true;
    }

    /// <summary>Selects the album or artist that was asked for once its list is there; albums come a page at a time, so a
    /// missing one is put at the top.</summary>
    private void OpenWantedGroup()
    {
        if (_wanted is not { } wanted)
            return;
        (_wanted, _flying) = (null, null);
        if (!(_section switch
        {
            Section.Albums => wanted.Kind == GroupKind.Album, Section.Genres => wanted.Kind == GroupKind.Genre,
            Section.Playlists => wanted.Kind is GroupKind.Playlist or GroupKind.Smart, _ => wanted.Kind == GroupKind.Artist,
        }))
            return;
        var group = _groups.FirstOrDefault(g => wanted.ServerId is not null && g.ServerId == wanted.ServerId)
            ?? _groups.FirstOrDefault(g => g.Key == wanted.Key);
        if (group is null)
        {
            _groups.Insert(0, group = wanted);
            ListGroups();
        }
        ShowTiles(_groups.IndexOf(group) + 1);
        GroupList.SelectedItem = group;
        GroupList.ScrollIntoView(group);
        if (AlbumGrid)
            OpenPickedAlbum();
    }

    // ---- the queue ----

    private void QueueList_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        var i = QueueList.SelectedIndex;
        if (i < 0)
            return;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.Delete)
            RunAsync(() => RemoveFromQueueAsync(Picked(QueueList).Rows));
        else if (Keyboard.Modifiers == ModifierKeys.Alt && key is Key.Up or Key.Down)
            MoveInQueue(i, key == Key.Up ? i - 1 : i + 1);
        else if (key == Key.Apps || (key == Key.F10 && Keyboard.Modifiers == ModifierKeys.Shift))
        {
            if (QueueList.ItemContainerGenerator.ContainerFromIndex(i) is ListBoxItem item)
                ShowQueueMenu(item);
        }
        else
            return;
        e.Handled = true;
    }

    private void MoveInQueue(int from, int to)
    {
        if (to < 0 || to >= _playback.Queue.Count)
            return;
        _playback.Move(from, to);
        FocusQueueRow(to);
    }

    private async Task RemoveFromQueueAsync(IReadOnlyList<int> rows)
    {
        foreach (var row in rows.OrderDescending())
            await _playback.RemoveAtAsync(row);
        FocusQueueRow(Math.Min(rows.Min(), _playback.Queue.Count - 1));
    }

    /// <summary>An edit rebuilds the rows and scrolls to the playing song: go back to the row being worked on.</summary>
    private void FocusQueueRow(int index)
    {
        if (index < 0)
            return;
        QueueList.SelectedIndex = index;
        QueueList.ScrollIntoView(QueueList.Items[index]);
        QueueList.UpdateLayout();
        (QueueList.ItemContainerGenerator.ContainerFromIndex(index) as ListBoxItem)?.Focus();
    }

    private async Task SaveQueueAsync()
    {
        // a server playlist takes the server's songs; without any, or without a server, the whole queue is kept on this PC
        var songs = _playback.Queue.Where(t => t.Source == TrackSource.Server).ToList();
        if (songs.Count == 0 || _client is null)
            songs = _playback.Queue.ToList();
        if (songs.Count == 0)
            return;
        var left = _playback.Queue.Count - songs.Count;
        var name = PromptWindow.AskName(this, "Save queue", "Name of the new playlist", "", "Save");
        if (name is null)
            return;
        var error = await _service.CreatePlaylistAsync(name, songs);
        if (error is null && _section == Section.Playlists)
            await RefreshPlaylistsAsync(SelectedPlaylist?.Key);
        SayInList(error ?? $"Saved {songs.Count} songs as {name}." + (left > 0 ? $" {left} local-only songs were left out." : ""));
    }

    // ---- whole albums, artists, genres and playlists ----

    internal void ShowAlbumMenu(LibraryGroup album, FrameworkElement anchor) => _ = ShowGroupMenuAsync(album, anchor);

    /// <summary>The menu opens at once; the songs are fetched when something is picked, so a big artist does not hold it up.</summary>
    private Task ShowGroupMenuAsync(LibraryGroup group, FrameworkElement anchor)
    {
        Action With(Action<List<Track>> use) => () => RunAsync(async () =>
        {
            var result = await GroupSongsAsync(group);
            var songs = result.Tracks.ToList();
            if (songs.Count == 0)
            {
                SayInList(result.Message ?? $"{group.Name} has no songs.");
                return;
            }
            use(songs);
            if (result.HasMore) // a genre comes a page at a time: say so rather than let it pass for all of it
                SayInList($"Took the first {songs.Count} songs of {group.Name}.");
        });
        var items = new List<(string Text, Action Run)>
        {
            ("Play", With(songs => PlayList(songs, shuffle: false))),
            ("Shuffle", With(songs => PlayList(songs, shuffle: true))),
            ("Play next", With(songs => _playback.PlayNext(songs))),
            ("Add to queue", With(songs => _playback.Enqueue(songs))),
        };
        AddRealDiscs(items, group);
        items.Add((Divider, () => { }));
        items.Add(("Add to playlist  \u25B8", With(songs => RunAsync(() => PickPlaylistAsync(anchor, songs, null, group.Name)))));
        AddTapeItem(items, anchor, async () => (await GroupSongsAsync(group)).Tracks);
        items.Add(("Edit info...", With(songs => ShowMetadata(songs))));
        AddGroupStar(items, group);
        if (group.Kind == GroupKind.Artist)
            items.Add(("Artist page...", () => ShowArtist(group.Name)));
        items.Add(("Start a mix", () => RunAsync(() => StartGroupMixAsync(group))));
        if (group is { ServerId: not null, IsOwn: false, Kind: GroupKind.Album or GroupKind.Playlist })
            items.Add((_offline.IsMarked(KindOf(group), group.ServerId) ? "Remove offline copy" : "Keep offline",
                () => _ = ToggleOfflineAsync(group)));
        AddTruckItem(items, group);
        AddShare(items, group);
        if (group.Kind == GroupKind.Playlist)
        {
            items.Add((Divider, () => { }));
            AddPlaylistNames(items, group);
            if (!group.IsOwn && _client is not null)
                items.Add(("Sync playlist...", () => _ = SyncPlaylistAsync(group)));
        }
        ShowMenu(anchor, items, heading: group.Name);
        return Task.CompletedTask;
    }

    private async Task<ListResult> GroupSongsAsync(LibraryGroup group) => group.Kind switch
    {
        GroupKind.Genre => await _service.GenreAsync(group.Name),
        GroupKind.Playlist or GroupKind.Smart => await _service.PlaylistTracksAsync(group),
        _ => await _service.GroupTracksAsync(group),
    };

    /// <summary>Playing a list sets shuffle to what was asked for, so the button always tells the truth.</summary>
    private void PlayList(IReadOnlyList<Track> songs, bool shuffle)
    {
        _playback.Shuffle = App.Settings.Shuffle = shuffle;
        SavePlayModes();
        var start = shuffle ? ShuffleStart(songs) : 0;
        RunAsync(() => _playback.PlayFromAsync(songs, start));
    }
}