using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using DiscusDesktop.Core;
using Track = DiscusDesktop.Core.Track;

namespace DiscusDesktop.App;

// Complex mode's extra now-playing details: the waveform seek bar, the format badge and the bar's extra buttons.
public partial class MainWindow
{
    private TranslateTransform? _titleShift;
    private TranslateTransform? _artistShift;
    private TranslateTransform? _miniTitleShift;
    private TranslateTransform? _miniArtistShift;
    private string? _lastTransitionKey;
    private int _lastTransitionIndex = -1;
    private TrackSwitchDirection _switchHint = TrackSwitchDirection.Neutral;
    private TrackSwitchDirection _lastSwitchDirection = TrackSwitchDirection.Neutral;
    private Image? _miniFallback;

    /// <summary>Run when the playing song or the mode changes.</summary>
    private async Task UpdateNowDetailsAsync(Track? track)
    {
        var effects = ThemeManager.Profile.Effects;
        SeekSlider.Style = (Style)FindResource(effects ? "WaveBar" : "Bar");
        NowBadge.Visibility = MiniBadge.Visibility = Visibility.Collapsed;
        NowLabelsText.Text = track?.LabelText ?? "";
        NowLabels.Visibility = NowLabelsText.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        WaveformBar.SetLevels(SeekSlider, null);

        UpdateFallbackCovers(track, effects);
        AnimateNowText(track, effects);

        if (!effects || track is null)
            return;

        WaveformBar.SetLevels(SeekSlider, Waveforms.Placeholder(track.Id));
        var uri = _playback.ResolveUri?.Invoke(track) ?? track.PlaybackUri;
        var file = File.Exists(uri) ? uri : null; // a stream has no file: it keeps the placeholder shape
        var badge = file is null ? track.Format : await Task.Run(() => TrackFormat.FromFile(file));
        if (!IsStillPlaying(track))
            return;
        NowBadgeText.Text = MiniBadgeText.Text = badge ?? "";
        UpdateAnalog();
        NowBadge.Visibility = MiniBadge.Visibility = badge is null ? Visibility.Collapsed : Visibility.Visible;
        if (file is not null && await WaveformReader.ReadAsync(file) is { } bars && IsStillPlaying(track))
            WaveformBar.SetLevels(SeekSlider, bars);
    }

    private void UpdateFallbackCovers(Track? track, bool effects)
    {
        _stage?.SetFallbackCover(effects ? track : null);
        if (MiniCover.Parent is not Grid miniGrid)
            return;
        if (!effects || track is null)
        {
            if (_miniFallback is not null)
                _miniFallback.Visibility = Visibility.Collapsed;
            return;
        }
        if (_miniFallback is null)
        {
            _miniFallback = new Image
            {
                Stretch = Stretch.UniformToFill,
                IsHitTestVisible = false,
            };
            var idx = miniGrid.Children.IndexOf(MiniCover);
            miniGrid.Children.Insert(Math.Max(0, idx), _miniFallback);
        }
        _miniFallback.Source = DefaultCover.For(track, 128);
        _miniFallback.Visibility = MiniCover.Source is null ? Visibility.Visible : Visibility.Collapsed;
    }

    private void EnsureTextTransforms()
    {
        if (_titleShift is null)
        {
            _titleShift = new TranslateTransform();
            NowTitle.RenderTransform = _titleShift;
        }
        if (_artistShift is null)
        {
            _artistShift = new TranslateTransform();
            NowArtist.RenderTransform = _artistShift;
        }
        if (_miniTitleShift is null)
        {
            _miniTitleShift = new TranslateTransform();
            MiniTitle.RenderTransform = _miniTitleShift;
        }
        if (_miniArtistShift is null)
        {
            _miniArtistShift = new TranslateTransform();
            MiniArtist.RenderTransform = _miniArtistShift;
        }
        if (NowTitle.Parent is UIElement nowTextClip)
            nowTextClip.ClipToBounds = true;
        if (MiniTitle.Parent is UIElement miniTextClip)
            miniTextClip.ClipToBounds = true;
    }

    private void ResetNowTextAnimations()
    {
        static void Reset(FrameworkElement el, TranslateTransform? shift)
        {
            shift?.BeginAnimation(TranslateTransform.XProperty, null);
            shift?.BeginAnimation(TranslateTransform.YProperty, null);
            if (shift is not null)
                shift.X = shift.Y = 0;
            el.BeginAnimation(OpacityProperty, null);
            el.Opacity = 1;
        }
        Reset(NowTitle, _titleShift);
        Reset(NowArtist, _artistShift);
        Reset(MiniTitle, _miniTitleShift);
        Reset(MiniArtist, _miniArtistShift);
    }

    private void AnimateNowText(Track? track, bool effects)
    {
        var newIndex = track is null ? -1 : _playback.Index;
        var key = track is null ? null : $"{track.Id}|{track.Title}|{track.Artist}";
        var sameTrack = key == _lastTransitionKey;
        var direction = sameTrack
            ? TrackSwitchDirection.Neutral
            : PlaybackMotionMath.ResolveSwitchDirection(_lastTransitionIndex, newIndex, _playback.Queue.Count, _switchHint);

        _switchHint = TrackSwitchDirection.Neutral;
        if (!sameTrack)
            _lastSwitchDirection = direction;

        _lastTransitionKey = key;
        _lastTransitionIndex = newIndex;

        if (track is null || !Motion.ShouldAnimate(this))
        {
            ResetNowTextAnimations();
            return;
        }
        if (sameTrack)
            return;

        EnsureTextTransforms();
        var startY = direction switch
        {
            TrackSwitchDirection.Forward => 12.0,
            TrackSwitchDirection.Backward => -12.0,
            _ => -10.0,
        };
        var miniStartY = direction switch
        {
            TrackSwitchDirection.Forward => 8.0,
            TrackSwitchDirection.Backward => -8.0,
            _ => -8.0,
        };

        var titleDuration = TimeSpan.FromMilliseconds(MotionTimings.NowTitleSlideMs);
        var artistDuration = TimeSpan.FromMilliseconds(MotionTimings.NowArtistSlideMs);
        var stagger = TimeSpan.FromMilliseconds(MotionTimings.TextStaggerMs);

        if (effects)
        {
            PlayTextMotion(NowTitle, _titleShift!, startY, titleDuration, TimeSpan.Zero);
            PlayTextMotion(NowArtist, _artistShift!, startY, artistDuration, stagger);
        }
        else
        {
            NowTitle.BeginAnimation(OpacityProperty, null);
            NowArtist.BeginAnimation(OpacityProperty, null);
            NowTitle.Opacity = NowArtist.Opacity = 1;
        }

        PlayTextMotion(MiniTitle, _miniTitleShift!, miniStartY, TimeSpan.FromMilliseconds(MotionTimings.MiniTitleSlideMs), TimeSpan.Zero);
        PlayTextMotion(MiniArtist, _miniArtistShift!, miniStartY, TimeSpan.FromMilliseconds(MotionTimings.MiniArtistSlideMs), stagger);
    }

    private static void PlayTextMotion(FrameworkElement element, TranslateTransform shift, double fromY, TimeSpan duration, TimeSpan beginTime)
    {
        shift.X = 0;
        shift.Y = fromY;
        element.Opacity = 0;
        var move = new DoubleAnimation(fromY, 0, duration) { BeginTime = beginTime, EasingFunction = Motion.QuintOut };
        var fade = new DoubleAnimation(0, 1, duration) { BeginTime = beginTime, EasingFunction = Motion.CubicInOut };
        Timeline.SetDesiredFrameRate(move, 60);
        Timeline.SetDesiredFrameRate(fade, 60);
        Motion.CacheDuring(element, fade);
        shift.BeginAnimation(TranslateTransform.YProperty, move, HandoffBehavior.SnapshotAndReplace);
        element.BeginAnimation(OpacityProperty, fade, HandoffBehavior.SnapshotAndReplace);
    }

    private void UpdateBarStar()
    {
        var t = _playback.Current;
        BarStarButton.IsEnabled = t is not null;
        BarStarButton.Content = t?.Starred == true ? "\uEB52" : "\uEB51";
        if (t?.Starred == true)
            BarStarButton.SetResourceReference(ForegroundProperty, "HeartBrush");
        else
            BarStarButton.ClearValue(ForegroundProperty);
        var name = t?.Starred == true ? "Remove from favorites" : "Add to favorites";
        AutomationProperties.SetName(BarStarButton, name);
        BarStarButton.ToolTip = name;
        FullHeartButton.IsEnabled = FullMoreButton.IsEnabled = t is not null;
        FullHeartButton.Content = BarStarButton.Content;
        if (t?.Starred == true)
            FullHeartButton.SetResourceReference(ForegroundProperty, "HeartBrush");
        else
            FullHeartButton.ClearValue(ForegroundProperty);
        AutomationProperties.SetName(FullHeartButton, t?.Starred == true ? "Remove the playing song from favorites" : "Add the playing song to favorites");
        FullHeartButton.ToolTip = name;
        UpdateTasteButtons();
    }

    private async void BarStarButton_Click(object sender, RoutedEventArgs e) => await ToggleCurrentStarAsync();

    /// <summary>Adds the playing song to the favorites or takes it out; false when there is none or it could not be saved.</summary>
    private async Task<bool> ToggleCurrentStarAsync()
    {
        if (_playback.Current is not { } t)
            return false;
        BarStarButton.IsEnabled = false;
        var error = await _service.ToggleStarAsync(t);
        if (error is not null)
            ShowPlaybackError(error);
        UpdateBarStar();
        UpdateStarButton();
        return error is null;
    }

    private void FullMoreButton_Click(object sender, RoutedEventArgs e)
    {
        if (_playback.Current is { } playing)
            ShowSongMenu(FullMoreButton, [playing], new());
    }

    private void BarQueueButton_Click(object sender, RoutedEventArgs e) => ToggleNowPane(QueueTab);

    private void BarLyricsButton_Click(object sender, RoutedEventArgs e)
    {
        CloseVisuals();
        if (_machineOpen)
            return; // they are on its display
        if (_full)
            LyricsButton_Click(sender, e);
        else if (ThemeManager.Profile.Effects && _playback.Queue.Count > 0 && !AirActive)
        {
            _fullLyrics = true; // Lyrics means the big ones
            OpenFullPlayer();
        }
        else
            ToggleNowPane(LyricsTab);
    }

    // ---- album page ----

    private int _albumToken;

    /// <summary>Shows the header over the list when a group is open; Complex also tints it from the cover.</summary>
    private async void UpdateAlbumHeader()
    {
        var token = ++_albumToken;
        ShowLinerNotes();
        if (_shown.Count == 0 || (GroupColumn.Width.Value == 0 && AlbumBack.Visibility != Visibility.Visible) || SelectedGroup is not { } group)
        {
            AlbumHeader.Visibility = Visibility.Collapsed;
            AlbumCover.Subject = null;
            return;
        }
        var first = _shown[0];
        AlbumHeader.Visibility = Visibility.Visible;
        ShowAbout(group);
        AlbumCover.Subject = first;
        AlbumTitle.Text = group.Name;
        var artists = _shown.Select(t => t.Artist).Where(a => !string.IsNullOrWhiteSpace(a)).Distinct().Take(2).ToList();
        var count = $"{_shown.Count} {(_shown.Count == 1 ? "song" : "songs")}";
        // artist, then the year when an album's songs agree on one, then how many
        var year = group.Kind == GroupKind.Album && _shown.Where(t => t.Year > 0).Select(t => t.Year).Distinct().ToList() is [var only] ? $"{only} \u00B7 " : "";
        var labels = group.Kind == GroupKind.Album && LibraryService.ReleaseOf(group.Name, _shown) is { Labels.Count: > 0 } look ? $"{ReleaseLabels.Text(look.Labels)} \u00B7 " : "";
        AlbumSubtitle.Text = (artists.Count == 1 ? $"{artists[0]} \u00B7 " : "") + year + labels + count;
        UpdateAlbumPlay();

        // a glow from this cover's colour at the top, fading out
        AlbumHeader.Background = null;
        var image = await CoverCache.LargeAsync(first, 300);
        if (token != _albumToken || !ThemeManager.Profile.Effects || image is null || CoverCache.AccentOf(image) is not { } c)
            return;
        if (!ThemeManager.Dark)
            c = CoverColour.LightenForLightBackdrop((c.R, c.G, c.B));
        AlbumHeader.Background = new LinearGradientBrush(Color.FromArgb(0x73, c.R, c.G, c.B), Color.FromArgb(0, c.R, c.G, c.B), 90);
    }

    private bool AlbumIsPlaying => _playback.State != PlaybackState.Stopped && _playback.Current is { } c && _shown.Any(t => PlaybackController.Same(t, c));

    private void UpdateAlbumPlay() =>
        AlbumPlayButton.Content = AlbumIsPlaying && _playback.State == PlaybackState.Playing ? "Pause" : "Play";

    private void AlbumPlayButton_Click(object sender, RoutedEventArgs e)
    {
        if (AlbumIsPlaying)
            ToggleMusic();
        else if (_shown.Count > 0)
        {
            var list = _shown.ToList();
            if (_discLook is { } look && AlbumBack.Visibility == Visibility.Visible)
                RunAsync(() => PlayDiscAsync(list, look)); // off the shelf and onto the machine
            else
                RunAsync(() => _playback.PlayFromAsync(list, 0));
        }
    }

    private void AlbumShuffleButton_Click(object sender, RoutedEventArgs e)
    {
        if (_shown.Count > 0)
            PlayList(_shown.ToList(), shuffle: true);
    }

    private const int NarrowWidth = 1280;
    private double GroupWidth => ActualWidth < NarrowWidth ? 190 : 240;

    /// <summary>In a small window the side columns give the song list room for its titles.</summary>
    private void Window_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        var narrow = e.NewSize.Width < NarrowWidth;
        ApplyRightWidth();
        if (GroupColumn.Width.IsAbsolute && GroupColumn.Width.Value > 0)
            GroupColumn.Width = new GridLength(narrow ? 190 : 240);
        AlbumArt.Width = AlbumArt.Height = narrow ? 96 : 132;
        // near the smallest window the song's column gives its room to the seek bar
        MiniTitleColumn.Width = new GridLength(e.NewSize.Width < 1100 ? 180 : 240);
        MiniBadge.MaxWidth = e.NewSize.Width < 1100 ? 0 : double.PositiveInfinity; // the card above has the format too
    }

    /// <summary>The now-playing column: narrower in a small window, unless it is showing a machine and there is room for it.</summary>
    private void ApplyRightWidth()
    {
        NowPane.Width = ActualWidth >= (Look == AnalogLook.Cover ? NarrowWidth : 1100) ? 320 : 260;
        ApplyBarExtras();
    }

    /// <summary>Like, dislike, favorite and full player on the bar: Complex only, not while the full player shows them under
    /// the disc, and not in a small window, where the seek bar needs the room (the song's menu has them).</summary>
    private void ApplyBarExtras() =>
        BarExtras.Visibility = ThemeManager.Profile.Effects && !_full && ActualWidth >= NarrowWidth ? Visibility.Visible : Visibility.Collapsed;

    private void AlbumQueueButton_Click(object sender, RoutedEventArgs e)
    {
        foreach (var t in _shown.ToList())
            _playback.Enqueue(t);
    }

    // the header of an album, artist or genre offers what a right-click on it does; a playlist keeps its own menu
    private void AlbumMoreButton_Click(object sender, RoutedEventArgs e)
    {
        if (_section != Section.Playlists && SelectedGroup is { } group)
            _ = ShowGroupMenuAsync(group, AlbumMoreButton);
        else
            OpenMenu(AlbumMoreButton);
    }

    private bool IsStillPlaying(Track track) => _playback.Current is { } c && PlaybackController.Same(c, track) && ThemeManager.Profile.Effects;
}
