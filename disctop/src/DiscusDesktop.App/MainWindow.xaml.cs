using System.Net.Http;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Microsoft.Win32;
using DiscusDesktop.Core;
using DiscusDesktop.Core.Local;
using DiscusDesktop.Core.Subsonic;
using Track = DiscusDesktop.Core.Track;

namespace DiscusDesktop.App;

/// <summary>A command for key bindings; it does nothing (and leaves the key alone) while CanRun says no.</summary>
internal sealed class KeyCommand(Action run, Func<bool>? canRun = null) : ICommand
{
    public event EventHandler? CanExecuteChanged
    {
        add => CommandManager.RequerySuggested += value;
        remove => CommandManager.RequerySuggested -= value;
    }

    public bool CanExecute(object? parameter) => canRun?.Invoke() ?? true;

    public void Execute(object? parameter) => run();
}

public partial class MainWindow : Window
{
    private enum Section { Songs, Albums, Artists, Genres, Starred, Playlists, Random, Radio, Podcasts, Search }

    private const string NothingYet = "Connect to a server or add a local music folder.";

    private readonly LocalLibraryScanner _localScanner = new();
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(30) };
    private readonly LibraryService _service = new();
    private int _viewToken;
    private int _page;
    private Func<int, Task<ListResult>>? _pager;
    private readonly List<LibraryGroup> _groups = [];
    private int _groupPage;
    private HashSet<string> _groupSeen = [];
    private SubsonicClient? _client;
    private string? _rememberedUrl;
    private List<Track> _shown = [];
    private Section _section = Section.Songs;

    private readonly NAudioPlayer _player = new();
    private readonly PlaybackController _playback;
    private readonly DispatcherTimer _timer = new();
    private MediaControls? _media;

    private bool _ready;
    private ComplexStage? _stage;
    private bool _firstListLogged;
    private int _localSignature;
    private int _queueShown = -1;
    private bool _updatingSeek;
    private bool _draggingSeek;
    private Track? _coverFor;
    private int _coverToken;

    public MainWindow()
    {
        InitializeComponent();
        ApplyHoverHints();
        Placeholders.Watch(EmptyText, (Panel)EmptyText.Parent, () => false);
        Placeholders.Watch(GroupEmpty, (Panel)GroupEmpty.Parent, () => AlbumGrid);
        RightPanel.SizeChanged += (_, _) => FitCover();
        NowCard.SizeChanged += (_, _) => FitCover();
        _service.Stars = new LocalStars(App.StarsPath);
        _service.Own = new OwnPlaylists(App.SettingsDir);
        _service.Own.Saved += ShareMade;
        _playback = new PlaybackController(_player);
        _playback.Changed += OnPlaybackChanged;
        _player.Ended += () => Dispatcher.BeginInvoke(() => RunAsync(_playback.NotifyEndedAsync));
        _player.Advanced += uri => Dispatcher.BeginInvoke(() => _playback.NotifyAdvanced(uri));
        InitFeatures();
        InitSync();
        InitFolderWatcher();
        InitTaskbarControls();
        InitTaste();
        _timer.Tick += (_, _) => UpdateProgress();
        SeekSlider.AddHandler(Thumb.DragStartedEvent, new DragStartedEventHandler((_, _) => _draggingSeek = true));
        SeekSlider.AddHandler(Thumb.DragCompletedEvent, new DragCompletedEventHandler((_, _) =>
        {
            _draggingSeek = false;
            _playback.Seek(TimeSpan.FromSeconds(SeekSlider.Value));
            UpdateProgress();
        }));
        Activated += (_, _) => ApplyActivity();
        Deactivated += (_, _) => ApplyActivity();
        Closed += (_, _) =>
        {
            _timer.Stop();
            SavePlayed();
            _realDisc?.StopFollowing();
            _video?.Close(); // saves its place
            _listening?.Cancel();
            _history.Flush();
            _stage?.Stop();
            StopFeatures();
            DisposeFolderWatcher();
            _player.Dispose();
            _media?.Dispose();
        };
        ThemeManager.Changed += ApplyProfile;
        IsVisibleChanged += (_, _) => SuspendStage();
        IsVisibleChanged += (_, _) => UpdateLogo();
        StateChanged += (_, _) => SuspendStage();
        StateChanged += (_, _) => UpdateLogo();
        ContentRendered += (_, _) => Logo.RollOut(); // after the first paint, so starting is no slower
        // a shortcut made since the colour was chosen gets it too
        ContentRendered += (_, _) => { if (AppIcons.Current != AppIcons.Default) Dispatcher.BeginInvoke(AppIcons.ApplyShortcuts, System.Windows.Threading.DispatcherPriority.ApplicationIdle); };
        SourceInitialized += (_, _) => ThemeManager.ApplyTitleBar(this);
        SetUpKeys();
        InitAnalog();
        InitMini();
        InitControl();
        InitFlick();
        InitRooms();
        InitPractice();
        InitRemote();
        InitFind();
        InitAir();
        InitTour();

        (App.Settings.Mode == AppMode.Complex ? ComplexMode : SimpleMode).IsChecked = true;
        _ready = true;
        ApplyProfile();
        ShowView();
        ApplyLayout();
        OnPlaybackChanged();
        InitSpeakers();
        Loaded += async (_, _) =>
        {
            ShowHome(); // the app opens on Home, as the phone does; it fills in as the library arrives
            await StartAsync();
        };
        Loaded += (_, _) => SetUpUpdates();
        Loaded += (_, _) => ShowRestoreResult();
        ContentRendered += (_, _) => LogTiming("first-paint");
    }

    /// <summary>Reconnects with the remembered login, if any. Debug builds also read the test hook (see AutoStartAsync).</summary>
    private async Task StartAsync()
    {
        await ShowCachedLibraryAsync(); // the last scan and kept songs show before anything touches the network
#if DEBUG
        if (App.Smoking)
        {
            await OpenEveryShelfAsync();
            return;
        }
        if (await AutoStartAsync())
            return;
#endif
        if (App.Settings is { ServerUrl: { Length: > 0 } url, Username: { Length: > 0 } user }
            && CredentialStore.Read(url, user) is { Length: > 0 } pass)
        {
            ServerUrlBox.Text = url;
            UsernameBox.Text = user;
            PasswordBox.Password = pass;
            await ConnectAsync(remember: true);
        }
    }

#if DEBUG
    private async Task OpenEveryShelfAsync()
    {
        foreach (var kind in ShelfKind.Shelves.Select(k => k.Word).Prepend("")) // "" is the music discs
        {
            ShowShelf(kind);
            await Task.Delay(500); // long enough for its rows to be built and drawn
        }
        var tools = 0;
#if DEBUG
        tools = await SmokeToolsAsync() ? 0 : 3;
#endif
        Application.Current.Shutdown(tools);
    }

    /// <summary>Debug builds only, for automated checks: DISCUS_LOCAL_DIR scans a folder; DISCUS_AUTOCONNECT=1 connects using
    /// DISCUS_TEST_URL, DISCUS_TEST_USER and the password in DISCUS_TEST_PASS (the only place a password is read from),
    /// without remembering anything unless DISCUS_TEST_REMEMBER=1 (then it saves like the Connect button, which is how Sign out and
    /// the saved-login restart are exercised). DISCUS_SETTINGS_DIR (App) and DISCUS_CRED_PREFIX (CredentialStore) keep the
    /// settings file and the Credential Manager entry away from the real ones.</summary>
    private async Task<bool> AutoStartAsync()
    {
        if (double.TryParse(Environment.GetEnvironmentVariable("DISCUS_VOLUME"), System.Globalization.CultureInfo.InvariantCulture, out var volume))
            VolumeSlider.Value = volume; // screenshot runs stay silent
        if (Environment.GetEnvironmentVariable("DISCUS_LOCAL_DIR") is { Length: > 0 } dir)
            await ScanAsync(dir);
        if (Environment.GetEnvironmentVariable("DISCUS_AUTOCONNECT") != "1"
            || Environment.GetEnvironmentVariable("DISCUS_TEST_PASS") is not { Length: > 0 } pass)
            return false;
        if (Environment.GetEnvironmentVariable("DISCUS_TEST_URL") is { Length: > 0 } url)
            ServerUrlBox.Text = url;
        if (Environment.GetEnvironmentVariable("DISCUS_TEST_USER") is { Length: > 0 } user)
            UsernameBox.Text = user;
        PasswordBox.Password = pass;
        await ConnectAsync(remember: Environment.GetEnvironmentVariable("DISCUS_TEST_REMEMBER") == "1");
        return true;
    }
#endif

    // ---- keyboard and media keys ----

    private static bool TypingInField => Keyboard.FocusedElement is TextBoxBase or System.Windows.Controls.PasswordBox;

    /// <summary>The song the listener is on: the focused list's selection, else null (a mix then uses the current song).</summary>
    private Track? SelectedSong => TrackList.IsKeyboardFocusWithin ? TrackList.SelectedItem as Track
        : QueueList.IsKeyboardFocusWithin ? QueueList.SelectedItem as Track
        : null;

    private void SetUpKeys()
    {
        InputBindings.Add(new KeyBinding(new KeyCommand(StepBack), Key.Left, ModifierKeys.Control));
        InputBindings.Add(new KeyBinding(new KeyCommand(StepAhead), Key.Right, ModifierKeys.Control));
        InputBindings.Add(new KeyBinding(new KeyCommand(FocusSearch), Key.F, ModifierKeys.Control));
        InputBindings.Add(new KeyBinding(new KeyCommand(ToggleScreen), Key.F11, ModifierKeys.None));
        InputBindings.Add(new KeyBinding(new KeyCommand(ShowLyricsKey), Key.L, ModifierKeys.Control));
        InputBindings.Add(new KeyBinding(new KeyCommand(() => RunAsync(() => StartMixAsync(SelectedSong))), Key.M, ModifierKeys.Control | ModifierKeys.Shift));
        TrackList.InputBindings.Add(new KeyBinding(new KeyCommand(PlaySelected, () => TrackList.SelectedIndex >= 0), Key.Enter, ModifierKeys.None));
        QueueList.InputBindings.Add(new KeyBinding(
            new KeyCommand(() => RunAsync(() => _playback.PlayAtAsync(QueueList.SelectedIndex)), () => QueueList.SelectedIndex >= 0),
            Key.Enter, ModifierKeys.None));

#if DEBUG
        // a test copy must not take the media keys from the installed app; DISCUS_MEDIA=1 asks for them on purpose
        if (Environment.GetEnvironmentVariable("DISCUS_SETTINGS_DIR") is { Length: > 0 }
            && Environment.GetEnvironmentVariable("DISCUS_MEDIA") != "1")
            return;
#endif
        // the Windows media overlay is set up once the window is on screen, so it never delays the first paint
        Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, SetUpMediaControls);
    }

    private void SetUpMediaControls()
    {
        try
        {
            _media = new MediaControls();
            _media.Pressed += button => Dispatcher.BeginInvoke(() => OnMediaButton(button));
            _media.SeekRequested += position => Dispatcher.BeginInvoke(() =>
            {
                if (_video is { } video)
                {
                    video.SeekTo(position);
                    return;
                }
                SeekTo(position);
                UpdateProgress();
            });
            _media.SetCover(Png(CoverImage.Source, 300));
            OnPlaybackChanged();
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException or TypeLoadException)
        {
            // No media overlay on this system: media keys still work while the window has focus.
            _media = null;
            InputBindings.Add(new KeyBinding(new KeyCommand(TogglePlayPause), Key.MediaPlayPause, ModifierKeys.None));
            InputBindings.Add(new KeyBinding(new KeyCommand(StepAhead), Key.MediaNextTrack, ModifierKeys.None));
            InputBindings.Add(new KeyBinding(new KeyCommand(StepBack), Key.MediaPreviousTrack, ModifierKeys.None));
            InputBindings.Add(new KeyBinding(new KeyCommand(() => { AirStop(); _playback.Stop(); }), Key.MediaStop, ModifierKeys.None));
        }
    }

    private void OnMediaButton(Windows.Media.SystemMediaTransportControlsButton button)
    {
        if (VideoButton(button) || AirButton(button))
            return;
        switch (button)
        {
            case Windows.Media.SystemMediaTransportControlsButton.Play:
                if (_playback.State != PlaybackState.Playing)
                    TogglePlayPause();
                break;
            case Windows.Media.SystemMediaTransportControlsButton.Pause:
                _playback.Pause();
                break;
            case Windows.Media.SystemMediaTransportControlsButton.Next:
                RunAsync(_playback.NextAsync);
                break;
            case Windows.Media.SystemMediaTransportControlsButton.Previous:
                RunAsync(PreviousAsync);
                break;
            case Windows.Media.SystemMediaTransportControlsButton.Stop:
                _playback.Stop();
                break;
        }
    }

    /// <summary>Space plays/pauses anywhere except where Space types or presses something. Handled here (not as a key binding)
    /// because lists use Space to select and a binding would also swallow spaces typed in text fields.</summary>
    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_tour is not null)
        {
            e.Handled = TourKey(e.Key);
            return;
        }
        if (_find is { IsVisible: true })
            return; // the search has its own keys; Esc must not close what is under it
        if (_shownPage is { Source: not HomeWindow } && PageLayer.IsKeyboardFocusWithin)
            return; // the page has its own keys; space there must not start the music
        if (VisualKey(e.Key) || MachineKeyPressed(e.Key) || ComplexKey(e.Key))
            e.Handled = true;
        else if (e.Key == Key.Escape && ArtistHost.Visibility == Visibility.Visible)
        {
            CloseArtistPage();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape && AirBack())
            e.Handled = true;
        else if (e.Key == Key.Space && Keyboard.Modifiers == ModifierKeys.None && !TypingInField && Keyboard.FocusedElement is not ButtonBase)
        {
            if (_video is { } video)
                video.Toggle();
            else
                TogglePlayPause();
            e.Handled = true;
        }
    }

    private void FocusSearch() => OpenFind();

    // ---- mode ----

    private void Mode_Checked(object sender, RoutedEventArgs e)
    {
        var mode = ComplexMode.IsChecked == true ? AppMode.Complex : AppMode.Simple;
        if (!_ready || mode == App.Settings.Mode)
            return;
        App.Settings.Mode = mode;
        if (App.SaveSettings() is { } error)
            ConnectionStatus.Text = error;
        ThemeManager.Apply(mode);
    }

    /// <summary>Everything that depends on the mode, read from the profile; runs at start and on every live switch.</summary>
    private void ApplyProfile()
    {
        if (!_ready)
            return;
        CoverScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        CoverScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        CoverHost.BeginAnimation(OpacityProperty, null);
        CoverOld.BeginAnimation(OpacityProperty, null);
        CoverOld.Source = null;
        ThemeManager.ApplyTitleBar(this);
        ApplyActivity();
        _coverFor = null; // reload the cover at this mode's size and colour
        TrackList.Items.Refresh(); // thumbnails at this mode's size
        ApplyRightPanel();
        ApplyFullPlayerMode();
        _shelf?.Redress();
        UpdateAlbumHeader();
        if (ThemeManager.Profile.Effects)
        {
            _stage ??= CreateStage();
            SuspendStage();
            _stage.Start();
            AudioLevels.Enabled = true;
        }
        else
        {
            AudioLevels.Enabled = false;
            _stage?.Stop();
        }
        ApplyBehind();
        DressLyrics();
        SetLyrics(_lyricsFound, LyricsEmpty.Text); // the lines are built again for this mode
        ApplyAnalog();
        OnPlaybackChanged();
    }

    private ComplexStage CreateStage() => new(Stage, CoverHost, CoverClip, CoverStack, CoverRings, HoleRing, CoverGlow, CoverScale, LyricsList, new StageHooks
    {
        Playing = () => _playback.State == PlaybackState.Playing,
        Position = () => _playback.Position,
        Lyrics = () => _lyrics,
        LyricsVisible = () => LyricsTab.IsChecked == true,
        CoverVisible = () => NowCard.Visibility == Visibility.Visible && Look == AnalogLook.Cover && !_machineOpen,
        LyricsAnchor = () => LyricsAnchor,
        LyricLook = () => LyricSettingsPage.LookIn(LyricsView),
        Preset = () => App.Settings.VisualizerOn && VisualizerPresets.OnChip(App.Settings.Visualizer) is null ? App.Settings.Visualizer : null,
        Cover = () => App.Settings.CoverStyle,
        Reduced = () => App.Settings.ReducedEffects,
        SongSeconds = SongSeconds,
    });

    /// <summary>The live visuals stop while the window is minimised or hidden and resume when it is back.</summary>
    private void SuspendStage()
    {
        _stage?.Suspend(StageHidden);
        ApplyBehind();
    }

    private bool StageHidden => _visualsOpen || !IsVisible || WindowState == WindowState.Minimized;

    /// <summary>A 1 Hz progress timer while the window is not focused (animations are one-shot, so none run in the background).</summary>
    private void ApplyActivity()
    {
        _timer.Interval = IsActive ? ThemeManager.Profile.ProgressInterval : TimeSpan.FromSeconds(1);
        UpdateLyricTimer();
    }

    // ---- connection ----

    private void Field_TextChanged(object sender, TextChangedEventArgs e)
    {
        UrlHint.Visibility = ServerUrlBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        UserHint.Visibility = UsernameBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void PasswordBox_PasswordChanged(object sender, RoutedEventArgs e) =>
        PasswordHint.Visibility = PasswordBox.Password.Length == 0 ? Visibility.Visible : Visibility.Collapsed;

    private async void LoginField_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            await ConnectAsync(remember: true);
        }
    }

    private async void ConnectButton_Click(object sender, RoutedEventArgs e) => await ConnectAsync(remember: true);

    private async Task ConnectAsync(bool remember)
    {
        var url = SubsonicClient.NormalizeUrl(ServerUrlBox.Text);
        var user = UsernameBox.Text.Trim();
        var pass = PasswordBox.Password;
        if (url.Length == 0 || user.Length == 0 || pass.Length == 0)
        {
            ConnectionStatus.Text = "Enter the server address, user name and password.";
            return;
        }
        ServerUrlBox.Text = url;
        ConnectButton.IsEnabled = false;
        ConnectionStatus.Text = "Connecting...";
        var client = new SubsonicClient(_http, new SubsonicCredentials { ServerUrl = url, Username = user, Password = pass });
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            await client.PingAsync(cts.Token);
        }
        catch (Exception ex)
        {
            ConnectionStatus.Text = ex switch
            {
                SubsonicException s => s.Message,
                TaskCanceledException => "The server did not answer in time. Check the address.",
                HttpRequestException h when h.StatusCode is { } code => $"The server answered {(int)code} {code}. Check the address.",
                HttpRequestException => "Could not reach the server. Check the address and your connection.",
                UriFormatException => "That address is not valid. Use the form https://host/music.",
                _ => $"Connection failed: {ex.Message}",
            };
            return;
        }
        finally
        {
            ConnectButton.IsEnabled = true;
        }

        _client = client;
        _service.Client = client;
        _ = ReadMarksAsync();
        CoverCache.Client = client;
        OnConnected(client);
        if (_find is { IsVisible: true })
            ReadForFind();
        ConnectionStatus.Text = "";
        SignedInText.Text = $"{new Uri(url).Host} · {user}";
        ConnectPanel.Visibility = Visibility.Collapsed;
        SignedInPanel.Visibility = Visibility.Visible;
        ApplySource();
        if (remember)
        {
            try
            {
                CredentialStore.Save(url, user, pass);
                App.Settings.ServerUrl = url;
                App.Settings.Username = user;
                _rememberedUrl = url;
                ConnectionStatus.Text = App.SaveSettings() ?? "";
            }
            catch (InvalidOperationException ex)
            {
                ConnectionStatus.Text = $"Connected, but the login was not saved: {ex.Message}";
            }
        }
        _ = _service.LearnServerAsync(LibraryOf(url, user)); // also what the search looks through
        ShowView();
    }

    private void SignOutButton_Click(object sender, RoutedEventArgs e)
    {
        if ((_rememberedUrl ?? App.Settings.ServerUrl) is { Length: > 0 } url)
            CredentialStore.Delete(url);
        App.Settings.ServerUrl = null;
        App.Settings.Username = null;
        _rememberedUrl = null;
        ConnectionStatus.Text = App.SaveSettings() ?? "Signed out. The saved login was removed.";
        _client = null;
        _service.Client = null;
        CoverCache.Client = null;
        OnSignedOut();
        PasswordBox.Password = "";
        SignedInPanel.Visibility = Visibility.Collapsed;
        ApplySource();
        ConnectPanel.Visibility = Visibility.Visible;
        ShowView();
    }

    // ---- local folder ----

    private async void ScanFolderButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Select local music folder" };
        if (dialog.ShowDialog() == true)
            await ScanAsync(dialog.FolderName);
    }

    private async Task ScanAsync(string folder, bool redraw = true)
    {
        LocalStatus.Text = "Scanning...";
        ScanFolderButton.IsEnabled = false;
        try
        {
            if (!await Task.Run(() => System.IO.Directory.Exists(folder)))
            {
                // an unplugged drive or a moved folder must not empty the list: keep what the last scan found
                LocalStatus.Text = _service.HasLocal ? "Music folder not found: showing the last scan" : "Music folder not found";
                return;
            }
            var tracks = await ReadFolderAsync(folder);
            _service.SetLocalPlaylists(await Task.Run(() => _localScanner.ScanPlaylists(folder)));
            ListenTo(tracks); // only new or changed files are measured
            var signature = LocalLibraryCache.Signature(tracks);
            if (signature == _localSignature && _service.HasLocal)
            {
                LocalStatus.Text = $"{tracks.Count} local {(tracks.Count == 1 ? "song" : "songs")}";
                return; // nothing changed since the cached list: leave the screen alone
            }
            _localSignature = signature;
            _service.SetLocal(tracks); // scanned once; every later query reads this cache
            App.Settings.MusicFolder = folder;
            App.SaveSettings();
            RestartFolderWatcher();
            _ = Task.Run(() => LocalLibraryCache.Save(App.LocalCachePath, tracks));
            LocalStatus.Text = $"{tracks.Count} local {(tracks.Count == 1 ? "song" : "songs")}";
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            LocalStatus.Text = $"Could not read that folder: {ex.Message}";
            Syncs.Start("folder", "").Fail($"Could not read the music folder: {ex.Message}");
        }
        finally
        {
            ScanFolderButton.IsEnabled = true;
        }
        if (redraw) ShowView();
    }

    /// <summary>Reads the music folder; a read that takes a while shows how far it is.</summary>
    private async Task<IReadOnlyList<Track>> ReadFolderAsync(string folder)
    {
        int done = 0, total = 0;
        var scan = Task.Run(() => _localScanner.Scan(folder, (d, t) => (done, total) = (d, t)));
        SyncJob? job = null;
        try
        {
            await Task.WhenAny(scan, Task.Delay(500)); // a quick look for new songs stays quiet
            while (!scan.IsCompleted)
            {
                var text = total == 0 ? "Reading the music folder" : $"Reading the music folder: {done} of {total}";
                job ??= Syncs.Start("folder", text);
                job.Report(text, done, total);
                await Task.WhenAny(scan, Task.Delay(200));
            }
            var tracks = await scan;
            job?.Finish($"Music folder read: {tracks.Count} songs");
            return tracks;
        }
        catch
        {
            job?.Drop();
            throw;
        }
    }

    // ---- browse ----

    private RadioButton? _libraryTab;

    /// <summary>Back to the part of the library that was open last.</summary>
    private void LibraryNav_Click(object sender, RoutedEventArgs e) // also when it is already where you are
    {
        CloseArtistPage();
        EndShelfVisit();
    }

    private void LibraryNav_Checked(object sender, RoutedEventArgs e)
    {
        // Checked, not only Click: a screen reader selects without clicking. Null while the window is still being built.
        if (Tabs is not null && _section is Section.Playlists or Section.Search or Section.Radio or Section.Podcasts)
            (_libraryTab ?? Tabs.Children.OfType<RadioButton>().First(t => t.Visibility == Visibility.Visible)).IsChecked = true;
    }

    private void SearchBox_Pressed(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        OpenFind();
    }

    private void Tab_Checked(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { Tag: string tag } && Enum.TryParse<Section>(tag, out var s))
        {
            CloseArtistPage();
            _section = s;
            var library = s is not (Section.Playlists or Section.Search or Section.Radio or Section.Podcasts);
            if (library && ((RadioButton)sender).Visibility == Visibility.Visible)
                _libraryTab = (RadioButton)sender;
            if (s != Section.Albums)
                (_discVisit, _discLook, _albumFrom) = (false, null, null);
            LibraryNav.IsChecked = library;
            Tabs.Visibility = library ? Visibility.Visible : Visibility.Collapsed;
            SectionTitle.Visibility = library ? Visibility.Collapsed : Visibility.Visible;
            SectionTitle.Text = tag;
            ShowView();
            ApplyHighlight();
        }
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        HidePage();
        SearchHint.Visibility = SearchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_section == Section.Search)
            ShowView();
        else if (SearchBox.Text.Length > 0)
            SearchTab.IsChecked = true; // typing in the box is searching
    }

    /// <summary>With the queue open or in a small window the tabs and the buttons for the list do not fit side by side: the buttons
    /// then get a line of their own, where they used to be cut off.</summary>
    private void TabRow_Sized(object sender, SizeChangedEventArgs e)
    {
        double Wide(FrameworkElement f)
        {
            f.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            return f.DesiredSize.Width;
        }
        var dock = Wide(Tabs) + Wide(SectionTitle) + Wide(TabActions) > TabRow.ActualWidth ? Dock.Bottom : Dock.Right;
        if (DockPanel.GetDock(TabActions) == dock)
            return;
        DockPanel.SetDock(TabActions, dock);
        TabActions.HorizontalAlignment = dock == Dock.Bottom ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        // what is docked first takes the whole width, so the buttons below come before the tabs above
        TabRow.Children.Remove(TabActions);
        TabRow.Children.Insert(dock == Dock.Bottom ? 0 : TabRow.Children.Count, TabActions);
    }

    private void RerollButton_Click(object sender, RoutedEventArgs e) => ShowView();

    private void TrackList_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateStarButton();

    private void UpdateStarButton()
    {
        UpdateToolbar();
        PublishState();
    }

    private bool HasAnySource => _client is not null || _service.HasLocal || _offline.Count > 0;

    /// <summary>Shows the empty, loading or error state over the list; null hides it.</summary>
    private void ShowState(string? text) => EmptyText.Text = text ?? "";

    private void ShowTracks(ListResult r)
    {
        TrackList.ItemsSource = null;
        TrackList.ItemsSource = _shown;
        if (_shown.Count > 0 && !_firstListLogged)
        {
            _firstListLogged = true;
            Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, () => LogTiming("first-list"));
        }
        MarkCurrent();
        var empty = _shown.Count == 0;
        ShowState(empty ? r.Message ?? "Nothing here yet." : null);
        ListStatus.Text = empty ? "" : r.Message ?? "";
        ListStatus.Visibility = ListStatus.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        MoreButton.Visibility = r.HasMore ? Visibility.Visible : Visibility.Collapsed;
        MoreButton.IsEnabled = true;
        MoreButton.Content = $"More  ·  {_shown.Count} shown";
        UpdateStarButton();
        UpdateAlbumHeader();
    }

    private void ClearList(string? state)
    {
        _shown = [];
        TrackList.ItemsSource = null;
        ListStatus.Visibility = Visibility.Collapsed;
        MoreButton.Visibility = Visibility.Collapsed;
        ShowState(state);
        UpdateStarButton();
        UpdateAlbumHeader();
    }

    /// <summary>Every section asks the service a page at a time; Albums, Artists and Genres first list their groups.</summary>
    private async void ShowView()
    {
        if (!_ready)
            return;
        ReloadHome(); // a scan or a sign-in ends here
        _shelf = null;
        if (AlbumBack.Visibility == Visibility.Visible && _section == Section.Albums && GroupList.SelectedItem is LibraryGroup open)
            _wanted ??= open; // the page does not change under you, e.g. when a download arrives
        var token = ++_viewToken;
        var section = _section;
        if (ShowAir(section))
            return;
        var query = SearchBox.Text.Trim();
        RerollButton.Visibility = section == Section.Random ? Visibility.Visible : Visibility.Collapsed;
        AlbumOrderButton.Visibility = section is Section.Albums or Section.Songs ? Visibility.Visible : Visibility.Collapsed;
        ShowAlbumOrder();
        ArtistPageButton.Visibility = section == Section.Artists ? Visibility.Visible : Visibility.Collapsed;
        var grouped = section is Section.Albums or Section.Artists or Section.Genres or Section.Playlists;
        // covers and discs have no menu of their own: an opened album has one in its header
        MenuButton.Visibility = grouped && !(section == Section.Albums && View != AlbumsView.List) ? Visibility.Visible : Visibility.Collapsed;
        GroupColumn.Width = new GridLength(grouped ? GroupWidth : 0);
        // playlists carry a cover, as on the phone; the other groups stay one line of text
        var covers = section == Section.Playlists;
        if (covers)
            GroupList.DisplayMemberPath = "";
        else
            GroupList.ItemTemplate = null;
        if (covers)
            GroupList.ItemTemplate = (DataTemplate)FindResource("PlaylistRow");
        else
            GroupList.DisplayMemberPath = "Label";
        ApplyAlbumView(picked: false);
        SearchStart.Visibility = Visibility.Collapsed;
        _pager = null;
        _page = 0;
        var seen = new HashSet<string>();

        if (!HasAnySource)
        {
            GroupList.ItemsSource = null;
            GroupEmpty.Text = "";
            ClearList(NothingYet);
            return;
        }

        try
        {
            switch (section)
            {
                case Section.Songs:
                    _pager = _ => _service.AllSongsAsync(App.Settings.SongOrder);
                    break;
                case Section.Starred:
                    _pager = _ => _service.StarredAsync();
                    break;
                case Section.Random:
                    _pager = _ => _service.RandomAsync(25);
                    break;
                case Section.Search when query.Length == 0:
                    GroupColumn.Width = new GridLength(0);
                    ClearList(null);
                    await ShowSearchStartAsync(token);
                    return;
                case Section.Search:
                    ClearList("Searching...");
                    await Task.Delay(250); // wait for typing to settle
                    if (token != _viewToken)
                        return;
                    _pager = _ => _service.FindSongsAsync(query);
                    break;
                default:
                    await ShowGroupsAsync(section, token);
                    return;
            }
            await ShowPageAsync(token);
        }
        catch (Exception ex)
        {
            if (token == _viewToken)
                ClearList($"Could not load this list: {ex.Message}");
        }
    }

    private async Task ShowGroupsAsync(Section section, int token)
    {
        GroupList.ItemsSource = null;
        _groups.Clear();
        _groupPage = 0;
        _groupSeen = [];
        GroupEmpty.Text = "Loading...";
        ClearList(section switch
        {
            Section.Albums => "Pick an album.",
            Section.Artists => "Pick an artist.",
            Section.Playlists => "Pick a playlist.",
            _ => "Pick a genre.",
        });
        IReadOnlyList<LibraryGroup> groups;
        string? message;
        if (section == Section.Albums)
        {
            // every page before any is shown: an album from the last one can belong at the top
            var all = new List<LibraryGroup>();
            GroupPage page;
            do
            {
                page = await _service.AlbumsAsync(_groupPage++, _groupSeen);
                if (token != _viewToken)
                    return;
                if (page.Superseded is { } keys)
                    all.RemoveAll(g => g.ServerId is null && keys.Contains(g.Key));
                all.AddRange(page.Groups);
            }
            while (page.HasMore);
            (groups, message) = (all, page.Message);
        }
        else if (section == Section.Playlists)
            (groups, message) = await _service.PlaylistsAsync();
        else
            (groups, message) = section == Section.Artists ? await _service.ArtistsAsync() : await _service.GenresAsync();
        if (token != _viewToken)
            return;
        // the songs on this PC and the server's are one library, so they are one alphabet
        _groups.AddRange(section is Section.Artists or Section.Genres || section == Section.Albums && _service.AlbumOrder == AlbumOrder.Name
            ? LibraryService.ByName(groups) : groups);
        ListGroups();
        OpenWantedGroup();
        GroupEmpty.Text = groups.Count == 0 ? message ?? "" : "";
        if (groups.Count > 0 && message is not null && NotOwned.Visibility != Visibility.Visible)
        {
            ListStatus.Text = message;
            ListStatus.Visibility = Visibility.Visible;
        }
    }

    private async Task ShowPageAsync(int token)
    {
        ClearList("Loading...");
        var result = await _pager!(0);
        if (token != _viewToken)
            return;
        _shown = result.Tracks.ToList();
        ShowTracks(result);
    }

    private async void MoreButton_Click(object sender, RoutedEventArgs e)
    {
        if (_pager is null)
            return;
        var token = _viewToken;
        MoreButton.IsEnabled = false;
        MoreButton.Content = "Loading...";
        try
        {
            var result = await _pager(++_page);
            if (token != _viewToken)
                return;
            var keep = TrackList.SelectedItem;
            if (result.Superseded is { } keys)
                _shown.RemoveAll(t => t.Source == TrackSource.Local && keys.Contains(UnifiedLibrary.DedupeKey(t)));
            _shown.AddRange(result.Tracks);
            ShowTracks(result);
            TrackList.SelectedItem = keep;
        }
        catch (Exception ex)
        {
            if (token == _viewToken)
            {
                ListStatus.Text = $"Could not load more: {ex.Message}";
                ListStatus.Visibility = Visibility.Visible;
                MoreButton.IsEnabled = true;
                MoreButton.Content = "Try again";
            }
        }
    }

    private bool _suppressGroupSelection;

    private async void GroupList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressGroupSelection || GroupList.SelectedItem is not LibraryGroup g)
            return;
        if (AlbumGrid && !_openAlbum)
            return; // browsing the covers: a click or Enter opens one
        ApplyAlbumView(picked: true);
        var token = ++_viewToken;
        _page = 0;
        var seen = new HashSet<string>();
        _pager = g.Kind == GroupKind.Genre ? p => _service.GenreAsync(g.Name, p, seen)
            : g.Kind is GroupKind.Playlist or GroupKind.Smart ? _ => _service.PlaylistTracksAsync(g)
            : _ => _service.GroupTracksAsync(g);
        try
        {
            await ShowPageAsync(token);
            if (token == _viewToken && g.Kind == GroupKind.Album)
            {
                AlbumShown(g);
                UpdateLayout();
                Fly(_flying, AlbumCover, 132);
                _flying = null;
            }
        }
        catch (Exception ex)
        {
            if (token == _viewToken)
                ClearList($"Could not load this list: {ex.Message}");
        }
    }

    /// <summary>The queue, star and "…" buttons on a song's row.</summary>
    private void TrackRow_Click(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is not Button { Tag: string tag } button
            || ItemsControl.ContainerFromElement(TrackList, button) is not ListBoxItem { DataContext: Track t } item)
            return;
        e.Handled = true;
        PickRow(TrackList, item);
        if (tag == "row-queue")
            _playback.Enqueue(t);
        else if (tag == "row-star")
            RunAsync(() => ToggleStarAsync(t));
        else
            ShowTrackListMenu(button);
    }

    private async Task ToggleStarAsync(Track t)
    {
        var error = await _service.ToggleStarAsync(t);
        UpdateStarButton();
        UpdateBarStar();
        if (error is not null)
        {
            ListStatus.Text = error;
            ListStatus.Visibility = Visibility.Visible;
        }
        else if (_section == Section.Starred && !t.Starred)
            ShowView();
    }

    // ---- playback controls ----

    /// <summary>Runs a playback step; a failure shows in the mini-player instead of escaping.</summary>
    private async void RunAsync(Func<Task> step)
    {
        try
        {
            await step();
        }
        catch (Exception ex)
        {
            ShowPlaybackError(ex.Message);
        }
    }

    private void ShowPlaybackError(string message)
    {
        PlaybackStatus.Text = $"Could not play: {message}";
        PlaybackStatus.Visibility = Visibility.Visible;
    }

    private async Task PreviousAsync()
    {
        await _playback.PreviousAsync();
        UpdateProgress();
    }

    private void PlaySelected()
    {
        if (TrackList.SelectedIndex >= 0)
        {
            RememberSearch();
            var (picked, rows) = Picked(TrackList);
            // several picked are what is meant; from a very long list, as much as anyone plays goes in the queue
            var from = Math.Max(0, rows[0] - 50);
            var list = picked.Count > 1 ? picked : _shown.Count > 1000 ? _shown.Skip(from).Take(1000).ToList() : _shown.ToList();
            var i = picked.Count > 1 ? 0 : _shown.Count > 1000 ? rows[0] - from : rows[0];
            RunAsync(() => _playback.PlayFromAsync(list, i));
        }
    }

    private void TogglePlayPause()
    {
        if (AirActive)
        {
            AirToggle();
            return;
        }
        ToggleMusic();
    }

    /// <summary>The music's own play buttons: with a station on, they bring the song back.</summary>
    private void ToggleMusic()
    {
        switch (_playback.State)
        {
            case PlaybackState.Playing:
                _playback.Pause();
                break;
            case PlaybackState.Paused:
                _playback.Resume();
                break;
            default:
                if (_playback.Current is not null)
                    RunAsync(() => _playback.PlayAtAsync(_playback.Index));
                else if (_playback.Queue.Count > 0) // a queue built while stopped is what Play means
                    RunAsync(() => _playback.PlayAtAsync(0));
                else if (TrackList.SelectedIndex >= 0)
                    PlaySelected();
                else if (_shown.Count > 0)
                {
                    var list = _shown.ToList();
                    RunAsync(() => _playback.PlayFromAsync(list, 0));
                }
                break;
        }
    }

    private void PlayButton_Click(object sender, RoutedEventArgs e) => TogglePlayPause();

    private void StopButton_Click(object sender, RoutedEventArgs e) => _playback.Stop();

    private void NextButton_Click(object sender, RoutedEventArgs e) => StepAhead();

    private void PrevButton_Click(object sender, RoutedEventArgs e) => StepBack();

    private void ClearQueueButton_Click(object sender, RoutedEventArgs e) => _playback.ClearQueue();

    private void TrackList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        // two quick presses on a row button are not a double-click on the song
        for (var d = e.OriginalSource as DependencyObject; d is not null; d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
        {
            if (d is ButtonBase)
                return;
            if (d is ListBoxItem)
            {
                PlaySelected();
                return;
            }
        }
    }

    private void QueueList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject d && ItemsControl.ContainerFromElement(QueueList, d) is ListBoxItem)
        {
            var i = QueueList.SelectedIndex;
            RunAsync(() => _playback.PlayAtAsync(i));
        }
    }

    private void VolumeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_ready)
            _playback.Volume = (float)e.NewValue;
    }

    private void SeekSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_draggingSeek)
            UpdateProgress(); // the discs follow the thumb
        if (_ready && !_updatingSeek && !_draggingSeek)
        {
            _playback.Seek(TimeSpan.FromSeconds(e.NewValue));
            UpdateProgress();
        }
    }

    // ---- now playing ----

    private static string Clock(TimeSpan t) => $"{(int)t.TotalMinutes}:{t.Seconds:00}";

    private void UpdateProgress()
    {
        CountPlayed();
        if (!AirActive && _video is null)
            _media?.KeepTimeline(_playback.Position, _playback.Duration, _playback.State == PlaybackState.Playing);
        UpdateMiniProgress();
        TurnLogo();
        UpdateAnalogPosition();
        if (_draggingSeek)
            return;
        var duration = _playback.Duration;
        var position = _playback.Position;
        _updatingSeek = true;
        SeekSlider.Maximum = Math.Max(1, duration.TotalSeconds);
        SeekSlider.Value = Math.Min(position.TotalSeconds, SeekSlider.Maximum);
        _updatingSeek = false;
        ElapsedText.Text = Clock(position);
        TotalText.Text = Clock(duration);
    }

    private PlaybackState _lastPlaybackState = PlaybackState.Stopped;
    private Track? _lastMarkedTrack;

    /// <summary>Marks the playing track in the list and the queue (they may hold different copies of it).</summary>
    private void MarkCurrent()
    {
        var current = _playback.State == PlaybackState.Stopped && !_playback.Opening ? null : _playback.Current;
        Track? shownMatch = null;
        Track? queueMatch = null;
        foreach (var t in _shown)
        {
            var isMatch = current is not null && PlaybackController.Same(t, current);
            t.IsCurrent = isMatch;
            if (isMatch && shownMatch is null)
                shownMatch = t;
        }
        foreach (var t in _playback.Queue)
        {
            var isMatch = current is not null && PlaybackController.Same(t, current);
            t.IsCurrent = isMatch;
            if (isMatch && queueMatch is null)
                queueMatch = t;
        }

        if (current is not null && (_lastMarkedTrack is null || !PlaybackController.Same(_lastMarkedTrack, current)))
        {
            Motion.PulseRowHighlight(TrackList, shownMatch);
            Motion.PulseRowHighlight(QueueList, queueMatch);
        }
        _lastMarkedTrack = current;
    }

    private readonly SongClock _songClock = new();
    private readonly System.Diagnostics.Stopwatch _wall = System.Diagnostics.Stopwatch.StartNew();
    private bool _logoTurning;
    private double _logoDrawn;

    /// <summary>Where the discs are in the song: under the thumb while the seek bar is dragged.</summary>
    private double SongSeconds() => _draggingSeek
        ? SeekSlider.Value
        : _songClock.Read(_wall.Elapsed.TotalSeconds, _playback.Position.TotalSeconds, _playback.State == PlaybackState.Playing, _player.Speed);

    private void TurnLogo() => Logo.Turn(SongSeconds());

    // redrawn every frame only while music plays in a window somebody can see
    private void UpdateLogo()
    {
        var turning = _playback.State == PlaybackState.Playing && !_visualsOpen && IsVisible && WindowState != WindowState.Minimized;
        if (turning)
            Logo.StopRollOut();
        if (turning != _logoTurning)
        {
            _logoTurning = turning;
            if (turning)
                System.Windows.Media.CompositionTarget.Rendering += OnLogoFrame;
            else
                System.Windows.Media.CompositionTarget.Rendering -= OnLogoFrame;
        }
        TurnLogo();
    }

    private void OnLogoFrame(object? sender, EventArgs e)
    {
        var now = _wall.Elapsed.TotalSeconds;
        if (now - _logoDrawn < 1.0 / 30 - 0.004)
            return;
        _logoDrawn = now;
        TurnLogo();
    }

    private void OnPlaybackChanged()
    {
        if (!_ready)
            return;
        var current = _playback.Current;
        var state = _playback.State;
        if (state == PlaybackState.Playing || _playback.Opening)
        {
            _realDisc?.MusicStarted();
            _video?.Hold();
            _studio?.Rest();
        }
        if (AirActive && (state == PlaybackState.Playing || _playback.Opening))
        {
            AirStop(); // music was started: it takes over (AirStop draws again)
            return;
        }

        PlaybackStatus.Text = _playback.Opening ? "Opening..."
            : state == PlaybackState.Stopped && _playback.LastError is { } err ? $"Could not play: {err}" : "";
        PlaybackStatus.Visibility = PlaybackStatus.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        MiniTitle.Text = NowTitle.Text = current?.Title ?? "";
        MiniArtist.Text = NowArtist.Text = TrackFormat.FormatDisplayArtist(current?.Artist);
        NowAlbum.Text = current?.Album ?? "";
        MiniPlayer.Visibility = _playback.Queue.Count > 0 && !_controlsHidden && !AirActive ? Visibility.Visible : Visibility.Collapsed;
        if (_playback.Queue.Count == 0)
            CloseFullPlayer(animate: false);
        else if (_full)
            UpdateUpNext();
        UpdateBarStar();
        UpdateAlbumPlay();
        SeekSlider.IsEnabled = state != PlaybackState.Stopped;
        var playing = state == PlaybackState.Playing;
        var wasPlaying = _lastPlaybackState == PlaybackState.Playing;
        _lastPlaybackState = state;
        UpdateLogo();
        Tag = playing ? "playing" : null; // the playing row's bars move only while there is sound
        PlayButton.Content = playing ? "" : "";
        AutomationProperties.SetName(PlayButton, playing ? "Pause" : "Play");
        PlayButton.ToolTip = playing ? "Pause (Space)" : "Play (Space)";
        AnimatePlaybackStateChange(playing, wasPlaying, state == PlaybackState.Stopped && current is null);

        if (_queueShown != _playback.QueueVersion)
        {
            _queueShown = _playback.QueueVersion;
            QueueList.ItemsSource = null;
            QueueList.ItemsSource = _playback.Queue;
        }
        QueueTab.Content = _playback.Queue.Count > 0 ? $"Queue · {_playback.Queue.Count}" : "Queue";
        QueueEmpty.Visibility = _playback.Queue.Count > 0 ? Visibility.Collapsed : Visibility.Visible;
        if (_playback.Index >= 0 && _playback.Index < _playback.Queue.Count)
            QueueList.ScrollIntoView(_playback.Queue[_playback.Index]);
        MarkCurrent();
        OnTrackChanged(current, state);
        KeepPlayingIfOut();
        KeepDjGoing();
        WatchStandby();
        // the big player was opened before there was a song: the machine takes over now
        if (_full && App.Settings.AnalogMode)
            OpenMachine();
        UpdateAnalog();
        ApplyFrames();

        if (playing)
            _timer.Start();
        else
            _timer.Stop();
        UpdateProgress();
        ApplyActivity();
        if (!AirActive && _video is null)
        {
            _media?.Update(current, state);
            if (current is not null)
                _media?.UpdateTimeline(_playback.Position, _playback.Duration, state == PlaybackState.Playing);
        }
        UpdateMini();
        UpdateTaskbarState();
        PublishState();

        if (current is null ? _coverFor is not null : _coverFor is null || !PlaybackController.Same(_coverFor, current))
        {
            _coverFor = current;
            _ = LoadCoverAsync(current);
            _ = UpdateNowDetailsAsync(current);
        }
    }

    private Color ActiveAccentColor() =>
        TryFindResource("AccentBrush") is SolidColorBrush { Color: var c } ? c : Color.FromRgb(0x6E, 0x9F, 0xFF);

    private void AnimatePlaybackStateChange(bool playing, bool wasPlaying, bool endedEmpty)
    {
        if (playing && !wasPlaying)
        {
            Motion.PulseScale(PlayButton, peakScale: 1.12, restScale: 1.0, upMs: 90, downMs: 150);
            Motion.SetActiveGlow(PlayButton, true, ActiveAccentColor(), 220);
            if (_mini is not null)
                Motion.PulseScale(_mini.PlayButton, peakScale: 1.10, restScale: 1.0, upMs: 90, downMs: 150);

            if (!ThemeManager.Profile.Effects && Look == AnalogLook.Cover)
                Motion.AnimateScale(CoverHost, 1.025, 220, Motion.CubicOut);
            Motion.AnimateScale(MiniCoverHost, 1.04, 220, Motion.CubicOut);
            Motion.AnimateOpacity(SeekSlider, 1.0, 200, Motion.CubicOut);
        }
        else if (!playing && wasPlaying)
        {
            Motion.PulseScale(PlayButton, peakScale: 0.94, restScale: 1.0, upMs: 80, downMs: 140);
            Motion.SetActiveGlow(PlayButton, false, ActiveAccentColor(), 220);
            if (_mini is not null)
                Motion.PulseScale(_mini.PlayButton, peakScale: 0.94, restScale: 1.0, upMs: 80, downMs: 140);

            if (!ThemeManager.Profile.Effects && Look == AnalogLook.Cover)
                Motion.AnimateScale(CoverHost, 1.0, 240, Motion.CubicOut);
            Motion.AnimateScale(MiniCoverHost, 1.0, 240, Motion.CubicOut);
            Motion.AnimateOpacity(SeekSlider, endedEmpty ? 0.72 : 0.82, 240, Motion.CubicOut);
        }
        else if (endedEmpty)
        {
            Motion.SetActiveGlow(PlayButton, false, ActiveAccentColor(), 200);
            if (!ThemeManager.Profile.Effects && Look == AnalogLook.Cover)
                Motion.AnimateScale(CoverHost, 1.0, 220, Motion.CubicOut);
            Motion.AnimateScale(MiniCoverHost, 1.0, 220, Motion.CubicOut);
            Motion.AnimateOpacity(SeekSlider, 0.72, 220, Motion.CubicOut);
        }
    }

    public void ApplyHoverHints()
    {
        var mode = App.Settings.HoverHints;
        var delay = HoverHintsPolicy.InitialShowDelayMs(mode);
        ToolTipService.SetInitialShowDelay(this, delay);
        ToolTipService.SetIsEnabled(this, mode != HoverHintsMode.Off);

        var visited = new HashSet<DependencyObject>();
        var stack = new Stack<DependencyObject>();
        stack.Push(this);
        while (stack.Count > 0)
        {
            var current = stack.Pop();
            if (!visited.Add(current))
                continue;
            if (current is FrameworkElement fe)
            {
                ToolTipService.SetInitialShowDelay(fe, delay);
                ToolTipService.SetIsEnabled(fe, HoverHintsPolicy.IsToolTipEnabled(mode, fe.Name));
            }
            foreach (var child in LogicalTreeHelper.GetChildren(current))
            {
                if (child is DependencyObject dep)
                    stack.Push(dep);
            }
            if (current is Visual)
            {
                var count = VisualTreeHelper.GetChildrenCount(current);
                for (var i = 0; i < count; i++)
                    stack.Push(VisualTreeHelper.GetChild(current, i));
            }
        }
    }

    private async Task LoadCoverAsync(Track? track)
    {
        var token = ++_coverToken;
        var profile = ThemeManager.Profile;
        var image = track is null ? null : await CoverCache.LargeAsync(track, Math.Max(profile.CoverPixels, 96));
        if (token != _coverToken)
            return;

        if (image is not null && !image.IsFrozen && image.CanFreeze)
            image.Freeze();

        var needMediaPng = _media is not null && image is not null;
        ((byte R, byte G, byte B)[] Palette, (byte R, byte G, byte B)? Accent, byte[]? Png)? prepared = image is null
            ? null
            : await Task.Run(() => (
                CoverCache.PaletteOf(image),
                CoverCache.AccentOf(image),
                needMediaPng ? Png(image, 300) : null));
        if (token != _coverToken)
            return;

        var previous = CoverImage.Source;
        var prevMini = MiniCover.Source;
        CoverImage.Source = MiniCover.Source = image;
        UpdateAnalog();
        _media?.SetCover(prepared?.Png);
        UpdateMini();
        PublishState();
        ThemeManager.SetPalette(prepared?.Palette);
        ThemeManager.SetAccent(prepared?.Accent);
        ColourBehind();

        var dir = _lastSwitchDirection;
        var offsetX = dir == TrackSwitchDirection.Forward ? 20.0 : dir == TrackSwitchDirection.Backward ? -20.0 : 0.0;
        var miniOffsetX = dir == TrackSwitchDirection.Forward ? 12.0 : dir == TrackSwitchDirection.Backward ? -12.0 : 0.0;

        var hasPrevious = previous is not null && !ReferenceEquals(previous, CoverImage.Source);
        CoverOld.BeginAnimation(OpacityProperty, null);
        CoverOld.Source = hasPrevious ? previous : null;
        Motion.CrossfadeSlide(CoverImage, hasPrevious ? CoverOld : null, App.Settings.CrossfadeSeconds > 0 ? offsetX * 5 : offsetX,
            ms: App.Settings.CrossfadeSeconds > 0 ? Math.Min(2000, App.Settings.CrossfadeSeconds * 500) : MotionTimings.CoverSwapMs, fromScale: 1.0, outgoingMs: profile.Effects ? MotionTimings.CoverSwapMs : 260);

        var hasPrevMini = prevMini is not null && !ReferenceEquals(prevMini, MiniCover.Source);
        MiniCoverOld.BeginAnimation(OpacityProperty, null);
        MiniCoverOld.Source = hasPrevMini ? prevMini : null;
        var handover = App.Settings.CrossfadeSeconds > 0; // as long as the sound takes, up to two seconds
        Motion.CrossfadeSlide(MiniCover, hasPrevMini ? MiniCoverOld : null, handover ? miniOffsetX * 5 : miniOffsetX,
            ms: handover ? Math.Min(2000, App.Settings.CrossfadeSeconds * 500) : MotionTimings.MiniCoverSwapMs, fromScale: 1.0);
    }
}
