using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using DiscusDesktop.Core;

namespace DiscusDesktop.App;

// Complex mode's full player: it slides up over the page, takes the disc and the lyrics with it, and has its own round buttons
// (lyrics, visualizer, full screen, hide controls). The bar at the bottom stays as its controls.
public partial class MainWindow
{
    private const double AutoCycleSeconds = 20;

    private bool _full, _controlsHidden, _fullLyrics = true, _lyricsWasChecked, _turntableWallClosingHooked;
    private int _slide;
    private (WindowStyle Style, ResizeMode Resize, WindowState State)? _beforeFullScreen;
    private System.Windows.Threading.DispatcherTimer? _cycle;
    private TurntableWallWindow? _turntableWall;
    private Button? _concertButton;
    private DiaryEvent? _concertMatch;

    private void OpenFullPlayer_Click(object sender, RoutedEventArgs e) => OpenFullPlayer();

    private void MiniCover_MouseLeftButtonUp(object sender, MouseButtonEventArgs e) => OpenFullPlayer();

    private void OpenFullPlayer()
    {
        if (AirActive)
            return; // it is made for a song
        CloseVisuals();
        if (App.Settings.AnalogMode)
            OpenMachine();
        if (_full || _machineOpen || !ThemeManager.Profile.Effects || _playback.Queue.Count == 0)
            return;
        _full = true;
        _lyricsWasChecked = LyricsTab.IsChecked == true;

        RightPanel.Children.Remove(NowCard);
        FullNow.Children.Add(NowCard);
        PanelViews.Children.Remove(LyricsView);
        FullLyrics.Children.Add(LyricsView);
        NowCard.Margin = new Thickness(0);
        NowExtra.Visibility = Visibility.Visible;
        NowSong.HorizontalAlignment = HorizontalAlignment.Center;
        // the title centres under the disc: the Analog switch beside it pushed it off the middle (View has Analog)
        NowSwitch.Visibility = Visibility.Collapsed;
        ApplyBarExtras(); // like, dislike and favorite are under the disc already

        UnfoldLyrics();
        FullPlayer.Visibility = Visibility.Visible;
        ApplyFullLayout();
        UpdateUpNext();
        UpdateConcertIndicator();
        _stage?.BeginDiscMorph();
        Slide(open: true);
        FullCollapseButton.Focus();
    }

    private void CloseFullPlayer(bool animate = true)
    {
        CloseVisuals(animate);
        CloseMachine();
        if (!_full)
            return;
        _full = false;
        ShowControls(true);
        SideBar.Visibility = PageHeader.Visibility = PageTabs.Visibility = PageContent.Visibility = Visibility.Visible;
        ApplyPages(); // a page that was open stays in front of the library
        if (animate)
            Slide(open: false);
        else
            PutBack();
    }

    private void Slide(bool open)
    {
        var token = ++_slide;
        FullPlayer.SetResourceReference(Panel.BackgroundProperty, "BackdropBrush"); // opaque while it moves over the page
        var height = Math.Max(1, ActualHeight);
        var time = Motion.ShouldAnimate(this) ? TimeSpan.FromMilliseconds(240) : TimeSpan.Zero;
        var slide = new DoubleAnimation(open ? height : 0, open ? 0 : height, time)
        {
            EasingFunction = open ? Motion.QuintOut : Motion.CubicInOut,
        };
        Timeline.SetDesiredFrameRate(slide, 60);
        if (time > TimeSpan.Zero)
            Motion.CacheDuring(FullPlayer, slide);
        slide.Completed += (_, _) =>
        {
            if (token != _slide)
                return;
            if (!open)
            {
                PutBack();
                return;
            }
            SideBar.Visibility = PageHeader.Visibility = PageTabs.Visibility = PageContent.Visibility = NowPane.Visibility = Visibility.Hidden;
            if (_shownPage is not null)
                PageLayer.Visibility = Visibility.Hidden; // Home must not show through; ApplyPages brings it back
            FullPlayer.Background = Brushes.Transparent; // the visualizer shows through
        };
        FullSlide.BeginAnimation(TranslateTransform.YProperty, slide);
    }

    /// <summary>The disc and the lyrics go back to the right-hand panel.</summary>
    private void PutBack()
    {
        _slide++;
        FullPlayer.Visibility = Visibility.Collapsed;
        FullSlide.BeginAnimation(TranslateTransform.YProperty, null);
        if (NowCard.Parent != FullNow)
            return;
        FullNow.Children.Remove(NowCard);
        RightPanel.Children.Insert(0, NowCard);
        NowExtra.Visibility = Visibility.Collapsed;
        NowSong.ClearValue(HorizontalAlignmentProperty);
        NowSwitch.Visibility = ThemeManager.Profile.Effects ? Visibility.Visible : Visibility.Collapsed;
        ApplyBarExtras();
        FullLyrics.Children.Remove(LyricsView);
        PanelViews.Children.Add(LyricsView);
        NowCard.ClearValue(MarginProperty);
        NowCard.Margin = new Thickness(0, 0, 8, 12);
        CoverHost.SetResourceReference(WidthProperty, "CoverSize");
        CoverHost.SetResourceReference(HeightProperty, "CoverSize");
        (_lyricsWasChecked ? LyricsTab : QueueTab).IsChecked = true;
        ApplyRightPanel();
        LyricsList.ItemsSource = null; // rebuilt at the panel's text size
        LyricsList.ItemsSource = _lyricRows;
        _stage?.LyricsChanged();
    }

    /// <summary>Disc on the left, lyrics on the right (or the disc alone in the middle).</summary>
    private void ApplyFullLayout()
    {
        NowCard.Visibility = Visibility.Visible;
        LyricsView.Visibility = _fullLyrics ? Visibility.Visible : Visibility.Collapsed;
        QueueView.Visibility = ClearQueueButton.Visibility = Visibility.Visible;
        (_fullLyrics ? LyricsTab : QueueTab).IsChecked = true;
        LyricsButton.Opacity = _fullLyrics ? 1 : 0.55;
        AutomationProperties.SetName(LyricsButton, _fullLyrics ? "Hide lyrics" : "Show lyrics");
        Grid.SetColumnSpan(FullLeft, _fullLyrics ? 1 : 2);
        FullLyrics.Visibility = _fullLyrics ? Visibility.Visible : Visibility.Collapsed;
        if (_fullLyrics)
            EnsureLyrics(_playback.Current);
        FitFullCover();
        LyricsList.ItemsSource = null; // rebuilt at this size
        LyricsList.ItemsSource = _lyricRows;
        _stage?.LyricsChanged();
    }

    private void FitFullCover()
    {
        if (!_full)
            return;
        var height = FullPlayer.ActualHeight > 0 ? FullPlayer.ActualHeight : ActualHeight - 130;
        var width = (FullPlayer.ActualWidth > 0 ? FullPlayer.ActualWidth : ActualWidth) * 0.4;
        CoverHost.Width = CoverHost.Height = Math.Clamp(Math.Min(height - 315, width - 40), 120, 460);
    }

    private void FullPlayer_SizeChanged(object sender, SizeChangedEventArgs e) => FitFullCover();

    /// <summary>What Next would play, also under repeat-one.</summary>
    private Track? NextUp => _playback.Repeat != RepeatMode.One ? _playback.UpNext
        : _playback.Index >= 0 && _playback.Index + 1 < _playback.Queue.Count ? _playback.Queue[_playback.Index + 1] : null;

    private void UpdateUpNext()
    {
        var next = NextUp;
        UpNextCard.Visibility = next is null ? Visibility.Collapsed : Visibility.Visible;
        UpNextCard.DataContext = next;
        UpdateConcertIndicator();
    }

    private Canvas? _beams;
    private bool _unfolds;

    // called when the full player opens; the lyrics unfold each time they come into view
    private void UnfoldLyrics()
    {
        if (_unfolds)
            return;
        _unfolds = true;
        LyricsView.IsVisibleChanged += (_, _) =>
        {
            if (!_full || !LyricsView.IsVisible || !Motion.ShouldAnimate(this))
                return;
            var fold = new ScaleTransform(1, 0.05);
            (LyricsView.RenderTransform, LyricsView.RenderTransformOrigin) = (fold, new Point(0.5, 0));
            var open = new System.Windows.Media.Animation.DoubleAnimationUsingKeyFrames();
            foreach (var (at, value) in new[] { (0, 0.04), (200, 0.36), (300, 0.34), (500, 0.7), (600, 0.68), (820, 1.03), (940, 1.0) })
                open.KeyFrames.Add(new System.Windows.Media.Animation.EasingDoubleKeyFrame(value, TimeSpan.FromMilliseconds(at), Motion.CubicOut));
            open.Completed += (_, _) => LyricsView.RenderTransform = Transform.Identity;
            fold.BeginAnimation(ScaleTransform.ScaleYProperty, open);
        };
    }

    private StackPanel? _remembered;
    private WrapPanel? _memories;
    private TextBlock? _note;
    private string _memoriesOf = "";

    private StackPanel Remembered
    {
        get
        {
            if (_remembered is null)
            {
                // along the top right: under the song it was behind "Up next"
                _remembered = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 14, 96, 0), MaxWidth = 380 };
                _memories = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
                _note = new TextBlock { TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Right, FontStyle = FontStyles.Italic, FontSize = 14, Margin = new Thickness(0, 8, 4, 0), Visibility = Visibility.Collapsed };
                _remembered.Children.Add(_memories);
                _remembered.Children.Add(_note);
                FullPlayer.Children.Add(_remembered);
            }
            return _remembered;
        }
    }

    // what is linked to the song, or to a concert it was played at, and what was written about it
    private void UpdateMemories()
    {
        var song = _playback.Current;
        List<MediaLink> links = [];
        var note = "";
        if (song is not null)
        {
            var key = MediaLinks.SongKey(song.Title, song.Artist);
            note = Links.NoteOn(key);
            links.AddRange(Links.For(MediaLink.Song, key));
            foreach (var concert in Diary.FindConcertsForSong(song.Title, song.Artist))
                links.AddRange(Links.For(MediaLink.Concert, concert.Id));
            links = [.. links.DistinctBy(l => l.Asset).Take(5)];
        }
        var now = note + "\n" + string.Join("\n", links.Select(l => l.Asset));
        if (now == _memoriesOf)
            return;
        _memoriesOf = now;
        var shown = Remembered;
        _note!.Text = note;
        _note.Visibility = note.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _memories!.Children.Clear();
        foreach (var link in links)
        {
            var image = new System.Windows.Controls.Image { Stretch = Stretch.UniformToFill };
            var face = new Grid();
            face.Children.Add(image);
            if (link.Video)
                face.Children.Add(new TextBlock { Text = "\u25B6", Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
            var tile = new Button
            {
                Content = face, Width = 56, Height = 56, Padding = new Thickness(0), Margin = new Thickness(3), ToolTip = link.Name, ClipToBounds = true,
                HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch,
            };
            tile.SetResourceReference(StyleProperty, "Btn");
            System.Windows.Automation.AutomationProperties.SetName(tile, link.Name);
            tile.Click += (_, _) =>
            {
                CloseFullPlayer();
                if (_playback.Current is { } playing)
                    ShowSongPhotos(playing);
            };
            _memories.Children.Add(tile);
            _ = Fill(image, link.Asset);
        }
        Motion.Enter(shown, fromY: 12, ms: 260);

        static async Task Fill(System.Windows.Controls.Image image, string asset)
        {
            image.Source = await PhotosWindow.Picture(asset, large: false);
            if (image.Parent is Grid face)
                Moments.Develop(face);
        }
    }

    // the concert the song was played at: what, where, and where in the night it came
    private void UpdateConcertIndicator()
    {
        UpdateMemories();
        var current = _playback.Current;
        _concertMatch = current is null ? null : Diary.FindConcertsForSong(current.Title, current.Artist).FirstOrDefault();
        if (_concertMatch is not null && _beams is null)
            FullPlayer.Children.Insert(0, _beams = Moments.Stage(() => _playback.State == DiscusDesktop.Core.PlaybackState.Playing ? Loudness().Level : 0));
        if (_beams is not null)
        {
            Grid.SetColumnSpan(_beams, Math.Max(1, FullPlayer.ColumnDefinitions.Count));
            _beams.Visibility = _concertMatch is null ? Visibility.Collapsed : Visibility.Visible;
        }
        if (_concertMatch is null)
        {
            if (_concertButton is not null)
                _concertButton.Visibility = Visibility.Collapsed;
            return;
        }
        if (_concertButton is null)
        {
            _concertButton = new Button { Margin = new Thickness(3, 8, 3, 0), HorizontalAlignment = HorizontalAlignment.Right, Padding = new Thickness(12, 8, 12, 8), Cursor = Cursors.Hand };
            _concertButton.SetResourceReference(StyleProperty, "Btn");
            _concertButton.Click += ConcertButton_Click;
            Remembered.Children.Add(_concertButton);
        }
        var info = _concertMatch.Info;
        var at = _concertMatch.Songs.ToList().FindIndex(s => string.Equals(s.Title?.Trim(), current!.Title.Trim(), StringComparison.OrdinalIgnoreCase));
        var words = new StackPanel();
        words.Children.Add(new TextBlock { Text = _concertMatch.Name, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        foreach (var line in new[]
        {
            string.Join(" \u00B7 ", new[] { info.Date, info.Venue, info.City }.Where(s => !string.IsNullOrWhiteSpace(s))),
            at >= 0 ? $"Song {at + 1} of {_concertMatch.Songs.Count} that night" : "From your setlist",
        }.Where(l => l.Length > 0))
            words.Children.Add(new TextBlock { Text = line, FontSize = 12, Opacity = 0.75, TextTrimming = TextTrimming.CharacterEllipsis });
        _concertButton.Content = words;
        System.Windows.Automation.AutomationProperties.SetName(_concertButton, $"From your {_concertMatch.Name} setlist");
        _concertButton.Visibility = Visibility.Visible;
    }
    private async void ConcertButton_Click(object sender, RoutedEventArgs e)
    {
        if (_concertMatch is not { } match)
            return;
        await Moments.TearTicket(this.Content as FrameworkElement ?? NowExtra, match.Name,
            string.Join(" \u00B7 ", new[] { match.Info.Date, match.Info.Venue, match.Info.City }.Where(s => !string.IsNullOrWhiteSpace(s))));
        CloseFullPlayer(animate: false);
        var diary = _pages.Find(p => p.Source is DiaryWindow)?.Source as DiaryWindow ?? new DiaryWindow(this);
        ShowPage(diary);
        diary.Open(match.Id);
    }

    internal void OpenTurntableWall()
    {
        if (_turntableWall is not null)
        {
            if (_turntableWall.WindowState == WindowState.Minimized)
                _turntableWall.WindowState = WindowState.Maximized;
            _turntableWall.Activate();
            return;
        }
        if (!_turntableWallClosingHooked)
        {
            _turntableWallClosingHooked = true;
            Closing += (_, e) =>
            {
                if (!e.Cancel)
                    _turntableWall?.Close();
            };
        }
        _turntableWall = new TurntableWallWindow(this);
        _turntableWall.Closed += (_, _) => _turntableWall = null;
        _turntableWall.Show();
    }

    internal (Track? Track, PlaybackState State, TimeSpan Position, TimeSpan Duration, ImageSource? Cover, string? Lyric) TurntableWallState()
    {
        string? lyric = null;
        if (_lyrics is { Synced: true } lyrics && _playback.State != PlaybackState.Stopped)
        {
            var index = LyricLookup.IndexAt(lyrics.Lines, _playback.Position - TimeSpan.FromMilliseconds(App.Settings.Lyrics.OffsetMs));
            if (index >= 0 && index < lyrics.Lines.Count)
                lyric = lyrics.Lines[index].Text;
        }
        return (_playback.Current, _playback.State, _playback.Position, _playback.Duration, CoverImage.Source, lyric);
    }

    private void UpNextCard_Click(object sender, RoutedEventArgs e) => RunAsync(_playback.NextAsync);

    private void CollapseButton_Click(object sender, RoutedEventArgs e) => CloseFullPlayer();

    private void LyricsButton_Click(object sender, RoutedEventArgs e)
    {
        _fullLyrics = !_fullLyrics;
        ApplyFullLayout();
    }

    // ---- hide controls, full screen ----

    private void HideControlsButton_Click(object sender, RoutedEventArgs e) => ShowControls(_controlsHidden);

    private void ShowControls(bool show)
    {
        _controlsHidden = !show;
        FullButtons.Visibility = show ? Visibility.Visible : Visibility.Hidden;
        MiniPlayer.Visibility = show && _playback.Queue.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        HideControlsButton.Content = show ? "\uED1A" : "\uE7B3"; // eye with a line through it, or plain eye
        HideControlsButton.Opacity = show ? 1 : 0.4;
        var name = show ? "Hide controls" : "Show controls";
        AutomationProperties.SetName(HideControlsButton, name);
        HideControlsButton.ToolTip = show ? name : $"{name} (Esc)";
    }

    private void FullScreenButton_Click(object sender, RoutedEventArgs e) => SetFullScreen(_beforeFullScreen is null);

    /// <summary>A borderless window over the whole screen, and back to what it was.</summary>
    private void SetFullScreen(bool on)
    {
        if (on == _beforeFullScreen is not null)
            return;
        if (on)
        {
            _beforeFullScreen = (WindowStyle, ResizeMode, WindowState);
            WindowState = WindowState.Normal; // an already maximised window would keep the taskbar showing
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            WindowState = WindowState.Maximized;
        }
        else
        {
            var (style, resize, state) = _beforeFullScreen!.Value;
            _beforeFullScreen = null;
            WindowState = WindowState.Normal;
            WindowStyle = style;
            ResizeMode = resize;
            WindowState = state;
        }
        FullScreenButton.Content = on ? "\uE73F" : "\uE740";
        AutomationProperties.SetName(FullScreenButton, on ? "Leave full screen" : "Full screen");
        FullScreenButton.ToolTip = on ? "Leave full screen (Esc)" : "Full screen";
    }

    // ---- visualizer ----

    private void VisualizerButton_Click(object sender, RoutedEventArgs e)
    {
        var s = App.Settings;
        var items = new List<(string Text, Action Run)>
        {
            ("     Full-screen visualizer  V", OpenVisuals),
            (Ticked(s.VisualizerOn, "Show behind the player"), () => SaveVisualizer(() => s.VisualizerOn = !s.VisualizerOn)),
        };
        items.AddRange(VisualizerPresets.Available(EffectsReduced).Select(p =>
            (Ticked(s.VisualizerOn && s.Visualizer == p, Visualizer.Name(p)),
                (Action)(() => SaveVisualizer(() => (s.Visualizer, s.VisualizerOn) = (p, true))))));
        items.Add(("Previous preset  [", () => StepPreset(-1)));
        items.Add(("Next preset  ]", () => StepPreset(1)));
        items.Add((Ticked(s.VisualizerAutoCycle, "Auto-cycle presets  \\"), ToggleAutoCycle));
        ShowMenu(VisualizerButton, items);
    }

    private bool EffectsReduced => _stage?.PresetsOff ?? App.Settings.ReducedEffects;

    private static string Ticked(bool on, string text) => (on ? "✓  " : "     ") + text;

    private void StepPreset(int by, bool picked = true)
    {
        SaveVisualizer(() =>
        {
            App.Settings.Visualizer = VisualizerPresets.Step(App.Settings.Visualizer, by, EffectsReduced);
            App.Settings.VisualizerOn = true;
        }, picked);
    }

    private void ToggleAutoCycle()
    {
        SaveVisualizer(() => App.Settings.VisualizerAutoCycle = !App.Settings.VisualizerAutoCycle);
        ApplyAutoCycle();
    }

    private void SaveVisualizer(Action change, bool picked = true)
    {
        change();
        ApplyBehind();
        if (App.Settings.VisualizerOn && picked) // auto-cycle keeps what a slow PC has settled on
            _stage?.ResetPerformanceThrottle();
        if (App.SaveSettings() is { } error)
            ConnectionStatus.Text = error;
    }

    private void ApplyAutoCycle()
    {
        if (_cycle is null)
        {
            _cycle = new() { Interval = TimeSpan.FromSeconds(AutoCycleSeconds) };
            _cycle.Tick += (_, _) =>
            {
                if (App.Settings.VisualizerOn && _playback.State == PlaybackState.Playing && WindowState != WindowState.Minimized)
                    StepPreset(1, picked: false);
            };
        }
        _cycle.IsEnabled = ThemeManager.Profile.Effects && App.Settings.VisualizerAutoCycle;
    }

    /// <summary>[ and ] step through the presets, \ toggles auto-cycle, Esc backs out of hidden controls, full screen and the full
    /// player in that order. Complex only, and never while typing.</summary>
    private bool ComplexKey(Key key)
    {
        if (!ThemeManager.Profile.Effects || TypingInField || Keyboard.Modifiers != ModifierKeys.None)
            return false;
        switch (key)
        {
            case Key.OemOpenBrackets:
                StepPreset(-1);
                return true;
            case Key.OemCloseBrackets:
                StepPreset(1);
                return true;
            case Key.OemPipe or Key.OemBackslash:
                ToggleAutoCycle();
                return true;
            case Key.Escape when _controlsHidden:
                ShowControls(true);
                return true;
            case Key.Escape when _beforeFullScreen is not null:
                SetFullScreen(false);
                return true;
            case Key.Escape when _full:
                CloseFullPlayer();
                return true;
            default:
                return false;
        }
    }

    /// <summary>Everything of the full player that Simple must not keep.</summary>
    private void ApplyFullPlayerMode()
    {
        var effects = ThemeManager.Profile.Effects;
        ApplyBarExtras();
        if (!effects)
        {
            CloseFullPlayer(animate: false);
            SetFullScreen(false);
            }
        ApplyAutoCycle();
    }
}
