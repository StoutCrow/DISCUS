using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using DiscusDesktop.Core;
using Track = DiscusDesktop.Core.Track;

namespace DiscusDesktop.App;

// The one search (Ctrl+F, Ctrl+K or the box at the top): your music and discs, lyrics kept on this PC, settings and pages,
// then what to get. Nothing outside your own server is asked until a "To get" row is picked.
public partial class MainWindow
{
    private const int FindMost = 6, FindSongsMost = 8;

    private FindView? _find;
    private IInputElement? _beforeFind;
    private CancellationTokenSource? _findAsk;

    // what there is to find; read again when the library or the server changed
    private IReadOnlyList<FindEntry> _findSongs = [];
    private List<FindEntry> _findAlbums = [], _findArtists = [], _findPlaylists = [], _findServerSongs = [];
    private List<FindEntry> _findTitles = [];
    private List<LibraryGroup> _findAlbumGroups = [];
    private (object? Client, object? Local) _findRead;
    private bool _findReading, _findReadAgain, _findSongsReading, _findWhole;
    private string _findTrouble = ""; // why some of the library is missing
    private HashSet<LibraryGroup> _findMissing = [];
    private object? _findSongsRead;
    private string _findNotice = ""; // what just happened, until the text changes
    private volatile IReadOnlyList<(Track Song, LyricText Text)> _findLyrics = [];
    private (object? Local, int Offline) _lyricsRead;
    private bool _lyricsReading;

    private void InitFind()
    {
        _find = new FindView();
        Grid.SetRowSpan(_find, 5);
        Grid.SetColumnSpan(_find, 2);
        Panel.SetZIndex(_find, 1000); // over the pages, the full player and the machine
        ((Grid)Content).Children.Add(_find);
        _find.Typed += () =>
        {
            _findNotice = "";
            FindTyped();
        };
        _find.Dismissed += () => CloseFind(restore: true);
        _find.Chosen += (row, second) =>
        {
            RememberFound();
            (second && row.Queue is not null ? row.Queue : row.Run)?.Invoke();
        };
        _find.Menu += (row, anchor) =>
        {
            RememberFound();
            if (row.Song is { } song)
                ShowSongMenu(anchor, [song], new() { Play = row.Run });
            else
                ShowMenu(anchor, row.Menu!());
        };
        // the library is often still coming in when the search is opened right after the start: what is typed then finds it as it comes
        _service.AllSongsChanged += () =>
        {
            if (_find.IsVisible)
                ReadForFind();
            else if (_studio is not null)
                ReadSongsForFind();
        };
        InputBindings.Add(new KeyBinding(new KeyCommand(() => OpenFind()), Key.K, ModifierKeys.Control));
        SearchBox.PreviewTextInput += (_, e) =>
        {
            e.Handled = true;
            OpenFind(e.Text);
        };
    }

    /// <summary>Opens the search over whatever is shown. Without <paramref name="typed"/> it starts from what the box at the top holds.</summary>
    internal void OpenFind(string? typed = null)
    {
        if (_find is null)
            return;
        CloseVisuals(); // Ctrl+K gets here without passing its keys
        if (!_find.IsVisible)
        {
            _beforeFind = Keyboard.FocusedElement;
            _find.Visibility = Visibility.Visible;
        }
        _find.Box.Text = typed ?? (_section == Section.Search ? SearchBox.Text : "");
        _find.Box.CaretIndex = _find.Box.Text.Length;
        if (typed is null)
            _find.Box.SelectAll();
        _find.UpdateLayout(); // a box that was never laid out cannot take the focus
        _find.Box.Focus();
        Dispatcher.BeginInvoke(() => _find.Box.Focus(), DispatcherPriority.Input); // again, after what opened it lets go
        _findTitles = TitleEntries(); // few, and already in memory
        ReadForFind();
        ReadLyricsForFind();
        FindTyped();
    }

    private void RememberFound()
    {
        var query = _find!.Box.Text.Trim();
        if (query.Length > 1)
            Remember(query);
    }

    private void CloseFind(bool restore)
    {
        if (_find is not { IsVisible: true })
            return;
        _findAsk?.Cancel();
        _find.Visibility = Visibility.Collapsed;
        if (!restore)
            return;
        if (_beforeFind is UIElement { IsVisible: true } was && was != SearchBox)
            was.Focus();
        else
            Keyboard.ClearFocus();
    }

    /// <summary>Before going to a place: the big player and the machine would cover it.</summary>
    private void LeaveForFind()
    {
        CloseFind(restore: false);
        if (_screen)
            LeaveScreen();
        if (_machineOpen)
            CloseMachine();
        CloseFullPlayer(animate: false);
    }

    // ---- reading what there is ----

    private void ReadForFind()
    {
        ReadSongsForFind();
        ReadGroupsForFind();
    }

    private async void ReadSongsForFind()
    {
        await TakeSongsAsync(); // what is known already
        if (_findSongsReading)
            return;
        _findSongsReading = true;
        _findTrouble = "";
        FindAgain();
        try
        {
            var problem = await _service.ReadAllAsync();
            _findTrouble = _client is not null ? problem ?? ""
                : App.Settings.ServerUrl is { Length: > 0 } ? "Your server is not connected, so only the songs on this PC are searched." : "";
            await TakeSongsAsync();
        }
        finally
        {
            _findSongsReading = false;
            FindAgain();
        }
    }

    private async Task TakeSongsAsync()
    {
        var songs = _service.AllSongs();
        if (ReferenceEquals(songs, _findSongsRead))
            return;
        _findSongsRead = songs;
        var entries = await Task.Run(() => songs.Select(FindEntry.Of).ToList());
        if (!ReferenceEquals(songs, _findSongsRead))
            return; // newer ones are on their way
        _findSongs = entries;
        FindAgain();
        _studio?.SongsCameIn();
    }

    private async void ReadGroupsForFind()
    {
        if (_findReading)
        {
            _findReadAgain |= _findRead != (_client, _service.LocalTracks);
            return;
        }
        var now = ((object?)_client, (object?)_service.LocalTracks);
        _findReading = true;
        _findReadAgain = false;
        try
        {
            // playlists are few and change often, so they are read at every opening
            var (lists, _) = await _service.PlaylistsAsync();
            _findPlaylists = lists.Select(g => new FindEntry(g.Name, g.Kind == GroupKind.Smart ? "Smart playlist" : "Playlist", g)).ToList();
            _findAlbums = AlbumEntries(_findAlbumGroups, _findWhole); // the shelf marks may have changed since
            FindAgain();
            if (now == _findRead)
                return;

            var (artists, _) = await _service.ArtistsAsync();
            _findArtists = artists.Select(g => new FindEntry(g.Name, "Artist", g)).ToList();
            FindAgain();

            var seen = new HashSet<string>();
            var albums = new List<LibraryGroup>();
            var complete = true;
            for (var page = 0; ; page++)
            {
                var found = await _service.AlbumsAsync(page, seen, order: AlbumOrder.Name);
                if (found.Superseded is { } keys)
                    albums.RemoveAll(g => g.ServerId is null && keys.Contains(g.Key));
                albums.AddRange(found.Groups);
                complete &= _client is null || found.Message is null;
                (_findAlbumGroups, _findWhole) = (albums, false);
                _findAlbums = AlbumEntries(albums, whole: false);
                FindAgain();
                if (!found.HasMore)
                    break;
            }
            // only when every album was seen can one be said to be missing
            _findWhole = App.Settings.ServerUrl is not { Length: > 0 } || _client is not null && complete;
            _findAlbums = AlbumEntries(albums, _findWhole);
            if (complete)
                _findRead = now; // else asked again at the next opening
        }
        catch (Exception ex)
        {
            if (_find is { IsVisible: true })
                ShowPlaybackError($"Could not read the library for search: {ex.Message}");
        }
        finally
        {
            _findReading = false;
            FindAgain();
            if (_findReadAgain && now != ((object?)_client, (object?)_service.LocalTracks) && _find is { IsVisible: true })
                ReadGroupsForFind(); // a sign-in or a scan came in between
        }
    }

    /// <summary>One entry an album, saying which formats of it are on the shelf; "vinyl", "CD" and "tape" find those.</summary>
    private List<FindEntry> AlbumEntries(IEnumerable<LibraryGroup> albums, bool whole)
    {
        var of = Discs.Lookup();
        var all = albums.ToList();
        var missing = whole ? MissingDiscs(Discs.All(), all) : [];
        _findMissing = missing;
        return all.Concat(missing).Select(g =>
        {
            var has = of(g);
            var (shelf, words) = ("", "");
            foreach (var (format, name, also) in new[] { (OwnedFormats.Record, "record", "vinyl lp disc"), (OwnedFormats.Cd, "CD", "disc"), (OwnedFormats.Tape, "tape", "cassette") })
                if (has.HasFlag(format))
                {
                    shelf += (shelf.Length == 0 ? "On your shelf: " : ", ") + name;
                    words += $" {name} {also}";
                }
            if (missing.Contains(g))
                shelf += ", not in library";
            var detail = string.Join(" · ", new[] { g.Artist, g.Year > 0 ? g.Year.ToString() : null, shelf }.Where(s => !string.IsNullOrEmpty(s)));
            return new FindEntry(g.Name, detail, g, words);
        }).ToList();
    }

    /// <summary>Lyrics already on this PC: .lrc files and tags beside the songs here and the songs kept offline, and what was
    /// found online before. Tags are slow to read, so what they said is kept in find-lyrics.json.</summary>
    private async void ReadLyricsForFind()
    {
        var now = ((object?)_service.LocalTracks, _offline.Count);
        if (_lyricsReading || now == _lyricsRead)
            return;
        _lyricsReading = true;
        var songs = _service.LocalTracks.Select(t => (Song: t, File: t.PlaybackUri))
            .Concat(_offline.Tracks().Select(t => (Song: t, File: _offline.Resolve(t) ?? "")))
            .DistinctBy(x => UnifiedLibrary.DedupeKey(x.Song)).ToList();
        var online = Online;
        var cache = Path.Combine(App.SettingsDir, "find-lyrics.json");
        try
        {
            await Task.Run(() => ReadLyrics(songs, online, cache));
            _lyricsRead = now;
        }
        finally
        {
            _lyricsReading = false;
            FindAgain();
        }
    }

    private void ReadLyrics(List<(Track Song, string File)> songs, OnlineLyrics online, string cache)
    {
        Dictionary<string, KeyValuePair<long, string>> before = [], after = [];
        try
        {
            if (File.Exists(cache))
                before = JsonSerializer.Deserialize<Dictionary<string, KeyValuePair<long, string>>>(File.ReadAllText(cache)) ?? [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // read from the songs again
        }
        var found = new List<(Track, LyricText)>();
        var read = 0;
        foreach (var (song, file) in songs)
        {
            try
            {
                var text = "";
                if (File.Exists(file))
                {
                    var lrc = new FileInfo(Path.ChangeExtension(file, ".lrc"));
                    var stamp = File.GetLastWriteTimeUtc(file).Ticks + (lrc.Exists ? lrc.LastWriteTimeUtc.Ticks : 0);
                    text = before.TryGetValue(file, out var was) && was.Key == stamp ? was.Value : Words(LocalLyrics.Read(file));
                    after[file] = new(stamp, text);
                }
                if (text.Length == 0)
                    text = Words(online.Kept(song));
                if (text.Length > 0 && new LyricText(text) is { IsEmpty: false } ready)
                    found.Add((song, ready));
            }
            catch (Exception)
            {
                // one bad file must not end the search
            }
            if (++read % 500 == 0)
            {
                _findLyrics = found.ToArray();
                Dispatcher.BeginInvoke(FindAgain);
            }
        }
        _findLyrics = found.ToArray();
        try
        {
            File.WriteAllText(cache, JsonSerializer.Serialize(after));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // read from the songs again next time
        }

        static string Words(Lyrics? lyrics) => lyrics is null ? "" : string.Join("\n", lyrics.Lines.Select(l => l.Text));
    }

    // ---- searching ----

    private void FindAgain()
    {
        if (_find is { IsVisible: true })
            FindShow(_find.Box.Text.Trim());
    }

    /// <summary>What was read shows at once. Only while the server's own list is not here is it asked for each search, once typing has settled.</summary>
    private async void FindTyped()
    {
        if (_find is not { IsVisible: true })
            return;
        _findAsk?.Cancel();
        var ask = _findAsk = new CancellationTokenSource();
        var query = _find.Box.Text.Trim();
        _findServerSongs = [];
        _find.StartOver();
        FindShow(query);
        if (query.Length == 0 || _client is null || _service.AllRead)
            return;
        try
        {
            await Task.Delay(250, ask.Token);
            var result = await _service.SearchAsync(query, ct: ask.Token);
            if (ask.IsCancellationRequested)
                return;
            var here = _findSongs.Select(e => UnifiedLibrary.DedupeKey((Track)e.Target)).ToHashSet();
            _findServerSongs = result.Tracks.Where(t => t.Source != TrackSource.Local && here.Add(UnifiedLibrary.DedupeKey(t)))
                .Select(FindEntry.Of).ToList();
            FindShow(query);
        }
        catch (Exception ex) when (ex is OperationCanceledException or System.Net.Http.HttpRequestException or DiscusDesktop.Core.Subsonic.SubsonicException)
        {
            // what is on this PC is already shown
        }
    }

    private void FindShow(string query)
    {
        var groups = new List<(int Order, List<FindRow> Rows, int Score)>();
        void Group(string heading, IEnumerable<FindRow> rows)
        {
            var list = rows.ToList();
            if (list.Count == 0)
                return;
            // a group whose best name is what was typed goes above one that only mentions it
            var best = Finder.Fold(list[0].Name);
            var typed = Finder.Fold(query);
            var score = typed.Length == 0 ? 2 : best == typed ? 0 : best.StartsWith(typed, StringComparison.Ordinal) ? 1 : 2;
            list.Insert(0, new FindRow(heading) { IsHeading = true });
            groups.Add((groups.Count, list, score));
        }

        var near = false;
        if (query.Length == 0)
        {
            var recent = App.Settings.RecentSearches.Select(q => new FindRow(q) { Run = () => SearchAgain(q) }).ToList();
            if (recent.Count > 0)
                recent.Add(new FindRow("Clear recent searches") { Run = ClearRecentFound });
            Group("Recent searches", recent);
            Group("Pages", FindPages().Select(e => (FindRow)e.Target));
        }
        else
        {
            var songs = _findSongs.Concat(_findServerSongs).ToList();
            var sung = _findLyrics.Select(l => (l.Song, Line: l.Text.Line(query))).Where(x => x.Line is not null).Take(FindMost).ToList();
            var fit = Finder.Best;
            if (sung.Count == 0 && new[] { songs, _findAlbums, _findTitles, _findArtists, _findPlaylists }.All(l => fit(l, query, 1).Count == 0))
            {
                fit = Finder.Closest; // a slip of the finger: what is nearly it
                near = true;
            }
            var shown = fit(songs, query, FindSongsMost + 1).Select(e => (Track)e.Target).ToList();
            var rows = shown.Take(FindSongsMost).Select((t, i) => SongRow(t, shown.Take(FindSongsMost).ToList(), i)).ToList();
            if (shown.Count > FindSongsMost)
                rows.Add(new FindRow("Show all matching songs") { Run = () => ShowAllSongs(query) });
            Group("Songs", rows);
            Group("Albums", fit(_findAlbums, query, FindMost).Select(AlbumRow));
            Group("On your shelves", fit(_findTitles, query, FindMost).Select(TitleRow));
            Group("Artists", fit(_findArtists, query, FindMost).Select(ArtistRow));
            Group("Playlists", fit(_findPlaylists, query, FindMost).Select(PlaylistRow));
            near &= groups.Count > 0;
            var sungSongs = sung.Select(x => x.Song).ToList();
            Group("In lyrics", sung.Select((x, i) => SongRow(x.Song, sungSongs, i) with
                { Name = x.Song.Title, Detail = $"“{x.Line}”  {x.Song.Artist}" }));
            Group("Settings", Finder.Best(FindSettings(), query, FindMost).Select(e => (FindRow)e.Target));
            Group("Pages", Finder.Best(FindPages(), query, FindMost).Select(e => (FindRow)e.Target));
        }

        var all = groups.OrderBy(g => g.Score).ThenBy(g => g.Order).SelectMany(g => g.Rows).ToList();
        var nothing = all.Count == 0 && query.Length > 0;
        if (query.Length > 1 && AddOns.GetMusic is not null)
        {
            all.Add(new FindRow("To get") { IsHeading = true });
            all.Add(new FindRow($"Look for the song “{query}” in Get music", "Searches the music services") { Outside = true, Run = () => GetFound(query, album: false) });
            all.Add(new FindRow($"Look for the album “{query}” in Get music", "Searches the music services") { Outside = true, Run = () => GetFound(query, album: true) });
        }
        var note = string.Join("  ", new[]
        {
            _findNotice,
            nothing ? "Nothing of yours matches." : near ? "Nothing matches exactly. These come closest." : "",
            _findReading || _findSongsReading ? "Still reading your library…" : "",
            query.Length > 0 ? _findTrouble : "",
            _lyricsReading && query.Length > 2 ? "Still reading lyrics…" : "",
        }.Where(s => s.Length > 0));
        _find!.Show(all, note);
    }

    // ---- rows and what they do ----

    private void SearchAgain(string query)
    {
        _find!.Box.Text = query;
        _find.Box.CaretIndex = query.Length;
    }

    private void ClearRecentFound()
    {
        App.Settings.RecentSearches.Clear();
        SavePlayModes();
        _find!.StartOver();
        FindAgain();
    }

    private FindRow SongRow(Track t, IReadOnlyList<Track> list, int i)
    {
        void Play()
        {
            CloseFind(restore: true);
            RunAsync(() => _playback.PlayFromAsync(list.ToList(), i));
        }
        void Queue() => Queued(t.Title, [t]);
        return new FindRow(t.Title, t.Subtitle)
        {
            Cover = t, HasArt = true, Run = Play, Queue = Queue,
            Mark = t.Source == TrackSource.Server && t.IsOffline ? "Offline" : "",
            Song = t,
        };
    }

    private void Queued(string what, IReadOnlyList<Track> songs)
    {
        foreach (var song in songs)
            _playback.Enqueue(song);
        _findNotice = $"Added {what} to the queue.";
        FindAgain();
    }

    private void WithSongs(LibraryGroup group, Action<IReadOnlyList<Track>> then) => RunAsync(async () =>
    {
        var result = group.Kind is GroupKind.Playlist or GroupKind.Smart
            ? await _service.PlaylistTracksAsync(group) : await _service.GroupTracksAsync(group);
        if (result.Tracks.Count > 0)
            then(result.Tracks);
    });

    private void PlayGroup(LibraryGroup group)
    {
        CloseFind(restore: true);
        WithSongs(group, songs => RunAsync(() => _playback.PlayFromAsync(songs.ToList(), 0)));
    }

    private FindRow AlbumRow(FindEntry entry)
    {
        var g = (LibraryGroup)entry.Target;
        void Open() => RunAsync(async () =>
        {
            LeaveForFind();
            if (!await ShowAlbum(g.Artist ?? "", g.Name))
                GoTo(Section.Albums, g); // the server does not answer: the page still shows what is known
            FocusListSoon();
        });
        void Queue() => WithSongs(g, songs => Queued(g.Name, songs));
        void OnMachine(AnalogLook look)
        {
            CloseFind(restore: true);
            WithSongs(g, songs => RunAsync(() => PlayDiscAsync(songs, look)));
        }
        if (_findMissing.Contains(g)) // nothing to play or queue
            return new FindRow(entry.Name, entry.Detail) { Cover = g.Cover, HasArt = true, Run = Open, Menu = () => [("Open album", Open)] };
        return new FindRow(entry.Name, entry.Detail)
        {
            Cover = g.Cover, HasArt = true, Run = Open, Queue = Queue,
            Menu = () =>
            [
                ("Open album", Open), ("Play", () => PlayGroup(g)), ("Add to queue", Queue),
                ("Play as a record", () => OnMachine(AnalogLook.Vinyl)), ("Play as a CD", () => OnMachine(AnalogLook.Cd)),
                ("Play as a tape", () => OnMachine(AnalogLook.Cassette)),
            ],
        };
    }

    private FindRow ArtistRow(FindEntry entry)
    {
        var g = (LibraryGroup)entry.Target;
        void Open()
        {
            LeaveForFind();
            ShowArtist(g.Name);
            Dispatcher.BeginInvoke(() => _artistPage?.BackButton.Focus(), DispatcherPriority.ContextIdle);
        }
        return new FindRow(entry.Name, entry.Detail)
        {
            Run = Open,
            Menu = () => [("Artist page", Open), ("Show songs", () => { LeaveForFind(); ShowArtistSongs(g); FocusListSoon(); })],
        };
    }

    private FindRow PlaylistRow(FindEntry entry)
    {
        var g = (LibraryGroup)entry.Target;
        void Open()
        {
            LeaveForFind();
            GoTo(Section.Playlists, g);
            FocusListSoon();
        }
        void Queue() => WithSongs(g, songs => Queued(g.Name, songs));
        return new FindRow(entry.Name, entry.Detail)
        {
            Run = Open, Queue = Queue,
            Menu = () => [("Open playlist", Open), ("Play", () => PlayGroup(g)), ("Add to queue", Queue)],
        };
    }

    private void FocusListSoon() => Dispatcher.BeginInvoke(() => TrackList.Focus(), DispatcherPriority.ContextIdle);

    private void ShowAllSongs(string query)
    {
        LeaveForFind();
        HidePage();
        CloseArtistPage();
        var same = SearchBox.Text == query;
        SearchBox.Text = query;
        SearchTab.IsChecked = true;
        if (same)
            ShowView();
        FocusListSoon();
    }

    /// <summary>The only thing here that asks the music services, and only when picked.</summary>
    private void GetFound(string query, bool album)
    {
        LeaveForFind();
        if (AddOns.GetMusic is { } music && !(album ? music.FindAlbum(query, "") : music.FindSong("", query)))
        {
            OpenFind(query);
            _findNotice = "Get music is busy. Try again when it finishes.";
            FindAgain();
        }
    }

    // ---- settings and pages ----

    // every setting by its name on the page; the words after it also find it
    private static readonly (string Name, string Topic, string Words)[] FindableSettings =
    [
        ("Sleep timer", "Playback", "stop after minutes bed"), ("Crossfade", "Playback", "fade between songs gapless"),
        ("Play the copy on this PC", "Playback", "local first server"), ("Keep playing", "Playback", "similar songs queue runs out autoplay radio"),
        ("Playback speed", "Playback", "faster slower tempo"), ("Analog mode", "Playback", "turntable vinyl cd cassette tape deck machine record player"),
        ("Go full screen after", "Playback", "standby screensaver idle f11"), ("Show in full screen", "Playback", "clock standby lines"),
        ("Equalizer", "Sound", "eq bass treble bands preset headphones speakers"), ("Even volume", "Sound", "replaygain loudness normalize"),
        ("Lyrics look", "Lyrics", "text size font words motion karaoke"), ("Find lyrics online", "Lyrics", "lrclib download lyrics whole library"),
        ("Customize", "Customize", "colors colour theme accent turntable record sidebar library tabs appearance"),
        ("Reduced effects", "Graphics", "performance slow visualizer glow animation"), ("App icon", "Graphics", "logo taskbar shortcut color"),
        ("Discus Downloader folder", "Get music", "download engine"), ("Look liner notes up online", "Online lookups", "album credits back cover story musicbrainz wikipedia"), ("Look artists up online", "Online lookups", "artist pages bio musicbrainz wikipedia"),
        ("Pair a phone", "Phone", "send music flick wifi qr connect android iphone"),
        ("Back up now", "Backup", "save playlists likes settings export file"), ("Restore a backup", "Backup", "import undo new pc phone move"),
        ("Updates", "Updates", "version update go back previous build"),
        ("Music server", "Server and offline", "sign in out login password navidrome subsonic connect"),
        ("Offline songs", "Server and offline", "storage limit keep download remove"),
        ("Scrobbling", "Server and offline", "last fm plays history"), ("Shared with your phone", "Server and offline", "shared folder sync syncthing history"),
    ];

    private List<FindEntry>? _findSettings;

    private List<FindEntry> FindSettings() => _findSettings ??= FindableSettings.Where(s => s.Topic != "Get music" || AddOns.GetMusic is not null).Select(s =>
    {
        var detail = $"Settings, {s.Topic}";
        var row = new FindRow(s.Name, detail)
        {
            Run = () =>
            {
                LeaveForFind();
                SettingsButton_Click(this, new RoutedEventArgs());
                _settings?.ShowTopic(s.Topic);
            },
        };
        return new FindEntry(s.Name, detail, row, s.Words);
    }).ToList();

    /// <summary>Everything in the sidebar and the Library tabs, read from them, so a page added there is found too.</summary>
    private List<FindEntry> FindPages()
    {
        var places = new List<ButtonBase>();
        void Walk(DependencyObject d)
        {
            foreach (var child in LogicalTreeHelper.GetChildren(d).OfType<DependencyObject>())
            {
                if (child == OpenPages || child == SyncStrip)
                    continue;
                if (child is ButtonBase b && !NavGroups.Any(g => g.Header == b))
                    places.Add(b);
                else
                    Walk(child);
            }
        }
        Walk(SideBar);
        places.AddRange(Tabs.Children.OfType<RadioButton>().Where(t => t != SearchTab));

        return places.Where(b => b.Content is string && (b != GetMusicButton || AddOns.GetMusic is not null)).OrderBy(b => b == SettingsButton).Select(button =>
        {
            var name = ((string)button.Content).Replace("▾", "").Replace("...", "").Trim();
            var group = NavGroups.FirstOrDefault(g => g.Items.Children.Contains(button));
            var detail = group.Name ?? (button.Parent == Tabs ? "Library" : "Page");
            var row = new FindRow(name, detail)
            {
                Run = () =>
                {
                    LeaveForFind();
                    if (button is RadioButton radio)
                    {
                        HidePage();
                        CloseArtistPage();
                        radio.IsChecked = true;
                        Dispatcher.BeginInvoke(() => radio.Focus(), DispatcherPriority.ContextIdle);
                        return;
                    }
                    // a menu opens under its button, so its folded group is opened first
                    if ((button == MixesButton || button == TransitionsButton) && group.Items is { Visibility: not Visibility.Visible })
                    {
                        NavGroup_Click(group.Header, new RoutedEventArgs());
                        UpdateLayout();
                    }
                    button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                },
            };
            return new FindEntry(name, detail, row, button.ToolTip as string ?? "");
        }).ToList();
    }
}
