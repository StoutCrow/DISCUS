using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using DiscusDesktop.Core;
using Microsoft.Win32;
using Track = DiscusDesktop.Core.Track;

namespace DiscusDesktop.App;

public partial class MusicVideoWindow : Window
{
    private const string VideoFilter = "Video files (*.mp4;*.mkv;*.webm;*.mov;*.avi)|*.mp4;*.mkv;*.webm;*.mov;*.avi|All files (*.*)|*.*";

    private readonly Track _track;
    private readonly MusicVideosStore _store;
    private readonly string _songKey;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(250) };

    private bool _isPlaying;
    private bool _isFullscreen;
    private bool _seeking;
    private bool _updatingSeek;
    private WindowStyle _savedStyle;
    private WindowState _savedState;
    private string? _loadedSource;
    private List<MusicVideoCut> _cuts = [];
    private string? _selectedCutId;
    private bool _loadingCut;

    public MusicVideoWindow(Window owner, Track track, MusicVideosStore store)
    {
        InitializeComponent();
        Owner = owner;
        _track = track ?? throw new ArgumentNullException(nameof(track));
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _songKey = MusicVideosStore.SongKey(track);

        Title = $"Music video — {track.Title}";
        SongTitleText.Text = track.Title;
        SongSubtitleText.Text = string.IsNullOrWhiteSpace(track.Album)
            ? (track.Artist ?? "Unknown artist")
            : $"{track.Artist ?? "Unknown artist"} · {track.Album}";

        SeekSlider.AddHandler(Thumb.DragStartedEvent, new DragStartedEventHandler((_, _) => _seeking = true));
        SeekSlider.AddHandler(Thumb.DragCompletedEvent, new DragCompletedEventHandler((_, _) =>
        {
            _seeking = false;
            if (Player.NaturalDuration.HasTimeSpan)
            {
                var target = TimeSpan.FromSeconds(SeekSlider.Value);
                Player.Position = target;
                if (SyncLosslessCheck.IsChecked == true && Owner is MainWindow main)
                    main.SeekForVideo(target);
            }
        }));

        _timer.Tick += (_, _) => UpdateProgress();
        Closed += (_, _) =>
        {
            _timer.Stop();
            Player.Stop();
            Player.Close();
        };

        LoadExisting();
    }

    private void LoadExisting(string? selectCutId = null)
    {
        _loadingCut = true;
        _cuts = _store.GetCuts(_songKey).ToList();
        var names = _cuts.Select(c => c.Name).ToList();
        if (names.Count == 0)
            names.Add("Main Cut (new)");
        CutPicker.ItemsSource = names;

        if (_cuts.Count > 0)
        {
            var idx = selectCutId is null ? 0 : Math.Max(0, _cuts.FindIndex(c => c.Id == selectCutId));
            CutPicker.SelectedIndex = idx;
            LoadCut(_cuts[idx]);
        }
        else
        {
            CutPicker.SelectedIndex = 0;
            _selectedCutId = "default";
            // one kept with the song is filled in; nothing is linked until Save
            LocalPathBox.Text = MusicVideosStore.FindFor(_track.Id, _track.Title, _track.Artist) ?? "";
            ServerUrlBox.Text = "";
            VideoTitleBox.Text = "Main Cut";
            SetMode(VideoSourceMode.Both);
        }
        _loadingCut = false;
        RefreshStatus();
    }

    private void LoadCut(MusicVideoCut cut)
    {
        _selectedCutId = cut.Id;
        LocalPathBox.Text = cut.LocalPath ?? "";
        ServerUrlBox.Text = cut.ServerUrl ?? "";
        VideoTitleBox.Text = cut.Name;
        SetMode(cut.Mode);
    }

    private void CutPicker_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (_loadingCut || CutPicker.SelectedIndex < 0 || CutPicker.SelectedIndex >= _cuts.Count)
            return;
        _loadingCut = true;
        LoadCut(_cuts[CutPicker.SelectedIndex]);
        _loadingCut = false;
        RefreshStatus();
    }

    private void NewCutButton_Click(object sender, RoutedEventArgs e)
    {
        _selectedCutId = Guid.NewGuid().ToString("N")[..8];
        _loadingCut = true;
        LocalPathBox.Text = "";
        ServerUrlBox.Text = "";
        VideoTitleBox.Text = $"Cut {_cuts.Count + 1}";
        SetMode(VideoSourceMode.Both);
        _loadingCut = false;
        RefreshStatus();
        StatusText.Text = "Enter a local file or server URL and click Save link to add this cut.";
    }

    private VideoSourceMode SelectedMode() =>
        ModeLocalRadio.IsChecked == true ? VideoSourceMode.Local
        : ModeServerRadio.IsChecked == true ? VideoSourceMode.Server
        : VideoSourceMode.Both;

    private void SetMode(VideoSourceMode mode)
    {
        ModeLocalRadio.IsChecked = mode == VideoSourceMode.Local;
        ModeServerRadio.IsChecked = mode == VideoSourceMode.Server;
        ModeBothRadio.IsChecked = mode == VideoSourceMode.Both;
    }

    private MusicVideoCut BuildDraftCut() => new(
        string.IsNullOrWhiteSpace(_selectedCutId) ? "default" : _selectedCutId!,
        string.IsNullOrWhiteSpace(VideoTitleBox.Text) ? "Main Cut" : VideoTitleBox.Text.Trim(),
        string.IsNullOrWhiteSpace(LocalPathBox.Text) ? null : LocalPathBox.Text.Trim(),
        string.IsNullOrWhiteSpace(ServerUrlBox.Text) ? null : ServerUrlBox.Text.Trim(),
        SelectedMode(),
        DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());

    private PlayableMusicVideo? ResolveDraftOrSaved()
    {
        var draft = BuildDraftCut();
        var mode = draft.Mode;
        if (mode is VideoSourceMode.Local or VideoSourceMode.Both
            && draft.LocalPath is not null
            && File.Exists(draft.LocalPath))
        {
            return new PlayableMusicVideo(draft.LocalPath, IsLocal: true);
        }
        if (mode is VideoSourceMode.Server or VideoSourceMode.Both && draft.ServerUrl is not null)
            return new PlayableMusicVideo(draft.ServerUrl, IsLocal: false);
        return null;
    }

    private void RefreshStatus()
    {
        var saved = _store.Get(_songKey);
        var resolved = ResolveDraftOrSaved();
        UnlinkButton.IsEnabled = saved is not null;
        if (resolved is { } playable)
        {
            StatusText.Text = playable.IsLocal
                ? $"Ready (Local): {playable.Source}"
                : $"Ready (Server): {playable.Source}";
        }
        else if (saved is not null || !string.IsNullOrWhiteSpace(LocalPathBox.Text) || !string.IsNullOrWhiteSpace(ServerUrlBox.Text))
        {
            StatusText.Text = "No playable source for the selected mode (check that the local file exists or enter a server URL).";
        }
        else
        {
            StatusText.Text = "Not linked yet. Choose a local video file and/or enter a server URL.";
        }
    }

    private void Inputs_Changed(object sender, RoutedEventArgs e)
    {
        if (IsLoaded)
            RefreshStatus();
    }

    // the browser does the searching and shows the video; the stage here plays video files and direct links, not web pages
    private void Search_Click(object sender, RoutedEventArgs e) =>
        MainWindow.OpenInBrowser("https://www.youtube.com/results?search_query=" + Uri.EscapeDataString($"{_track.Artist} {_track.Title} official video".Trim()));

    private void BrowseButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = $"Choose music video for {_track.Title}",
            Filter = VideoFilter,
            CheckFileExists = true,
        };
        if (!string.IsNullOrWhiteSpace(LocalPathBox.Text))
        {
            var dir = Path.GetDirectoryName(LocalPathBox.Text);
            if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                dialog.InitialDirectory = dir;
        }
        if (dialog.ShowDialog(this.Shown()) == true)
        {
            LocalPathBox.Text = dialog.FileName;
            RefreshStatus();
        }
    }

    private void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        var cut = BuildDraftCut();
        if (cut.LocalPath is null && cut.ServerUrl is null)
        {
            MessageBox.Show(this, "Enter a local video file path or a server URL before saving.", "Music video", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        _store.SetCut(_songKey, cut);
        LoadExisting(cut.Id);
        StatusText.Text = $"Saved cut \"{cut.Name}\". {StatusText.Text}";
    }

    private void PlayVideoButton_Click(object sender, RoutedEventArgs e)
    {
        var draft = BuildDraftCut();
        if (draft.LocalPath is not null || draft.ServerUrl is not null)
        {
            _store.SetCut(_songKey, draft);
            LoadExisting(draft.Id);
        }

        var playable = _store.ResolvePlayable(_songKey, _selectedCutId) ?? ResolveDraftOrSaved();
        if (playable is null)
        {
            MessageBox.Show(this, "No playable local file or server URL is available for the current mode.", "Music video", MessageBoxButton.OK, MessageBoxImage.Information);
            RefreshStatus();
            return;
        }

        if (!Uri.TryCreate(playable.Source, UriKind.Absolute, out var uri))
        {
            MessageBox.Show(this, $"Invalid video path or URL:\n{playable.Source}", "Music video", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        _loadedSource = playable.Source;
        EmptyStageText.Visibility = Visibility.Collapsed;
        Player.Stop();
        Player.IsMuted = SyncLosslessCheck.IsChecked == true;
        Player.Source = uri;
        Player.Play();
        _isPlaying = true;
        PlayPauseButton.IsEnabled = true;
        PlayPauseButton.Content = "Pause";
        StopButton.IsEnabled = true;
        _timer.Start();
        if (SyncLosslessCheck.IsChecked == true && Owner is MainWindow main)
            _ = main.SyncVideoAudioAsync(_track, TimeSpan.Zero);
        RefreshStatus();
    }

    private void ExternalButton_Click(object sender, RoutedEventArgs e)
    {
        var playable = ResolveDraftOrSaved() ?? _store.ResolvePlayable(_songKey);
        if (playable is null)
        {
            MessageBox.Show(this, "No playable local file or server URL is available.", "Music video", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(playable.Source) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Could not open external player:\n{ex.Message}", "Music video", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void UnlinkButton_Click(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(_selectedCutId) && _cuts.Count > 1)
            _store.RemoveCut(_songKey, _selectedCutId);
        else
            _store.Remove(_songKey);
        StopPlayback();
        LoadExisting();
    }

    private void SyncLossless_Changed(object sender, RoutedEventArgs e)
    {
        var sync = SyncLosslessCheck.IsChecked == true;
        Player.IsMuted = sync;
        if (Owner is not MainWindow main)
            return;
        if (sync && _isPlaying)
            _ = main.SyncVideoAudioAsync(_track, Player.Position);
        else if (!sync)
            main.PauseForVideo();
    }

    private void PlayPauseButton_Click(object sender, RoutedEventArgs e)
    {
        if (_loadedSource is null)
            return;

        if (_isPlaying)
        {
            Player.Pause();
            _isPlaying = false;
            PlayPauseButton.Content = "Play";
            _timer.Stop();
            if (SyncLosslessCheck.IsChecked == true && Owner is MainWindow main)
                main.PauseForVideo();
        }
        else
        {
            Player.Play();
            _isPlaying = true;
            PlayPauseButton.Content = "Pause";
            _timer.Start();
            if (SyncLosslessCheck.IsChecked == true && Owner is MainWindow main)
                _ = main.SyncVideoAudioAsync(_track, Player.Position);
        }
    }

    private void StopButton_Click(object sender, RoutedEventArgs e) => StopPlayback();

    private void StopPlayback()
    {
        _timer.Stop();
        Player.Stop();
        Player.Source = null;
        _loadedSource = null;
        _isPlaying = false;
        PlayPauseButton.IsEnabled = false;
        PlayPauseButton.Content = "Play";
        StopButton.IsEnabled = false;
        SeekSlider.IsEnabled = false;
        _updatingSeek = true;
        SeekSlider.Value = 0;
        _updatingSeek = false;
        ElapsedText.Text = "0:00";
        TotalText.Text = "0:00";
        EmptyStageText.Visibility = Visibility.Visible;
        if (SyncLosslessCheck.IsChecked == true && Owner is MainWindow main)
            main.PauseForVideo();
    }

    private void SeekSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_updatingSeek || _seeking || !Player.NaturalDuration.HasTimeSpan)
            return;
        var target = TimeSpan.FromSeconds(e.NewValue);
        Player.Position = target;
        if (SyncLosslessCheck.IsChecked == true && Owner is MainWindow main)
            main.SeekForVideo(target);
    }

    private void Player_MediaOpened(object sender, RoutedEventArgs e)
    {
        if (!Player.NaturalDuration.HasTimeSpan)
            return;
        var total = Player.NaturalDuration.TimeSpan;
        _updatingSeek = true;
        SeekSlider.Maximum = Math.Max(1, total.TotalSeconds);
        SeekSlider.Value = 0;
        _updatingSeek = false;
        SeekSlider.IsEnabled = true;
        TotalText.Text = FormatTime(total);
    }

    private void Player_MediaEnded(object sender, RoutedEventArgs e)
    {
        _timer.Stop();
        _isPlaying = false;
        PlayPauseButton.Content = "Play";
        Player.Position = TimeSpan.Zero;
        _updatingSeek = true;
        SeekSlider.Value = 0;
        _updatingSeek = false;
        ElapsedText.Text = "0:00";
    }

    private void Player_MediaFailed(object? sender, ExceptionRoutedEventArgs e)
    {
        _timer.Stop();
        _isPlaying = false;
        PlayPauseButton.IsEnabled = false;
        PlayPauseButton.Content = "Play";
        EmptyStageText.Visibility = Visibility.Visible;
        StatusText.Text = $"Built-in player could not open this video ({e.ErrorException?.Message ?? "unsupported format"}). Try Open External.";
    }

    private void UpdateProgress()
    {
        if (_seeking || !Player.NaturalDuration.HasTimeSpan)
            return;
        var pos = Player.Position;
        _updatingSeek = true;
        SeekSlider.Value = pos.TotalSeconds;
        _updatingSeek = false;
        ElapsedText.Text = FormatTime(pos);
    }

    private void FullscreenButton_Click(object sender, RoutedEventArgs e) => ToggleFullscreen();

    private void ToggleFullscreen()
    {
        if (!_isFullscreen)
        {
            _savedStyle = WindowStyle;
            _savedState = WindowState;
            HeaderPanel.Visibility = Visibility.Collapsed;
            FormPanel.Visibility = Visibility.Collapsed;
            WindowStyle = WindowStyle.None;
            WindowState = WindowState.Maximized;
            FullscreenButton.Content = "Exit Fullscreen";
            _isFullscreen = true;
        }
        else
        {
            WindowStyle = _savedStyle;
            WindowState = _savedState;
            HeaderPanel.Visibility = Visibility.Visible;
            FormPanel.Visibility = Visibility.Visible;
            FullscreenButton.Content = "Fullscreen";
            _isFullscreen = false;
        }
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && _isFullscreen)
        {
            ToggleFullscreen();
            e.Handled = true;
        }
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();

    private static string FormatTime(TimeSpan t) =>
        t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");
}
