using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using DiscusDesktop.Core;

namespace DiscusDesktop.App;

/// <summary>What the stage needs to know about the player, supplied by the window.</summary>
internal sealed class StageHooks
{
    public required Func<bool> Playing { get; init; }
    public required Func<TimeSpan> Position { get; init; }
    public required Func<Lyrics?> Lyrics { get; init; }
    public required Func<bool> LyricsVisible { get; init; }
    public required Func<bool> CoverVisible { get; init; }
    /// <summary>Where the current lyric line sits, as a fraction of the list's height.</summary>
    public required Func<double> LyricsAnchor { get; init; }
    /// <summary>How the lyrics look here, from the Lyrics page in Settings.</summary>
    public required Func<LyricLook> LyricLook { get; init; }
    public required Func<VisualizerPreset?> Preset { get; init; }
    public required Func<CoverStyle> Cover { get; init; }
    /// <summary>The "Reduced effects" setting.</summary>
    /// <summary>Where the song is, smoothed, or under the thumb while it is dragged.</summary>
    public required Func<double> SongSeconds { get; init; }
    public required Func<bool> Reduced { get; init; }
}

/// <summary>Runs the Complex mode: one per-frame loop (CompositionTarget.Rendering, drawing at most 30 times a second) that analyses the audio,
/// paints the live background, gives the cover its colour glow and steers the lyrics. The disc's turn and beat pulse are only
/// transforms, so they move on every screen refresh.
/// Started when the mode is switched on and fully stopped, with everything put back, when it is switched off, the window is
/// minimised, or hidden. When nothing plays it drops to half rate and the backdrop stands still. While frames are slow it turns
/// effects off one at a time, and gives them back once they are fast again (see <see cref="EffectStepper"/>).</summary>
internal sealed class ComplexStage
{
    private static readonly (byte R, byte G, byte B)[] DefaultPalette = [(70, 100, 210), (150, 80, 200), (40, 170, 190), (220, 100, 140)];

    private readonly StageBackground _background;
    private readonly Border _coverHost;
    private readonly Panel _coverClip;
    private readonly FrameworkElement _coverImage;
    private Image? _fallbackCover;
    private Track? _fallbackTrack;
    private bool _fallbackDark;
    private PhysicalMediaKind _fallbackKind;
    private readonly FrameworkElement _rings;
    private readonly FrameworkElement _holeRing;
    private readonly ScaleTransform _scale;
    private readonly RotateTransform _spin = new();
    private readonly RotateTransform _sheenSpin = new();
    private Ellipse? _diffractionSheen;
    private double _swapSettle;
    private readonly StageHooks _hooks;
    private readonly SpectrumAnalyzer _spectrum = new();
    private readonly LyricStage _lyrics;
    private const double GlowReach = 0.13; // how far the glow spreads past the disc, as a share of its size
    private readonly Ellipse _glow;
    private readonly GradientStop[] _glowStops;
    private Color _glowColor;
    private bool _glowColorReady;

    private readonly StageLog _log = new();
    private TimeSpan _lastRaw, _lastUsed;
    private readonly StageEffects _effects = new();
    private readonly SpinInertia _spinInertia = new();
    private double _awake;
    private bool _running, _suspended;
    private double _time, _clock, _round = 1, _playLift, _stageEnergy = 0.35;
    private bool _wasPlaying;

    public ComplexStage(StageBackground background, Border coverHost, Panel coverClip, FrameworkElement coverImage,
        FrameworkElement rings, FrameworkElement holeRing, Ellipse glow, ScaleTransform scale, ListBox lyricsList, StageHooks hooks)
    {
        _background = background;
        _coverHost = coverHost;
        _coverImage = coverImage;
        _coverClip = coverClip;
        _rings = rings;
        _holeRing = holeRing;
        _scale = scale;
        _glow = glow;
        // clear inside (so the hole shows only the backdrop), brightest at the disc's edge, fading smoothly to 0 before the outer edge
        var edge = 0.5 / (0.5 + GlowReach);
        var mid = edge + (1.0 - edge) * 0.50;
        _glowStops =
        [
            new(Colors.Transparent, edge - 0.14),
            new(Colors.Transparent, edge),
            new(Colors.Transparent, mid),
            new(Colors.Transparent, 0.96),
            new(Colors.Transparent, 1),
        ];
        _glow.Fill = new RadialGradientBrush(new GradientStopCollection(_glowStops));
        _hooks = hooks;
        _lyrics = new LyricStage(lyricsList);
    }

    public bool Running => _running;

    /// <summary>The visualizer is off, which only the "Reduced effects" setting does: slow drawing makes it simpler, never takes it away.</summary>
    public bool PresetsOff => _hooks.Reduced();

    /// <summary>Everything at full quality again, for a visualizer that was just picked: each has its own weight.</summary>
    public void ResetPerformanceThrottle()
    {
        _effects.Steps.Reset();
        _awake = 0;
    }

    /// <summary>The cover starts square and turns into the disc (the full player sliding up).</summary>
    public void BeginDiscMorph()
    {
        if (!SystemParameters.ClientAreaAnimation || _hooks.Cover() != CoverStyle.Disc)
            return;
        _round = 0;
        _spin.Angle = 0;
        ShapeDisc();
    }

    public void Start()
    {
        if (_running)
            return;
        _running = true;
        _lastRaw = _lastUsed = default;
        _effects.Steps.Restart();
        _awake = 0;
        _spinInertia.Reset(_hooks.SongSeconds());
        _playLift = _hooks.Playing() ? 0.025 : 0;
        _stageEnergy = _hooks.Playing() ? 1.0 : 0.35;
        _background.Visibility = Visibility.Visible;
        _coverImage.RenderTransformOrigin = new Point(0.5, 0.5);
        _coverImage.RenderTransform = _spin;
        _coverImage.CacheMode = new BitmapCache(VisualTreeHelper.GetDpi(_coverImage).DpiScaleX); // turned as one picture, not redrawn each frame
        EnsureFallbackCover();
        EnsureDiffractionSheen();
        UpdateFallbackVisibility();
        // the square cover becomes a disc: the fill moves inside the clip, so the hole shows the backdrop
        _coverHost.Background = null;
        _coverHost.CacheMode = null;
        _coverHost.ClipToBounds = false;
        _coverClip.SetResourceReference(Panel.BackgroundProperty, "CoverPlaceholderBg");
        _coverHost.SizeChanged += OnCoverSized;
        _rings.Visibility = Visibility.Visible;
        _glow.Visibility = Visibility.Visible;
        _glowColorReady = false;
        ShapeDisc();
        _lyrics.Invalidate();
        if (!_suspended)
            CompositionTarget.Rendering += OnFrame;
    }

    public void Stop()
    {
        if (!_running)
            return;
        _running = false;
        CompositionTarget.Rendering -= OnFrame;
        AudioLevels.Enabled = false;
        _background.Clear();
        _background.Visibility = Visibility.Collapsed;
        _glow.Visibility = Visibility.Collapsed;
        _glowColorReady = false;
        _coverImage.RenderTransform = Transform.Identity;
        _coverImage.CacheMode = null;
        if (_fallbackCover is not null)
        {
            _fallbackCover.RenderTransform = Transform.Identity;
            _fallbackCover.Visibility = Visibility.Collapsed;
        }
        if (_diffractionSheen is not null)
        {
            _diffractionSheen.Visibility = Visibility.Collapsed;
            _sheenSpin.Angle = 0;
        }
        _swapSettle = 0;
        _coverHost.SizeChanged -= OnCoverSized;
        _coverClip.Clip = null;
        _coverClip.ClearValue(Panel.BackgroundProperty);
        _coverHost.SetResourceReference(Border.BackgroundProperty, "CoverPlaceholderBg");
        _rings.Visibility = Visibility.Collapsed;
        _scale.ScaleX = _scale.ScaleY = 1;
        _spin.Angle = 0;
        _lyrics.Reset();
    }

    /// <summary>Pauses all drawing while the window is minimised or hidden (the loop is unhooked, nothing is left running).</summary>
    public void Suspend(bool suspended)
    {
        if (_suspended == suspended)
            return;
        _suspended = suspended;
        if (!_running)
            return;
        if (suspended)
        {
            CompositionTarget.Rendering -= OnFrame;
        }
        else
        {
            _lastRaw = _lastUsed = default;
            _effects.Steps.Restart();
            _awake = 0;
            CompositionTarget.Rendering += OnFrame;
        }
    }

    /// <summary>New lyrics are on the list, or its size or the theme changed.</summary>
    /// <summary>Updates the deterministic physical-media fallback artwork (vinyl, CD, or cassette) shown when no cover is loaded.</summary>
    public void SetFallbackCover(Track? track)
    {
        _fallbackTrack = track;
        _fallbackKind = DefaultCover.KindFor(track);
        _fallbackDark = ThemeManager.Dark;
        if (_fallbackCover is null)
            return;
        _fallbackCover.Source = DefaultCover.For(track, 512);
        _fallbackCover.RenderTransform = _running && _fallbackKind != PhysicalMediaKind.Cassette ? _spin : Transform.Identity;
        UpdateFallbackVisibility();
    }

    private void EnsureFallbackCover()
    {
        if (_fallbackCover is not null || _coverImage.Parent is not Panel stack)
            return;
        _fallbackCover = new Image
        {
            Stretch = Stretch.UniformToFill,
            IsHitTestVisible = false,
            RenderTransformOrigin = new Point(0.5, 0.5),
            Visibility = Visibility.Collapsed,
        };
        // Insert right behind CoverOld/CoverImage so real covers always sit on top without extra overdraw.
        var insertAt = Math.Max(0, stack.Children.IndexOf(_coverImage) - 1);
        stack.Children.Insert(insertAt, _fallbackCover);
        if (_fallbackTrack is not null)
        {
            _fallbackCover.Source = DefaultCover.For(_fallbackTrack, 512);
            _fallbackCover.RenderTransform = _fallbackKind != PhysicalMediaKind.Cassette ? _spin : Transform.Identity;
        }
    }

    private void UpdateFallbackVisibility()
    {
        if (_fallbackCover is null)
            return;
        if (_fallbackDark != ThemeManager.Dark && _fallbackTrack is not null)
        {
            _fallbackDark = ThemeManager.Dark;
            _fallbackCover.Source = DefaultCover.For(_fallbackTrack, 512);
        }
        var hasRealCover = _coverImage is Image img && img.Source is not null;
        var show = _running && _fallbackTrack is not null && !hasRealCover;
        _fallbackCover.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Triggers a subtle disc settle pulse when switching tracks.</summary>
    public void NotifyTrackSwitch()
    {
        if (Motion.ShouldAnimate(_coverHost))
            _swapSettle = -0.035;
    }

    public void LyricsChanged() => _lyrics.Reset();

    public void LyricsLayoutChanged() => _lyrics.Invalidate();
    public void LyricsFollow() => _lyrics.Follow();

    private void OnFrame(object? sender, EventArgs e)
    {
        var raw = (e as RenderingEventArgs)?.RenderingTime ?? TimeSpan.Zero;
        if (raw == _lastRaw)
            return; // WPF can raise the event twice for one frame
        // WPF raises this once per screen refresh; growing gaps mean the drawing cannot keep up
        var gap = _lastRaw == default ? 0 : (raw - _lastRaw).TotalSeconds;
        _awake += gap;
        _lastRaw = raw;
        var playing = _hooks.Playing();
        if (gap > 0 && _awake > 5) // the first seconds are busy loading, not drawing
            _effects.Steps.Add(gap, playing);
        _log.Frame(gap, () => $"playing={_hooks.Playing()} level={_effects.Steps.Level} reduced={_hooks.Reduced()}");
        if (_hooks.CoverVisible())
        {
            UpdateFallbackVisibility();
            MoveDisc(gap, playing); // every refresh, reduced or not
        }
        else
        {
            _playLift = PlaybackMotionMath.Approach(_playLift, playing ? 0.025 : 0, gap, 14);
        }
        _stageEnergy = PlaybackMotionMath.Approach(_stageEnergy, playing ? 1.0 : 0.35, gap, playing ? 8.0 : 5.0);
        if (playing)
            Words(gap > 0 ? Math.Min(gap, 0.1) : 1.0 / 60, playing); // the words are swept on every refresh, as on the phone
        // at most 30 drawn frames a second, 20 when even that is too much, 15 while nothing plays (the 4 ms allows for uneven refresh times)
        if (_lastUsed != default && (raw - _lastUsed).TotalSeconds < (!playing ? 1.0 / 15 : _effects.Simple ? 1.0 / 20 : 1.0 / 30) - 0.004)
            return;
        var still = !_effects.Motion || _hooks.Reduced();
        _glow.Visibility = _effects.Glow && !_hooks.Reduced() ? Visibility.Visible : Visibility.Collapsed;
        // The words keep the phone's glow and blur with "Reduced effects" on: only slow drawing takes them away.
        _lyrics.Blur = _effects.Blur;
        _lyrics.Glow = _effects.Glow;
        var dt = _lastUsed == default ? 1.0 / 30 : Math.Clamp((raw - _lastUsed).TotalSeconds, 0.001, 0.1);
        _lastUsed = raw;
        _time += dt;
        _log.Begin();

        var before = _spectrum.Beat;
        _spectrum.Update(dt, playing);
        if (_spectrum.Beat > before)
            _log.Beats++;
        _log.Part("fft");
        var palette = ThemeManager.Palette.Length >= 1 ? ThemeManager.Palette : DefaultPalette;
        if (_background.Opacity > 0) // the big player covers it
        {
            var backdropMoving = (playing || _spinInertia.IsCoasting || Math.Abs(_stageEnergy - (playing ? 1.0 : 0.35)) > 0.01) && !still;
            _background.Draw(dt, _spectrum, palette, ThemeManager.Dark, playing, PresetsOff ? null : _hooks.Preset(), backdropMoving, _effects.Simple);
        }
        _log.Part("backdrop");

        if (_hooks.CoverVisible())
            GlowCover(palette[0], dt);
        _log.Part("cover");
        if (!playing)
            Words(dt, playing);
    }

    private void Words(double dt, bool playing)
    {
        if (_hooks.LyricsVisible() && _hooks.Lyrics() is { Synced: true } lyrics)
        {
            var heard = HeardPosition(dt, playing);
            _lyrics.Anchor = _hooks.LyricsAnchor();
            _lyrics.Look = _hooks.LyricLook(); // the cover's colour may be on its way
            var from = System.Diagnostics.Stopwatch.GetTimestamp();
            _lyrics.Frame(dt, lyrics, heard);
            _log.Add("lyrics", System.Diagnostics.Stopwatch.GetElapsedTime(from).TotalMilliseconds);
        }
        else if (!_hooks.LyricsVisible())
            _wasPlaying = playing;
    }

    /// <summary>A smooth clock for the lyrics: the player's position is only updated in chunks, so it is advanced by the frame time
    /// and nudged toward the real position (or jumped, after a seek), then pulled back by the audio device's delay.</summary>
    private TimeSpan HeardPosition(double dt, bool playing)
    {
        var measured = _hooks.Position().TotalSeconds;
        if (!playing || !_wasPlaying || Math.Abs(measured - _clock) > 0.4)
            _clock = measured;
        else
        {
            _clock += dt;
            _clock += (measured - _clock) * Math.Min(1, dt * 4);
        }
        _wasPlaying = playing;
        return TimeSpan.FromSeconds(Math.Max(0, _clock - AudioLevels.LatencySeconds * 0.6));
    }

    private void OnCoverSized(object sender, SizeChangedEventArgs e) => ShapeDisc();

    /// <summary>Clips the cover to a disc with a centre hole, at whatever size the panel gives it.</summary>
    private void ShapeDisc()
    {
        var width = _coverHost.ActualWidth;
        var height = _coverHost.ActualHeight;
        var minDim = Math.Min(width, height);
        if (minDim <= 0)
            return;
        // Inset the disc to 0.90 of the container's min-dimension so the outer ring and max beat/play-lift scale (~1.07x) never clip.
        const double discDiameterFraction = 0.90;
        var inset = minDim * ((1.0 - discDiameterFraction) * 0.5) * _round;
        var inner = minDim - inset * 2;
        var left = (width - inner) * 0.5;
        var top = (height - inner) * 0.5;
        var centre = new Point(width * 0.5, height * 0.5);
        var hole = inner * 0.085 * _round;
        // square corners (a little rounded) at 0, a full circle at 1
        var corner = 8 + (inner / 2 - 8) * _round;
        var disc = new GeometryGroup { FillRule = FillRule.EvenOdd };
        disc.Children.Add(new RectangleGeometry(new Rect(left, top, inner, inner), corner, corner));
        disc.Children.Add(new EllipseGeometry(centre, hole, hole));
        disc.Freeze();
        _coverClip.Clip = disc;
        _holeRing.Width = _holeRing.Height = hole * 2 + 3;
        _rings.Margin = new Thickness(left, top, left, top);
        _glow.Margin = new Thickness(-minDim * GlowReach + inset);
        _rings.Opacity = _round * _round * _round; // the rings are circles: only once the cover is round
    }

    private void MoveDisc(double seconds, bool playing)
    {
        var goal = _hooks.Cover() == CoverStyle.Disc ? 1 : 0; // framed and glowing covers stay square and stand still
        if (_round != goal)
        {
            _round = goal == 0 ? 0 : Math.Min(1, _round + seconds / 0.55);
            ShapeDisc();
        }
        var animate = Motion.ShouldAnimate(_coverHost);
        _playLift = animate
            ? PlaybackMotionMath.Approach(_playLift, playing ? 0.025 : 0, seconds, playing ? 14.0 : 10.0)
            : (playing ? 0.025 : 0);

        // The disc shows where the song is, with smooth spin-up on play and coast-to-rest on pause/stop.
        var spunSeconds = animate
            ? _spinInertia.Step(seconds, playing, _hooks.SongSeconds())
            : _hooks.SongSeconds();
        var angle = SystemParameters.ClientAreaAnimation ? SongClock.Angle(spunSeconds, SongClock.CoverDegreesPerSecond) : 0;
        _spin.Angle = (angle > 180 ? angle - 360 : angle) * _round;

        _swapSettle = animate ? PlaybackMotionMath.Approach(_swapSettle, 0, seconds, 14.0) : 0;
        _scale.ScaleX = _scale.ScaleY = 1 + _playLift + _swapSettle + 0.035 * _spectrum.Beat + 0.01 * _spectrum.Bass;

        if (_diffractionSheen is not null)
        {
            if (animate && _round > 0.35 && _effects.Glow && !_hooks.Reduced())
            {
                _diffractionSheen.Visibility = Visibility.Visible;
                _sheenSpin.Angle = -_spin.Angle * 0.45;
                _diffractionSheen.Opacity = _round * _round * _round * (0.14 + 0.14 * _stageEnergy + 0.18 * _spectrum.Beat);
            }
            else
            {
                _diffractionSheen.Visibility = Visibility.Collapsed;
            }
        }
    }

    private void EnsureDiffractionSheen()
    {
        if (_diffractionSheen is not null)
            return;
        var brush = new LinearGradientBrush(
            new GradientStopCollection
            {
                new(Color.FromArgb(0x00, 0xFF, 0xFF, 0xFF), 0.0),
                new(Color.FromArgb(0x36, 0x38, 0xBD, 0xF8), 0.24),
                new(Color.FromArgb(0x3A, 0xEC, 0x48, 0x99), 0.40),
                new(Color.FromArgb(0x22, 0xFA, 0xCC, 0x15), 0.52),
                new(Color.FromArgb(0x38, 0x34, 0xD3, 0x99), 0.66),
                new(Color.FromArgb(0x30, 0x81, 0x8C, 0xF8), 0.82),
                new(Color.FromArgb(0x00, 0xFF, 0xFF, 0xFF), 1.0),
            },
            new Point(0, 0), new Point(1, 1));
        brush.Freeze();
        _diffractionSheen = new Ellipse
        {
            Fill = brush,
            IsHitTestVisible = false,
            RenderTransformOrigin = new Point(0.5, 0.5),
            RenderTransform = _sheenSpin,
            Visibility = Visibility.Collapsed,
        };
        _coverClip.Children.Add(_diffractionSheen);
    }

    private void GlowCover((byte R, byte G, byte B) accent, double dt)
    {
        var target = Color.FromRgb(accent.R, accent.G, accent.B);
        if (!_glowColorReady || !Motion.ShouldAnimate(_coverHost))
        {
            _glowColor = target;
            _glowColorReady = true;
        }
        else
        {
            var k = Math.Min(1.0, 1.0 - Math.Exp(-dt * 5.0));
            _glowColor = Visualizer.Mix(_glowColor, target, k);
        }

        var lit = _hooks.Cover() == CoverStyle.Glow ? 1 : _round * _round * _round;
        _glow.Opacity = lit * (0.45 + 0.55 * _stageEnergy); // round, like the rings; wakes on play, calms on pause
        // only colours, and only when they change by a step the eye can see
        var strength = Math.Min(0.9, (0.28 + 0.45 * _spectrum.Beat + 0.25 * _spectrum.Bass) * (0.65 + 0.35 * _stageEnergy));
        var alpha = (byte)((int)(strength * 24) * 255 / 24);
        var at = Color.FromArgb(alpha, _glowColor.R, _glowColor.G, _glowColor.B);
        if (_glowStops[1].Color == at)
            return;
        _glowStops[1].Color = at;
        _glowStops[2].Color = Color.FromArgb((byte)(alpha * 0.30), _glowColor.R, _glowColor.G, _glowColor.B);
        _glowStops[0].Color = _glowStops[3].Color = _glowStops[4].Color = Color.FromArgb(0, _glowColor.R, _glowColor.G, _glowColor.B);
    }
}