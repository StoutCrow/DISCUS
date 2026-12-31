using System.ComponentModel;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using DiscusDesktop.Core;
using DiscusDesktop.Core.Metadata;
using Track = DiscusDesktop.Core.Track;

namespace DiscusDesktop.App;

/// <summary>One lyric line as the list shows it.</summary>
internal sealed class LyricRow(LyricLine line) : INotifyPropertyChanged
{
    private bool _current;

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Text { get; } = line.IsBreak ? "\u00A0" : line.Text; // a break is as tall as a line
    public TimeSpan? Time { get; } = line.Time;

    public bool IsCurrent
    {
        get => _current;
        set
        {
            if (_current == value)
                return;
            _current = value;
            PropertyChanged?.Invoke(this, new(nameof(IsCurrent)));
        }
    }
}

/// <summary>Animates a ScrollViewer's vertical offset (used to glide the lyrics to the current line).</summary>
internal static class SmoothScroll
{
    public static readonly DependencyProperty OffsetProperty = DependencyProperty.RegisterAttached(
        "Offset", typeof(double), typeof(SmoothScroll),
        new PropertyMetadata(0.0, (d, e) => ((ScrollViewer)d).ScrollToVerticalOffset((double)e.NewValue)));

    public static void To(ScrollViewer viewer, double target, bool animate)
    {
        target = Math.Max(0, target);
        if (!animate || Math.Abs(target - viewer.VerticalOffset) < 1)
        {
            viewer.BeginAnimation(OffsetProperty, null);
            viewer.ScrollToVerticalOffset(target);
            return;
        }
        viewer.BeginAnimation(OffsetProperty, new DoubleAnimation(viewer.VerticalOffset, target, TimeSpan.FromMilliseconds(280))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        });
    }
}

// Lyrics, playlists, scrobbling, sleep timer, offline songs, radio and the More menu.
public partial class MainWindow
{
    private Scrobbler _scrobbler = null!;
    private ScrobbleTracker? _tracker;
    private DateTime? _lastCount;
    private OfflineCache _offline = null!;
    private CancellationTokenSource? _offlineCts;
    private readonly SleepTimer _sleep = new();
    private readonly DispatcherTimer _sleepTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private int _sleepMinutes;
    private readonly DispatcherTimer _lyricsTimer = new();
    private Lyrics? _lyrics, _lyricsFound; // what is shown (Complex adds the intro dots) and what was found
    private const double LyricsAnchor = 0.3; // where the line being sung is held in Complex mode, as on the phone
    private List<LyricRow> _lyricRows = [];
    private int _lyricIndex = -1;
    private Track? _lyricsFor;
    private int _lyricsToken;
    private SettingsWindow? _settings;
    private Popup? _menu;

    private void InitFeatures()
    {
        AddOns.Load(this);
        _ = Posters;
        CoverCache.UseDiskCache(Path.Combine(App.SettingsDir, "covers"));
        _offline = new OfflineCache(Path.Combine(App.SettingsDir, "offline"));
        _service.Offline = _offline;
        _playback.ResolveUri = t => (App.Settings.VersionChoices.GetValueOrDefault(t.Id) ? LocalFileFor(t) : null) // picked by hand: beats the offline copy
            ?? _offline.Resolve(t) ?? LocalFileFor(t) ?? (t.PlaybackUri.Length > 0 ? t.PlaybackUri : StreamUrlFor(t));
        _playback.OtherCopy = _service.OtherAddress;
        _service.CopiesPath = Path.Combine(App.SettingsDir, "song-copies.json");
        _service.IsSplit = (server, file) => App.Settings.SplitSongs.Contains(LibraryService.SplitKey(server, file));
        _service.CopiesFound += () => Dispatcher.BeginInvoke(OnCopiesFound);
        _scrobbler = new Scrobbler(new ScrobbleQueue(Path.Combine(App.SettingsDir, "scrobbles.json"))) { Server = App.Settings.ServerUrl };
        _history = new PlayHistory(Path.Combine(App.SettingsDir, "plays.jsonl")) { OneSong = _service.OneSong };
        ShareHistory();
        InitSmart();
        InitLoudness(); // before the audio settings, which turn it on
        _sleepTimer.Tick += (_, _) => TickSleep();
        _lyricsTimer.Tick += (_, _) => UpdateLyricHighlight();
        TrackList.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(TrackRow_Click));
        LyricSettingsPage.LyricsChanged += DressLyrics;
        SetUpLyricsRun();
        TrackList.PreviewKeyDown += (_, e) =>
        {
            if (PlaylistKey(e))
                e.Handled = true;
            else if (e.Key == Key.Apps || (e.Key == Key.F10 && Keyboard.Modifiers == ModifierKeys.Shift))
            {
                e.Handled = true;
                ShowTrackListMenu(TrackList.ItemContainerGenerator.ContainerFromIndex(TrackList.SelectedIndex) as FrameworkElement ?? TrackList);
            }
        };
        TrackList.PreviewMouseRightButtonUp += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject d && ItemsControl.ContainerFromElement(TrackList, d) is ListBoxItem item)
            {
                PickRow(TrackList, item);
                e.Handled = true;
                ShowTrackListMenu(item);
            }
        };
        ApplyAudioSettings();
        InitTransitions(); // before the queue comes back
        InitQueue();
        InitSongMenu();
    }

    /// <summary>With DISCUS_TIMING_FILE set, appends "name milliseconds-since-process-start" (start-up measurements).</summary>
    private static void LogTiming(string what)
    {
        if (Environment.GetEnvironmentVariable("DISCUS_TIMING_FILE") is not { Length: > 0 } file)
            return;
        try
        {
            File.AppendAllText(file, $"{what} {App.SinceStart.TotalMilliseconds:0}\n");
        }
        catch (IOException)
        {
        }
    }

    /// <summary>Shows the last scan of the music folder at once, then reads the folder again in the background.</summary>
    private async Task ShowCachedLibraryAsync()
    {
        if (App.Settings.MusicFolder is not { Length: > 0 } folder)
            return;
        if (App.Settings.ServerUrl is { } known)
            await Task.Run(() => _service.LoadCopies(LibraryOf(known, App.Settings.Username)));
        var cached = await Task.Run(() => LocalLibraryCache.Load(App.LocalCachePath));
        if (cached.Count > 0 && !_service.HasLocal)
        {
            _localSignature = LocalLibraryCache.Signature(cached);
            _service.SetLocal(cached);
            LocalStatus.Text = $"{cached.Count} local {(cached.Count == 1 ? "song" : "songs")}";
            ShowView();
        }
        LogTiming("cached-library");
        _ = ScanAsync(folder);
    }

    private void StopFeatures()
    {
        _sleepTimer.Stop();
        _lyricsTimer.Stop();
        _lyricsRunStop?.Cancel();
        _loudnessStop?.Cancel();
        _offlineCts?.Cancel();
    }

    /// <summary>Pushes the saved audio settings to the playback parts; runs at start and after every change in the Settings window.</summary>
    internal void ApplyAudioSettings()
    {
        var s = App.Settings;
        _playback.CrossfadeSeconds = s.CrossfadeSeconds;
        ApplyEvenVolume();
        _player.SetEqualizer(s.EqEnabled, s.EqGains);
        RememberSpeaker();
        _scrobbler.Enabled = s.Scrobble;
        _offline.LimitBytes = s.OfflineLimitMb * 1024 * 1024;
    }

    /// <summary>Reads the music folder again, so a song that was just downloaded shows up.</summary>
    internal Task RescanLocalAsync(bool redraw = true) =>
        App.Settings.MusicFolder is { Length: > 0 } folder ? ScanAsync(folder, redraw) : Task.CompletedTask;

    private SongInfoWindow? _songInfo;
    private AlbumInfoWindow? _albumInfo;
    private LyricsPassWindow? _lyricsPass;
    private CleanupWindow? _cleanup;

    private void ShowCleanup()
    {
        if (_cleanup is not null)
        {
            ShowPage(_cleanup);
            return;
        }
        if (App.Settings.MusicFolder is not { Length: > 0 } folder || !System.IO.Directory.Exists(folder))
        {
            SayInList("The music folder is not there, so there is nothing to clean up.");
            return;
        }
        _cleanup = new CleanupWindow(this, folder);
        _cleanup.Closed += (_, _) => _cleanup = null;
        ShowPage(_cleanup);
    }

    internal Window? ShowAlbumInfo(Track track)
    {
        if (_service.LocalCopy(track) is not { } local)
        {
            SayInList($"{track.Title} is not in your music folder on this PC, so its album can't be edited here.");
            return null;
        }
        _albumInfo?.Close();
        _albumInfo = new AlbumInfoWindow(this, LibraryInfo.AlbumOf(_service.LocalTracks, local));
        _albumInfo.Closed += (s, _) => { if (_albumInfo == s) _albumInfo = null; };
        ShowPage(_albumInfo);
        return _albumInfo;
    }

    private void ShowLyricsPass()
    {
        if (_lyricsPass is not null)
        {
            ShowPage(_lyricsPass);
            return;
        }
        _lyricsPass = new LyricsPassWindow(this, _service.LocalTracks);
        _lyricsPass.Closed += (_, _) => _lyricsPass = null;
        ShowPage(_lyricsPass);
    }

    internal Window? ShowSongInfo(Track track)
    {
        if (_service.LocalCopy(track) is not { } local)
        {
            SayInList($"{track.Title} is not in your music folder on this PC, so its file can't be edited here.");
            return null;
        }
        _songInfo?.Close();
        _songInfo = new SongInfoWindow(this, local);
        _songInfo.Closed += (s, _) => { if (_songInfo == s) _songInfo = null; };
        ShowPage(_songInfo);
        return _songInfo;
    }

    /// <summary>A song's file or lyrics changed: drop what was read from them before.</summary>
    internal async Task SongChangedAsync(Track track, bool namesChanged = false)
    {
        CoverCache.Forget(track);
        _metadata?.FileChanged(track.PlaybackUri);
        if (namesChanged)
        {
            _localSignature = 0; // same files with new tags: make the scan replace the list
            await RescanLocalAsync();
        }
        TrackList.Items.Refresh(); // the rows load their covers again
        QueueList.Items.Refresh();
        _lyricsFor = null;
        if (LyricsTab.IsChecked == true)
            EnsureLyrics(_playback.Current);
        await LoadCoverAsync(_playback.Current);
    }

    /// <summary>Lyric files were added or removed: the lyrics panel reads again.</summary>
    internal Task LyricsAddedAsync()
    {
        _lyricsFor = null;
        if (LyricsTab.IsChecked == true)
            EnsureLyrics(_playback.Current);
        return Task.CompletedTask;
    }

    private void MixesButton_Click(object sender, RoutedEventArgs e) => ShowMixes(MixesButton);

    private void StudioButton_Click(object sender, RoutedEventArgs e) => ShowStudio();

    private void TransitionsButton_Click(object sender, RoutedEventArgs e)
    {
        if (_transitions.Items.Count > 0)
            ShowTransitions(TransitionsButton);
        else
            ShowMenu(TransitionsButton, [("No transitions yet. Right-click a queued song to make one.", () => { })]);
    }

    private void CollectionButton_Click(object sender, RoutedEventArgs e) => ShowShelf(""); // music, whichever shelf was last on show

    private void StatsButton_Click(object sender, RoutedEventArgs e) => ShowPage(_pages.Find(p => p.Source is StatsWindow)?.Source ?? new StatsWindow(this, _history));

    private void LyricsPassButton_Click(object sender, RoutedEventArgs e) => ShowLyricsPass();

    private void CleanupButton_Click(object sender, RoutedEventArgs e) => ShowCleanup();

    /// <summary>The server's sign-in lives in Settings.</summary>
    private void ServerButton_Click(object sender, RoutedEventArgs e)
    {
        SettingsButton_Click(sender, e);
        _settings?.ShowTopic("Server and offline");
    }

    private void SettingsButton_Click(object sender, RoutedEventArgs e)
    {
        if (_settings is not null)
        {
            ShowPage(_settings);
            return;
        }
        _settings = new SettingsWindow(this);
        _settings.Closed += (_, _) => _settings = null;
        ShowPage(_settings);
    }

    private void OnConnected(DiscusDesktop.Core.Subsonic.SubsonicClient client)
    {
        _scrobbler.Client = client;
        _scrobbler.Server = App.Settings.ServerUrl;
        _ = _scrobbler.FlushAsync();
        _ = SyncOfflineAsync();
        StartHandoff(client);
        if (_playback.State == PlaybackState.Stopped && _playback.Current is { Source: TrackSource.Server })
        {
            _coverFor = null; // a restored song had no server to fetch its cover from
            OnPlaybackChanged();
        }
    }

    private void OnSignedOut()
    {
        _streamUrls.Clear();
        StopHandoff();
        _service.ForgetServer();
        _scrobbler.Client = null;
        _offlineCts?.Cancel();
    }

    // ---- toolbar ----

    private void UpdateToolbar()
    {
        if (!_ready)
            return;
        ShuffleButton.IsEnabled = HasAnySource;
    }

    // ---- scrobbling ----

    private void OnTrackChanged(Track? current, PlaybackState state)
    {
        if (_sleep.EndOfTrack && !_playback.StopAfterCurrent)
            CancelSleep(); // the song ended and playback stopped by itself

        if (state != PlaybackState.Playing || current is null || _tracker is null || !PlaybackController.Same(_tracker.Track, current))
            SavePlayed(); // paused, stopped or moving on: the history gets the time played so far
        if (current is null || state == PlaybackState.Stopped)
        {
            _tracker = null;
            _lastCount = null;
        }
        else if (state == PlaybackState.Playing)
        {
            if (_tracker is null || !PlaybackController.Same(_tracker.Track, current))
            {
                _tracker = new ScrobbleTracker(current, DateTimeOffset.UtcNow);
                _ = _scrobbler.NowPlayingAsync(current);
                _ = _scrobbler.FlushAsync();
            }
            _lastCount ??= DateTime.UtcNow;
        }
        else
            _lastCount = null;

        if (LyricsTab.IsChecked == true)
            EnsureLyrics(current);
        else if (_lyricsFor is not null && (current is null || !PlaybackController.Same(_lyricsFor, current)))
            _lyricsFor = null; // stale: load when the tab opens
        UpdateLyricTimer();
    }

    /// <summary>Adds the time played since the last call to the current play, and submits it once it counts.</summary>
    private void CountPlayed()
    {
        if (_tracker is not { } tr || _lastCount is not { } last || _playback.State != PlaybackState.Playing)
            return;
        var now = DateTime.UtcNow;
        _lastCount = now;
        if (_player.Loop is not null)
            return; // the same few lines over and over are not the song played again
        // time of the song heard, not of the clock: at 2x half a song takes a quarter of its length
        if (tr.AddPlayed(TimeSpan.FromTicks(Math.Min((now - last).Ticks, TimeSpan.FromSeconds(3).Ticks)) * _player.Speed))
        {
            tr.HistoryStart = _history.Add(tr.Track, App.Settings.ServerUrl, tr.StartedAt, tr.Played);
            ReloadHome();
            _ = _scrobbler.SubmitAsync(tr.Track, tr.StartedAt);
        }
    }

    private void SavePlayed()
    {
        if (_tracker is { HistoryStart: { } start } tr)
            _history.Update(start, tr.Played);
    }

    private MadeFile? _made;

    /// <summary>Starts or stops sharing with the phone, after the folder setting changed.</summary>
    internal void ShareHistory()
    {
        var folder = string.IsNullOrWhiteSpace(App.Settings.HistoryFolder) ? null : App.Settings.HistoryFolder;
        var device = Path.Combine(App.SettingsDir, "device-id.txt");
        _history.Share(folder is null ? null : new HistoryFiles(folder, device));
        _made = folder is null ? null : new MadeFile(folder, device);
        _discs = null; // read again from the new folder
        _titles = null;
        _diary = null;
        _notes = null;
        _belongings = null;
        _watch = null;
        _steam?.Share(false); // not left behind in a folder that is no longer used
        _steam = new SteamList(App.SettingsDir, folder, App.Settings.ShareSteamGames); // also deletes a phone list it could not delete before
        _truck = new TruckList(App.SettingsDir, folder); // publishes what was picked or restored since
        _months?.Unshare(); // like the Steam list
        _months = null;
        CountShelfWhenIdle();
        DiscsChanged();
        ShareLyrics(folder);
        ShareMade();
    }

    /// <summary>Gives the phone the transitions, smart playlists and mixtapes as they are now. A list that could not be read here must
    /// not empty the one the phone has.</summary>
    private void ShareMade()
    {
        if (_transitions is { Readable: true } && _service.Smart is { Readable: true } smart && Tapes is { Readable: true } && _service.Own is { Readable: true } own)
            _made?.Write(_transitions.Items, smart.All, Tapes.All, Tapes.Pictures, own.All);
    }

    internal string ScrobbleStatusText() =>
        !App.Settings.Scrobble ? "Off." : _scrobbler.Pending > 0 ? $"{_scrobbler.Pending} plays waiting to be sent." : "";

    // ---- lyrics ----

    private void PanelTab_Checked(object sender, RoutedEventArgs e)
    {
        if (!_ready)
            return;
        ApplyRightPanel();
        if (LyricsTab.IsChecked == true)
            EnsureLyrics(_playback.Current);
        UpdateLyricTimer();
    }

    /// <summary>Queue or lyrics in the right-hand panel; the big cover (Complex) gives way to the lyrics.</summary>
    private void ApplyRightPanel()
    {
        ApplyNowPane();
        if (_machineOpen)
        {
            UpdateLyricTimer(); // the lyrics are on its display
            return;
        }
        if (_full)
        {
            _fullLyrics |= LyricsTab.IsChecked == true; // Ctrl+L while the lyrics are hidden shows them
            ApplyFullLayout(); // the full player lays these out itself
            return;
        }
        var lyrics = LyricsTab.IsChecked == true;
        QueueView.Visibility = ClearQueueButton.Visibility = lyrics ? Visibility.Collapsed : Visibility.Visible;
        LyricsView.Visibility = lyrics ? Visibility.Visible : Visibility.Collapsed;
        NowCard.Visibility = !lyrics && FindResource("NowCoverVisibility") is Visibility.Visible ? Visibility.Visible : Visibility.Collapsed;
        FitCover(); // the window may have been resized while the card was hidden
        UpdateLyricTimer();
    }

    /// <summary>The big cover gives way on a short window, so the queue under it keeps about four rows; a tall one gets the full size.
    /// The machine of Analog mode is the thing to look at: it takes the panel's width and leaves the queue two rows.</summary>
    private void FitCover()
    {
        const double smallest = 72;
        if (_full || NowCard.Visibility != Visibility.Visible || CoverHost.ActualHeight <= 0 || NowCard.ActualWidth <= 0)
            return;
        var machine = Look != AnalogLook.Cover;
        var others = NowCard.ActualHeight - CoverHost.ActualHeight + NowCard.Margin.Top + NowCard.Margin.Bottom
            + PanelTabs.ActualHeight + PanelTabs.Margin.Bottom;
        var room = RightPanel.ActualHeight - others - (machine ? 100 : 156);
        var shape = machine ? AnalogMachine.Small.Width / AnalogMachine.Small.Height : 1;
        var widest = machine ? NowCard.ActualWidth : Math.Min(NowCard.ActualWidth, (double)FindResource("CoverSize"));
        var height = Math.Clamp(room, smallest, widest / shape);
        var width = height * shape;
        if (!(Math.Abs(CoverHost.Width - width) <= 0.5 && Math.Abs(CoverHost.Height - height) <= 0.5))
            (CoverHost.Width, CoverHost.Height) = (width, height);
    }

    /// <summary>The Lyrics page in Settings, for Simple mode; in Complex the stage does it on every frame.</summary>
    private void DressLyrics()
    {
        if (!ThemeManager.Profile.Effects)
        {
            HushSimpleLine(); // cut again at the new size
            LyricDress.Apply(LyricsList, LyricSettingsPage.LookIn(LyricsView));
            ScrollToLyric(_lyricIndex, false);
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, ShadeSimpleLines);
        }
        UpdateLyricHighlight();
    }

    private void EnsureLyrics(Track? track)
    {
        if (track is null)
        {
            _lyricsFor = null;
            SetLyrics(null, "Play a song to see its lyrics.");
            return;
        }
        if (_lyricsFor is not null && PlaybackController.Same(_lyricsFor, track))
            return;
        _lyricsFor = track;
        _ = LoadLyricsAsync(track);
    }

    private async Task LoadLyricsAsync(Track track)
    {
        var token = ++_lyricsToken;
        SetLyrics(null, "Loading lyrics...");
        if (Hand.Load(track) is { } mine) // timed by hand: nothing found or guessed replaces it
        {
            SetLyrics(mine, "");
            if (App.Settings.OnlineLyrics)
                await LookAheadAsync(token);
            return;
        }
        Lyrics? lyrics = null;
        try
        {
            lyrics = await _service.LyricsAsync(track);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            // none found
        }
        if (token != _lyricsToken)
            return;
        SetLyrics(lyrics, "No lyrics for this song");
        if (!App.Settings.OnlineLyrics)
            return;
        if (lyrics is not { HasWords: true })
            await FindOnlineLyricsAsync(track, lyrics, token);
        await LookAheadAsync(token);
    }

    private void SetLyrics(Lyrics? lyrics, string emptyText)
    {
        _lyricsFound = lyrics;
        _lyrics = lyrics = lyrics?.WithBreaks();
        HushSimpleLine();
        PadLyrics();
        _lyricRows = lyrics?.Lines.Select(l => new LyricRow(l)).ToList() ?? [];
        _lyricIndex = -1;
        LyricsList.ItemsSource = _lyricRows;
        LyricsEmpty.Text = lyrics is null ? emptyText : "";
        LyricsCredit.Text = lyrics?.Credit is { } from ? $"Lyrics: {from}" : "";
        UpdateLyricTimer();
        UpdateLyricHighlight();
        _stage?.LyricsChanged();
    }

    /// <summary>Runs only while the lyrics are on screen, synced and playing.</summary>
    private void UpdateLyricTimer()
    {
        var run = LyricsTab.IsChecked == true && _lyrics is { Synced: true } && _playback.State == PlaybackState.Playing;
        _lyricsTimer.Interval = !IsActive ? TimeSpan.FromSeconds(1) : ThemeManager.Profile.LyricsInterval;
        if (run)
            _lyricsTimer.Start();
        else
            _lyricsTimer.Stop();
    }

    private void UpdateLyricHighlight()
    {
        if (_lyrics is not { Synced: true } lyrics)
            return;
        var index = _playback.State == PlaybackState.Stopped ? -1 : LyricLookup.IndexAt(lyrics.Lines, _playback.Position - TimeSpan.FromMilliseconds(App.Settings.Lyrics.OffsetMs));
        if (index == _lyricIndex)
        {
            SingSimpleLine(lyrics, index);
            return;
        }
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, ShadeSimpleLines); // a line that did not need scrolling to
        if (_lyricIndex >= 0 && _lyricIndex < _lyricRows.Count)
            _lyricRows[_lyricIndex].IsCurrent = false;
        _lyricIndex = index;
        if (index >= 0)
            _lyricRows[index].IsCurrent = true;
        ScrollToLyric(index);
        SingSimpleLine(lyrics, index);
    }

    private void ScrollToLyric(int index, bool animate = true)
    {
        if (ThemeManager.Profile.Effects)
            return; // the Complex lyric stage steers the scroll every frame
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (FindScrollViewer(LyricsList) is not { } viewer)
                return;
            LyricsList.UpdateLayout(); // the current line is heavier now: measure with that
            if (index < 0)
            {
                SmoothScroll.To(viewer, 0, false);
                return;
            }
            if (LyricsList.ItemContainerGenerator.ContainerFromIndex(index) is not FrameworkElement item)
                return;
            var top = item.TransformToAncestor(viewer).Transform(new Point(0, 0)).Y;
            var target = viewer.VerticalOffset + top + item.ActualHeight / 2 - viewer.ViewportHeight / 2;
            SmoothScroll.To(viewer, target, animate && App.Settings.Lyrics.Motion != LyricMotionLevel.Off && ThemeManager.Profile.Animations && IsActive && SystemParameters.ClientAreaAnimation);
        });
    }

    private static ScrollViewer? FindScrollViewer(DependencyObject d)
    {
        if (d is ScrollViewer sv)
            return sv;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
            if (FindScrollViewer(VisualTreeHelper.GetChild(d, i)) is { } found)
                return found;
        return null;
    }

    private void LyricsList_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        PadLyrics();
        _stage?.LyricsLayoutChanged();
        ScrollToLyric(_lyricIndex, false); // the padding moved the lines: put the current one back in the middle
    }

    /// <summary>Room for the first and last line to reach where the current one is held, and the phone's 48 px fade at both edges.</summary>
    private void PadLyrics()
    {
        var height = LyricsList.ActualHeight;
        if (height <= 0)
            return;
        var pad = Math.Max(0, height / 2 - 24); // Simple holds it in the middle
        LyricsList.Padding = ThemeManager.Profile.Effects ? new Thickness(4, height * LyricsAnchor, 4, height * (1 - LyricsAnchor))
            : new Thickness(4, pad, 4, pad);
        var fade = Math.Min(48 / height, 0.25);
        var edges = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        foreach (var (at, alpha) in new (double, byte)[] { (0, 0), (fade, 255), (1 - fade, 255), (1, 0) })
            edges.GradientStops.Add(new GradientStop(Color.FromArgb(alpha, 0, 0, 0), at));
        edges.Freeze();
        LyricsList.OpacityMask = edges;
    }

    private void SeekToLyric(LyricRow row)
    {
        if (row.Time is { } t && _playback.State != PlaybackState.Stopped)
        {
            _playback.Seek(t);
            _stage?.LyricsFollow();
            _lyricIndex = -2; // force the highlight to follow
            UpdateProgress();
            UpdateLyricHighlight();
        }
    }

    private void LyricsList_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject d && ItemsControl.ContainerFromElement(LyricsList, d) is ListBoxItem { DataContext: LyricRow row })
            SeekToLyric(row);
    }

    private void LyricsList_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && LyricsList.SelectedItem is LyricRow row)
        {
            e.Handled = true;
            SeekToLyric(row);
        }
    }

    // ---- sleep timer ----

    internal bool SleepActive => _sleep.Active;
    internal bool SleepEndOfSong => _sleep.EndOfTrack;

    /// <summary>0 off, -1 end of the current song, else the minutes chosen.</summary>
    internal int SleepChoice => !_sleep.Active ? 0 : _sleep.EndOfTrack ? -1 : _sleepMinutes;

    internal void StartSleep(int minutes)
    {
        _sleepMinutes = minutes;
        _sleep.Start(TimeSpan.FromMinutes(minutes), DateTime.UtcNow);
        _playback.StopAfterCurrent = false;
        _sleepTimer.Start();
        TickSleep();
    }

    internal void StartSleepEndOfSong()
    {
        _sleep.StartEndOfTrack();
        _playback.StopAfterCurrent = true;
        _sleepTimer.Start();
        TickSleep();
    }

    internal void CancelSleep()
    {
        _sleep.Cancel();
        if (_playback.StopAfterCurrent)
            _playback.StopAfterCurrent = false;
        _sleepTimer.Stop();
        _player.FadeLevel = 1f;
        if (_air is not null)
            _air.Volume = VolumeSlider.Value;
        SleepText.Visibility = Visibility.Collapsed;
    }

    internal string SleepStatusText()
    {
        if (!_sleep.Active)
            return "Off. Playback continues until you stop it.";
        var state = _sleep.Evaluate(DateTime.UtcNow, (_playback.Duration - _playback.Position) / _player.Speed);
        return _sleep.EndOfTrack ? "Stops at the end of this song." : $"Stops in {SleepTimer.Countdown(state.Remaining)}.";
    }

    private void TickSleep()
    {
        if (!_sleep.Active)
        {
            _sleepTimer.Stop();
            return;
        }
        var state = _sleep.Evaluate(DateTime.UtcNow, (_playback.Duration - _playback.Position) / _player.Speed);
        if (state.Done)
        {
            AirHold();
            _playback.Stop();
            CancelSleep();
            return;
        }
        _player.FadeLevel = (float)state.FadeLevel;
        if (_air is not null && AirActive && !_sleep.EndOfTrack)
            _air.Volume = VolumeSlider.Value * state.FadeLevel;
        SleepText.Text = _sleep.EndOfTrack ? "Stops after this song" : $"Sleep in {SleepTimer.Countdown(state.Remaining)}";
        SleepText.Visibility = Visibility.Visible;
    }

    // ---- offline songs ----

    internal string OfflineSummaryText()
    {
        var mb = _offline.TotalBytes / 1024.0 / 1024.0;
        return $"{_offline.Count} songs kept, {mb:0.#} MB of {App.Settings.OfflineLimitMb} MB used. Kept songs play when the server cannot be reached.";
    }

    internal void ClearOfflineSongs()
    {
        _offlineCts?.Cancel();
        _offline.Clear();
        foreach (var t in _shown.Concat(_playback.Queue))
            t.IsOffline = false;
        ShowView();
    }

    private static string KindOf(LibraryGroup g) => g.Kind == GroupKind.Album ? "album" : "playlist";

    private OfflineMark MarkOf(LibraryGroup g) => new(KindOf(g), g.ServerId!, g.Name);

    private async Task ToggleOfflineAsync(LibraryGroup g)
    {
        var mark = MarkOf(g);
        if (_offline.IsMarked(mark.Kind, mark.Id))
        {
            _offline.SetMark(mark, false);
            _offline.Release(OfflineCache.OwnerOf(mark));
            foreach (var t in _shown.Concat(_playback.Queue))
                t.IsOffline = _offline.Has(t.Id);
            SayInList($"Removed the offline copy of {g.Name}.");
            return;
        }
        _offline.SetMark(mark, true);
        await KeepAsync(mark);
    }

    private async Task SyncOfflineAsync()
    {
        foreach (var mark in _offline.Marks.ToList())
            await KeepAsync(mark, quiet: true);
    }

    /// <summary>Downloads the songs of a marked album or playlist that are not kept yet.</summary>
    private async Task KeepAsync(OfflineMark mark, bool quiet = false)
    {
        if (_client is not { } client)
        {
            if (!quiet)
                SayInList("Connect to the server to keep songs offline.");
            return;
        }
        _offlineCts?.Cancel();
        var cts = _offlineCts = new CancellationTokenSource();
        _keeping++;
        SyncJob? job = null; // only when there is something to copy
        try
        {
            var tracks = mark.Kind == "album" ? await client.GetAlbumTracksAsync(mark.Id, cts.Token) : await client.GetPlaylistTracksAsync(mark.Id, cts.Token);
            var done = 0;
            var missing = tracks.Count(t => !_offline.Has(t.Id));
            var copied = 0;
            if (missing > 0)
                job = Syncs.Start("offline", $"Copying {mark.Name} for offline: 0 of {missing}");
            foreach (var t in tracks)
            {
                var result = await _offline.DownloadAsync(t, client.BuildDownloadUrl(t.Id), _http, OfflineCache.OwnerOf(mark), cts.Token);
                done++;
                if (result == DownloadResult.Done)
                    job?.Report($"Copying {mark.Name} for offline: {++copied} of {missing}", copied, missing);
                if (result == DownloadResult.LimitReached)
                {
                    job?.Fail($"{mark.Name}: the offline storage limit is reached. Raise it in Settings.");
                    SayInList("The offline storage limit is reached. Raise it in Settings.");
                    return;
                }
                if (!quiet)
                    SayInList($"Keeping {mark.Name} offline: {done} of {tracks.Count} songs.");
            }
            foreach (var t in _shown.Concat(_playback.Queue))
                t.IsOffline = _offline.Has(t.Id);
            if (!quiet)
                SayInList($"{mark.Name} is kept offline ({tracks.Count} songs).");
            job?.Finish($"{mark.Name}: {copied} {(copied == 1 ? "song" : "songs")} copied for offline");
            ApplySource();
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            job?.Drop();
        }
        catch (OperationCanceledException)
        {
            (job ?? Syncs.Start("offline", "")).Fail($"Could not copy {mark.Name}: the server did not answer in time.");
        }
        catch (Exception ex) when (ex is HttpRequestException or DiscusDesktop.Core.Subsonic.SubsonicException or IOException)
        {
            (job ?? Syncs.Start("offline", "")).Fail($"Could not copy {mark.Name}: {(ex is HttpRequestException { StatusCode: null } ? "the server could not be reached." : ex.Message)}");
            if (!quiet)
                SayInList($"Could not keep {mark.Name} offline: {ex.Message}");
        }
        finally
        {
            _keeping--;
        }
    }

    private void SayInList(string text)
    {
        ListStatus.Text = text;
        ListStatus.Visibility = Visibility.Visible;
        SaidInSearch(text);
    }

    // ---- shuffle, radio ----

    private void ShuffleButton_Click(object sender, RoutedEventArgs e) =>
        RunAsync(async () =>
        {
            ShuffleButton.IsEnabled = false;
            try
            {
                var list = await _service.ShuffleAllAsync();
                if (list.Count == 0)
                    SayInList("No songs to shuffle yet.");
                else
                    await _playback.PlayFromAsync(list.ToList(), 0, alreadyMixed: true);
            }
            finally
            {
                UpdateToolbar();
            }
        });

    // ---- playlists ----

    private LibraryGroup? SelectedGroup => GroupList.SelectedItem as LibraryGroup;

    private LibraryGroup? SelectedPlaylist => _section == Section.Playlists && SelectedGroup is { Kind: GroupKind.Playlist } g ? g : null;

    /// <summary>Reloads the playlist list (counts, names) and the open playlist, keeping the selection where it can.</summary>
    private async Task RefreshPlaylistsAsync(string? selectKey)
    {
        if (_section != Section.Playlists)
            return;
        var token = ++_viewToken;
        var (groups, message) = await _service.PlaylistsAsync();
        if (token != _viewToken)
            return;
        _groups.Clear();
        _groups.AddRange(groups);
        _suppressGroupSelection = true;
        ListGroups();
        var pick = selectKey is null ? null : _groups.FirstOrDefault(g => g.Key == selectKey);
        GroupList.SelectedItem = pick;
        _suppressGroupSelection = false;
        GroupEmpty.Text = groups.Count == 0 ? message ?? "" : "";
        if (pick is null)
            ClearList("Pick a playlist.");
        else
        {
            _pager = _ => _service.PlaylistTracksAsync(pick);
            _page = 0;
            await ShowPageAsync(token);
        }
    }

    private async Task AfterPlaylistChange(string? error, string done, string? selectKey)
    {
        if (error is not null)
        {
            SayInList(error);
            return;
        }
        await RefreshPlaylistsAsync(selectKey);
        SayInList(done);
    }

    private async Task NewPlaylistAsync(IReadOnlyList<Track>? songs = null)
    {
        var name = PromptWindow.AskName(this, "New playlist", "Name of the new playlist", "", "Create");
        if (name is null)
            return;
        var seed = songs ?? [];
        var error = await _service.CreatePlaylistAsync(name, seed);
        if (_section != Section.Playlists)
        {
            SayInList(error ?? $"Created the playlist {name}.");
            return;
        }
        var key = (await _service.PlaylistsAsync()).Groups.LastOrDefault(g => g.Name == name)?.Key;
        await AfterPlaylistChange(error, $"Created the playlist {name}.", key);
    }

    private async Task RenamePlaylistAsync(LibraryGroup g)
    {
        var name = PromptWindow.AskName(this, "Rename playlist", "New name", g.Name, "Rename");
        if (name is null)
            return;
        var error = await _service.RenamePlaylistAsync(g, name);
        await AfterPlaylistChange(error, $"Renamed to {name}.", g.Key);
    }

    private async Task DeletePlaylistAsync(LibraryGroup g)
    {
        if (!PromptWindow.Confirm(this, "Delete playlist", $"Delete the playlist {g.Name}? The songs stay in your library.", "Delete"))
            return;
        var error = await _service.DeletePlaylistAsync(g);
        await AfterPlaylistChange(error, $"Deleted {g.Name}.", null);
    }

    private Task SyncPlaylistAsync(LibraryGroup? playlist)
    {
        var sync = new SyncWindow(this, playlist, _service, _http);
        sync.Closed += (_, _) => RunAsync(() => RefreshPlaylistsAsync(playlist?.Key));
        ShowPage(sync);
        return Task.CompletedTask;
    }

    // ---- the More menu ----

    private void MenuButton_Click(object sender, RoutedEventArgs e) => OpenMenu(MenuButton);

    /// <summary>What can be done with the list on show. A song's own menu is ShowSongMenu.</summary>
    private void OpenMenu(FrameworkElement anchor)
    {
        var items = new List<(string Text, Action Run)>();
        var group = SelectedGroup;
        var playlist = SelectedPlaylist;
        AddPlaylistUndo(items, playlist);
        if (group is not null && GroupList.IsVisible)
            AddShare(items, group);
        if (_section == Section.Playlists)
            AddSmartItems(items, group);
        if (_section == Section.Playlists && (playlist is { IsOwn: false } || playlist is null && _client is not null))
            items.Add((playlist is not null ? "Sync playlist..." : "Bring a playlist here...", () => _ = SyncPlaylistAsync(playlist)));
        if (group is not null && GroupList.IsVisible)
            items.Add(($"Start a mix from {group.Name}", () => RunAsync(() => StartGroupMixAsync(group))));
        if (group is { ServerId: not null, IsOwn: false, Kind: GroupKind.Album or GroupKind.Playlist })
        {
            var marked = _offline.IsMarked(KindOf(group), group.ServerId);
            items.Add((marked ? "Remove offline copy" : "Keep offline", () => _ = ToggleOfflineAsync(group)));
        }
        AddTruckItem(items, group);
        items.Add(("New playlist...", () => _ = NewPlaylistAsync()));
        AddPlaylistNames(items, playlist);
        if (items.Count == 0)
            items.Add((anchor == MenuButton && group is null && _section is Section.Artists or Section.Genres or Section.Playlists
                ? "Pick from the list on the left first." : "Nothing to do here. Right-click a song for its actions.", () => { }));
        ShowMenu(anchor, items);
    }

    private void AddPlaylistNames(List<(string Text, Action Run)> items, LibraryGroup? playlist)
    {
        if (playlist is not { ServerId: not null, Kind: GroupKind.Playlist })
            return;
        items.Add(("Rename playlist...", () => _ = RenamePlaylistAsync(playlist)));
        items.Add(("Delete playlist...", () => _ = DeletePlaylistAsync(playlist)));
    }

    /// <summary>A song's cover, title and artist at the top of its menu, as on the phone's sheet.</summary>
    private static FrameworkElement MenuHeader(Track song)
    {
        var art = new Border { Width = 44, Height = 44, CornerRadius = new CornerRadius(6), Margin = new Thickness(0, 0, 10, 0) };
        art.SetResourceReference(Border.BackgroundProperty, "CoverPlaceholderBg");
        var cover = new CoverImage { Pixels = 96, Stretch = Stretch.UniformToFill, Subject = song };
        cover.Clip = new RectangleGeometry(new Rect(0, 0, 44, 44), 6, 6);
        art.Child = cover;
        var title = new TextBlock { Text = song.Title, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        var artist = new TextBlock { Text = song.Artist, TextTrimming = TextTrimming.CharacterEllipsis };
        artist.SetResourceReference(TextBlock.ForegroundProperty, "SubtleFg");
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Width = 190 };
        text.Children.Add(title);
        text.Children.Add(artist);
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 6, 8, 8) };
        row.Children.Add(art);
        row.Children.Add(text);
        return row;
    }

    /// <param name="song">Shown at the top, or else <paramref name="heading"/>.</param>
    private void ShowMenu(FrameworkElement anchor, List<(string Text, Action Run)> items, Track? song = null, string? heading = null)
    {
        if (_menu is { IsOpen: true })
            _menu.IsOpen = false;
        var panel = new StackPanel { MinWidth = 240 };
        var popup = new Popup
        {
            PlacementTarget = anchor,
            Placement = PlacementMode.Bottom,
            StaysOpen = false,
            Child = new Border
            {
                Background = (Brush)FindResource("SurfaceBrush"),
                BorderBrush = (Brush)FindResource("DividerBrush"),
                BorderThickness = new Thickness(1),
                CornerRadius = (CornerRadius)FindResource("ControlRadius"),
                Padding = new Thickness(4),
                // one row per playlist can make the menu taller than the screen
                Child = new ScrollViewer { Content = panel, Focusable = false, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    MaxHeight = items.Count > 12 ? SystemParameters.WorkArea.Height - 32 : SystemParameters.WorkArea.Height * 0.7 },
            },
        };
        // the menu takes its font from the button it opens under, and some of those buttons draw icons
        ((Border)popup.Child).SetResourceReference(System.Windows.Documents.TextElement.FontFamilyProperty, "UiFont");
        AutomationProperties.SetName(popup.Child, "Menu");
        void Line(double above)
        {
            var line = new System.Windows.Shapes.Rectangle { Height = 1, Margin = new Thickness(0, above, 0, 4) };
            line.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "DividerBrush");
            panel.Children.Add(line);
        }
        if (song is not null || heading is not null)
        {
            panel.Children.Add(song is not null ? MenuHeader(song) : new TextBlock { Text = heading, FontWeight = FontWeights.SemiBold, Margin = new Thickness(8, 6, 8, 8), MaxWidth = 260, TextTrimming = TextTrimming.CharacterEllipsis });
            Line(0);
        }
        foreach (var (text, run) in items)
        {
            if (text == Divider)
            {
                Line(4);
                continue;
            }
            var button = new Button { Content = text, Style = (Style)FindResource("MenuBtn") };
            AutomationProperties.SetName(button, text);
            if (items.Count > 12)
                button.MinHeight = 26; // a song's whole menu is seen at once, not scrolled
            button.Click += (_, _) =>
            {
                popup.IsOpen = false;
                run();
            };
            panel.Children.Add(button);
        }
        popup.Closed += (_, _) =>
        {
            if (_find is { IsVisible: true })
                _find.Box.Focus();
            else if (!_screen && !_visualsOpen) // the button now lies behind the full screen, and its ring would draw on top
                anchor.Focus();
        };
        popup.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                popup.IsOpen = false;
                e.Handled = true;
            }
            else if (e.Key is Key.Down or Key.Up)
            {
                (Keyboard.FocusedElement as UIElement)?.MoveFocus(new TraversalRequest(e.Key == Key.Down ? FocusNavigationDirection.Next : FocusNavigationDirection.Previous));
                e.Handled = true;
            }
        };
        popup.Opened += (_, _) =>
        {
            panel.Children.OfType<Button>().FirstOrDefault()?.Focus();
            Motion.Enter((Border)popup.Child, fromX: 0, fromY: -6, ms: 150, quintic: true);
        };
        _menu = popup;
        // keep the menu inside the window: a button near the right edge opens it towards the left
        popup.Child.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var width = popup.Child.DesiredSize.Width;
        if (_pointed is { } at) // opened with the right button: at the pointer, moved as far as it takes to fit
        {
            var whole = (FrameworkElement)Content;
            popup.PlacementTarget = whole;
            popup.Placement = PlacementMode.Relative;
            popup.HorizontalOffset = Math.Max(8, Math.Min(at.X, whole.ActualWidth - 8 - width));
            popup.VerticalOffset = Math.Max(8, Math.Min(at.Y, whole.ActualHeight - 8 - popup.Child.DesiredSize.Height));
            popup.IsOpen = true;
            return;
        }
        var left = anchor.TranslatePoint(new Point(0, 0), this).X;
        if (left + width > ActualWidth - 8)
            popup.HorizontalOffset = Math.Max(-left, anchor.ActualWidth - width);
        // a button low in the window (the speaker, a bottom row) opens it upwards
        var top = anchor.TranslatePoint(new Point(0, 0), (UIElement)Content).Y;
        var height = popup.Child.DesiredSize.Height;
        var room = ((FrameworkElement)Content).ActualHeight - 8;
        if (top + anchor.ActualHeight + height > room)
        {
            if (top - 8 >= height)
                popup.Placement = PlacementMode.Top;
            else // fits neither way: slide it up over its button, so the song at its head stays in the window
                popup.VerticalOffset = Math.Max(8, room - height) - top - anchor.ActualHeight;
        }
        popup.IsOpen = true;
    }
}
