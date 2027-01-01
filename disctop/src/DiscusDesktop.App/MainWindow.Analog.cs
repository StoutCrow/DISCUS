using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using DiscusDesktop.Core;

namespace DiscusDesktop.App;

// Analog mode: a turntable, CD player or tape deck in place of the cover, small in the panel and large as the big player.
// The large one is also what full screen shows, with Analog mode off too (then it is the plain player).
public partial class MainWindow
{
    private readonly AnalogDeck _smallDeck = new() { Small = true, Visibility = Visibility.Collapsed };
    private readonly TranslateTransform _machineShift = new();
    private readonly float[] _heard = new float[1024];
    private readonly StageLog _machineLog = new();
    private readonly SpinInertia _analogInertia = new();
    private Grid? _machineLayer;
    private AnalogPlayer? _machine;
    private DispatcherTimer? _machineTick;
    private bool _machineOpen, _machineLyricsWas, _framing;
    private Track? _machineCoverFor;
    private Track? _lastAnalogTrack;
    private ImageSource? _machineCover;
    private TimeSpan _lastFrame;
    private bool _lastDeckPlaying;
    private bool _lastDeckStopped = true;

    /// <summary>What plays now: Cover while Analog mode is off or in Simple mode.</summary>
    private static AnalogLook Look => ThemeManager.Profile.Effects && App.Settings.AnalogMode ? LastLook : AnalogLook.Cover;

    internal static AnalogLook LastLook =>
        Enum.TryParse<AnalogLook>(App.Settings.StandbyLook, ignoreCase: true, out var look) && look != AnalogLook.Cover ? look : AnalogLook.Vinyl;

    private void InitAnalog()
    {
        ((Grid)CoverClip.Parent).Children.Add(_smallDeck);
        AnalogOn.Checked += (_, _) => SwitchAnalog(true);
        AnalogOn.Unchecked += (_, _) => SwitchAnalog(false);
        Activated += (_, _) => ApplyFrames();
        Deactivated += (_, _) => ApplyFrames();
        IsVisibleChanged += (_, _) => ApplyFrames();
        StateChanged += (_, _) => ApplyFrames();
        Closed += (_, _) => (_machineOpen, _smallDeck.Visibility) = (false, Visibility.Collapsed);
    }

    private static string MachineName(AnalogLook look) => look == AnalogLook.Cd ? "CD" : look.ToString();

    private void AnalogMachineButton_Click(object sender, RoutedEventArgs e)
    {
        var items = new List<(string, Action)>
        {
            (MachineName(AnalogLook.Vinyl) + (Look == AnalogLook.Vinyl ? "  \u2713" : ""), () => SetLook(AnalogLook.Vinyl)),
            (MachineName(AnalogLook.Cd) + (Look == AnalogLook.Cd ? "  \u2713" : ""), () => SetLook(AnalogLook.Cd)),
            (MachineName(AnalogLook.Cassette) + (Look == AnalogLook.Cassette ? "  \u2713" : ""), () => SetLook(AnalogLook.Cassette)),
            ("Match song era" + (App.Settings.EraDependentAnalog ? "  \u2713" : ""), ToggleEraDependentAnalog),
        };
        ShowMenu(AnalogMachineButton, items);
    }

    private void ToggleEraDependentAnalog()
    {
        App.Settings.EraDependentAnalog = !App.Settings.EraDependentAnalog;
        if (App.SaveSettings() is { } error)
            ConnectionStatus.Text = error;
        if (App.Settings.EraDependentAnalog && ThemeManager.Profile.Effects && App.Settings.AnalogMode && _playback.Current is { } track)
            ApplyEraLook(track, animateSwap: true);
    }

    private bool ApplyEraLook(Track track, bool animateSwap)
    {
        var isMixtape = _tapeOn is not null && TapeAt(default) is not null;
        var era = EraAnalog.Resolve(track.Year > 0 ? track.Year : null, isMixtape);
        if (era.Look == Look)
            return false;
        SetLook(era.Look);
        if (animateSwap && Motion.ShouldAnimate(this))
        {
            var dir = _lastSwitchDirection == TrackSwitchDirection.Backward ? -1 : 1;
            if (_smallDeck.Visibility == Visibility.Visible)
                Motion.Enter(_smallDeck, fromX: dir * 16, fromY: 0, ms: 240);
            if (_machineOpen && _machine is not null)
                Motion.Enter(_machine.Deck, fromX: dir * 24, fromY: 0, ms: 260);
        }
        return true;
    }

    private void SwitchAnalog(bool on)
    {
        if (on != App.Settings.AnalogMode)
            SetLook(on ? LastLook : AnalogLook.Cover);
    }

    /// <summary>Cover turns Analog mode off; the machine last used is kept for when it is turned on again.</summary>
    internal void SetLook(AnalogLook look)
    {
        App.Settings.AnalogMode = look != AnalogLook.Cover;
        if (look != AnalogLook.Cover)
            App.Settings.StandbyLook = look.ToString().ToLowerInvariant();
        if (App.SaveSettings() is { } error)
            ConnectionStatus.Text = error;
        if (!ThemeManager.Profile.Effects && look != AnalogLook.Cover)
            ComplexMode.IsChecked = true; // Analog decks are gated behind Complex mode
        else
            ApplyAnalog();
        if (_full && ThemeManager.Profile.Effects && App.Settings.AnalogMode)
            OpenMachine(); // Complex's own big player gives way to the machine
    }

    /// <summary>Puts the chosen look in the panel and the big player. Also after a change of mode or of the settings.</summary>
    internal void ApplyAnalog()
    {
        var on = Look != AnalogLook.Cover;
        NowSwitch.Visibility = ThemeManager.Profile.Effects ? Visibility.Visible : Visibility.Collapsed;
        AnalogOn.IsChecked = on;
        AnalogMachineButton.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        var machineName = $"Machine: {MachineName(Look)}";
        AnalogMachineButton.ToolTip = machineName;
        System.Windows.Automation.AutomationProperties.SetName(AnalogMachineButton, machineName);

        _smallDeck.Look = Look;
        _smallDeck.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        if (!on)
            _smallDeck.Release();
        CoverClip.Visibility = on ? Visibility.Hidden : Visibility.Visible;
        CoverRings.OpacityMask = CoverGlow.OpacityMask = on ? Brushes.Transparent : null; // a mask: the stage sets their opacity itself
        if (on)
        {
            CoverScale.ScaleX = CoverScale.ScaleY = 1;
            CoverHost.Background = Brushes.Transparent; // still there for the mouse
        }
        else if (ThemeManager.Profile.Effects)
            CoverHost.Background = null; // the disc's hole shows the backdrop
        else
            CoverHost.SetResourceReference(Border.BackgroundProperty, "CoverPlaceholderBg");

        if (_machine is { } machine)
        {
            machine.Look = Look;
            machine.Glow = !App.Settings.ReducedEffects;
            var s = App.Settings;
            machine.Lines = _screen ? new(s.StandbyClock, s.ScreenDetails, s.ScreenLyrics, s.ScreenQuality, s.ScreenNext) : new();
            if (_machineOpen)
                RebuildLyrics(); // in the display's colours
        }
        UpdateAnalog();
        ApplyFrames();
        ApplyRightWidth();
        FitCover();
    }

    /// <summary>A disc taken off the shelf: the album from its first song, on that machine, full window.</summary>
    internal async Task PlayDiscAsync(IReadOnlyList<Track> songs, AnalogLook look, int start = 0)
    {
        _playback.Shuffle = App.Settings.Shuffle = false;
        SavePlayModes();
        await _playback.PlayFromAsync(songs, start);
        SetLook(look);
        OpenMachine();
    }

    // ---- the big player ----

    private void OpenMachine()
    {
        if (_machineOpen || _playback.Current is null)
            return;
        if (_full)
            CloseFullPlayer(animate: false);
        if (_machine is null)
            BuildMachine();
        _machineOpen = true;
        _machineLyricsWas = LyricsTab.IsChecked == true;
        PanelViews.Children.Remove(LyricsView);
        _machine!.LyricsPlace.Child = LyricsView;
        LyricsList.ItemContainerStyle = (Style)FindResource("LyricDisplayItem");
        LyricsView.Visibility = Visibility.Visible;
        LyricsTab.IsChecked = true; // what keeps the lyrics running
        EnsureLyrics(_playback.Current);
        ApplyAnalog();
        _machineLayer!.Visibility = Visibility.Visible;
        CoverTheRest();
        _machineTick!.Start();
        _machineLayer.Focus();
    }

    private void CloseMachine()
    {
        if (!_machineOpen)
            return;
        LeaveScreen(close: false);
        _machineOpen = false;
        _machineTick!.Stop();
        _machineLayer!.Visibility = Visibility.Collapsed;
        CoverTheRest();
        _machine!.LyricsPlace.Child = null;
        PanelViews.Children.Add(LyricsView);
        LyricsList.ItemContainerStyle = (Style)FindResource("LyricItem");
        (_machineLyricsWas ? LyricsTab : QueueTab).IsChecked = true;
        ApplyRightPanel();
        RebuildLyrics();
        ApplyFrames();
    }

    /// <summary>The lines are built again at the size and in the colours of where they are now.</summary>
    private void RebuildLyrics()
    {
        LyricsList.ItemsSource = null;
        LyricsList.ItemsSource = _lyricRows;
        _stage?.LyricsChanged();
        DressLyrics(); // Simple: the size and colours of the new place
    }

    private void BuildMachine()
    {
        var player = _machine = new AnalogPlayer { RenderTransform = _machineShift };
        player.LookPicked += SetLook;
        // Simple dresses the list only when asked: again when the window, and so the display, changes size
        player.LyricsPlace.SizeChanged += (_, _) => Dispatcher.BeginInvoke(DressLyrics);
        player.Switched += on => SetLook(on ? LastLook : AnalogLook.Cover);
        player.Previous += () => RunAsync(PreviousAsync);
        player.PlayPause += ToggleMusic;
        player.Next += () => RunAsync(_playback.NextAsync);
        player.ExitFullScreen += () => LeaveScreen();
        player.VolumePicked += v => VolumeSlider.Value = v;
        player.Seek += part =>
        {
            _playback.Seek(_playback.Duration * part);
            UpdateProgress();
        };
        VolumeSlider.ValueChanged += (_, e) => player.SetVolume(e.NewValue);

        var close = new Button
        {
            Content = "\uE70D", Style = (Style)FindResource("IconBtn"), Foreground = Brushes.White, Margin = new Thickness(12),
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, ToolTip = "Close the big player (Esc)",
        };
        System.Windows.Automation.AutomationProperties.SetName(close, "Close the big player");
        close.Click += (_, _) => CloseMachine();
        _machineClose = close;

        _machineLayer = new Grid
        {
            Background = new SolidColorBrush(Color.FromRgb(0x07, 0x07, 0x08)), Focusable = true, FocusVisualStyle = null, Visibility = Visibility.Collapsed,
            Children = { player, _roomLight, close },
        };
        ShowRoomLight();
        KeyboardNavigation.SetTabNavigation(_machineLayer, KeyboardNavigationMode.Cycle);
        Grid.SetColumnSpan(_machineLayer, 2);
        Grid.SetRowSpan(_machineLayer, 3);
        _machineLayer.PreviewMouseMove += (_, e) => PointerMoved(e.GetPosition(_machineLayer));
        var root = (Grid)Stage.Parent;
        root.Children.Insert(root.Children.IndexOf(FlickDrop), _machineLayer);

        _machineTick = new() { Interval = TimeSpan.FromMilliseconds(500) };
        _machineTick.Tick += (_, _) => TickMachine();
    }

    private Button? _machineClose;
    private readonly System.Windows.Shapes.Rectangle _roomLight = new() { IsHitTestVisible = false };
    private int _roomLightHour = -1;

    /// <summary>Light falling from the upper left, as the hour has it (<see cref="RoomLight"/>).</summary>
    private void ShowRoomLight()
    {
        var hour = DateTime.Now.Hour;
        if (hour == _roomLightHour)
            return;
        _roomLightHour = hour;
        var (r, g, b, strength) = RoomLight.At(hour);
        _roomLight.Fill = new RadialGradientBrush
        {
            Center = new Point(0.15, 0), GradientOrigin = new Point(0.15, 0), RadiusX = 1.1, RadiusY = 1.2,
            GradientStops = [new GradientStop(Color.FromArgb(strength, r, g, b), 0), new GradientStop(Color.FromArgb(0, r, g, b), 1)],
        };
    }

    /// <summary>What lies behind the big player is not drawn, so it costs nothing.</summary>
    private void CoverTheRest()
    {
        foreach (UIElement part in ((Grid)Stage.Parent).Children)
            if (part == _machineLayer)
                part.Opacity = _visualsCover ? 0 : 1;
            else if (part != FlickDrop && part != _find && part != _visualLayer && !(_visualsCover && part == MiniPlayer))
                part.Opacity = _visualsCover || _machineOpen && (_screen || part != Stage && Grid.GetRow(part) < 3) ? 0 : 1;
    }

    // ---- what they show ----

    /// <summary>The song, its cover and the keys. The cover for the big player is larger than the panel's, so it is loaded for it.</summary>
    private void UpdateAnalog()
    {
        var track = _playback.Current;
        var trackChanged = track is null
            ? _lastAnalogTrack is not null
            : _lastAnalogTrack is null || !PlaybackController.Same(_lastAnalogTrack, track);
        _lastAnalogTrack = track;

        if (trackChanged && track is not null)
        {
            var switchedEra = App.Settings.EraDependentAnalog && ThemeManager.Profile.Effects && App.Settings.AnalogMode && ApplyEraLook(track, animateSwap: true);
            if (switchedEra)
                return; // SetLook -> ApplyAnalog -> UpdateAnalog already updated the new deck
            var dir = _lastSwitchDirection == TrackSwitchDirection.Backward ? -1 : 1;
            if (_smallDeck.Visibility == Visibility.Visible)
                _smallDeck.NotifyTrackSwitch(dir);
            if (_machineOpen && _machine is not null)
                _machine.Deck.NotifyTrackSwitch(dir);
        }

        var accent = CoverImage.Source is System.Windows.Media.Imaging.BitmapSource shown && CoverCache.AccentOf(shown) is var (r, g, b)
            ? Color.FromRgb(r, g, b) : Color.FromRgb(0x5F, 0x5E, 0x5A);
        var tape = TapeLabel();
        if (_smallDeck.Visibility == Visibility.Visible)
            _smallDeck.SetSong(CoverImage.Source, tape?.Shell ?? accent, tape?.Name ?? track?.Title ?? "", tape?.Side ?? track?.Artist ?? "");
        if (_machineOpen && _machine is { } machine)
        {
            if (track is not null && (_machineCoverFor is null || !PlaybackController.Same(_machineCoverFor, track)))
            {
                (_machineCoverFor, _machineCover) = (track, null);
                _ = LoadMachineCoverAsync(track);
            }
            machine.Tape = tape;
            machine.SetSong(track, _machineCover ?? CoverImage.Source, accent, NowBadgeText.Text, NextUp, _playback.Index, _playback.Queue.Count);
            machine.SetPlaying(_playback.State == PlaybackState.Playing);
            machine.SetVolume(VolumeSlider.Value);
        }
        UpdateAnalogPosition();
        UpdateVisuals();
    }

    private async Task LoadMachineCoverAsync(Track track)
    {
        var image = await CoverCache.LargeAsync(track, 1000);
        if (_machineCoverFor != track || image is null)
            return;
        _machineCover = image;
        UpdateAnalog();
    }

    private void UpdateAnalogPosition()
    {
        var seconds = SongSeconds();
        var (position, duration) = (_draggingSeek ? TimeSpan.FromSeconds(seconds) : _playback.Position, _playback.Duration);
        var wound = Look == AnalogLook.Cassette ? TapeAt(position)?.Progress : null; // a mixtape winds over its side
        if (_smallDeck.Visibility == Visibility.Visible)
        {
            _smallDeck.Progress = wound ?? AnalogDecks.Progress(position, duration);
            if (!_framing)
                _smallDeck.At(seconds);
        }
        if (_machineOpen && _machine is { } machine)
        {
            machine.SetPosition(position, duration);
            machine.Deck.Progress = wound ?? machine.Deck.Progress;
            if (!_framing)
                machine.Deck.At(seconds);
        }
    }

    // ---- turning ----

    /// <summary>Turns on every refresh of the screen, as the player's own disc does, but only while music plays where it can be seen.</summary>
    private void ApplyFrames()
    {
        var analog = Look != AnalogLook.Cover;
        var playing = _playback.State == PlaybackState.Playing;
        var stopped = _playback.State == PlaybackState.Stopped || _playback.Current is null;
        if (_lastDeckPlaying != playing || _lastDeckStopped != stopped)
        {
            (_lastDeckPlaying, _lastDeckStopped) = (playing, stopped);
            _smallDeck.SetPlaybackState(playing, stopped);
            _machine?.Deck.SetPlaybackState(playing, stopped);
        }
        var coasting = !playing && Motion.ShouldAnimate(this) && _analogInertia.IsCoasting;
        var on = analog && !_visualsOpen && (playing || coasting) && IsVisible && WindowState != WindowState.Minimized && SystemParameters.ClientAreaAnimation;
        AudioLevels.Enabled = ThemeManager.Profile.Effects || _visualsOpen || on && _machineOpen && Look == AnalogLook.Cassette;
        if (on == _framing)
            return;
        _framing = on;
        _lastFrame = default;
        if (on)
            CompositionTarget.Rendering += OnMachineFrame;
        else
            CompositionTarget.Rendering -= OnMachineFrame;
    }

    private void OnMachineFrame(object? sender, EventArgs e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime;
        if (now == _lastFrame)
            return; // WPF can raise it twice for one frame
        var gap = _lastFrame == default ? 0 : (now - _lastFrame).TotalSeconds;
        _lastFrame = now;
        var playing = _playback.State == PlaybackState.Playing;
        var spunSeconds = Motion.ShouldAnimate(this)
            ? _analogInertia.Step(gap > 0 ? gap : 1.0 / 60, playing, SongSeconds(), _player.Speed)
            : SongSeconds();
        _machineLog.Frame(gap, () => $"machine={Look} big={_machineOpen} full={_screen}");
        if (_machineOpen)
        {
            var deck = _machine!.Deck;
            deck.At(spunSeconds);
            if (Look == AnalogLook.Cassette)
            {
                var (level, peak) = Loudness();
                deck.SetLevels(playing ? level : 0, playing ? peak : 0, gap);
            }
        }
        else if (_smallDeck.IsVisible)
            _smallDeck.At(spunSeconds);

        if (!playing && !_analogInertia.IsCoasting)
            ApplyFrames();
    }

    /// <summary>The sound now, from 0 (40 dB under full) to 1: how loud it is, and its highest point.</summary>
    private (double Level, double Peak) Loudness()
    {
        AudioLevels.Snapshot(_heard);
        double sum = 0, top = 0;
        foreach (var v in _heard)
        {
            sum += v * v;
            top = Math.Max(top, Math.Abs(v));
        }
        return (Part(Math.Sqrt(sum / _heard.Length) * 1.6), Part(top));

        static double Part(double v) => v <= 0.01 ? 0 : Math.Min(1, 1 + Math.Log10(v) / 2);
    }
}
