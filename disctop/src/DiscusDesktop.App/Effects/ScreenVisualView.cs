using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using System.Windows.Shapes;
using DiscusDesktop.Core;

namespace DiscusDesktop.App;

/// <summary>Draws one full-screen visualizer (Effects/Visuals). The picture is made by the graphics chip; this only reads the sound and
/// hands over a few numbers and a tiny picture of the last seconds, so the processor has next to nothing to do. When the chip cannot
/// keep up the picture is drawn at a lower resolution, then at half the rate.</summary>
internal sealed class ScreenVisualView : Grid
{
    private const double CalmGap = 1.0 / 20, HalfGap = 1.0 / 30, Slack = 0.004, FadeOut = 0.16, FadeIn = 0.28;
    private static readonly double[] Scales = [1, 0.75, 0.5, 0.5]; // by how many steps down it is; the last also halves the rate

    private readonly Rectangle _canvas = new() { Fill = Brushes.Black };
    private readonly Grid _host = new(); // its cache is what a lower resolution is
    private readonly StageBackground? _plain; // for a chip without shader model 3 (or a remote desktop): the backdrop's own visuals
    private readonly ChipEffect _effect = new();
    private readonly WriteableBitmap _levels = new(SpectrumHistory.Bands, SpectrumHistory.Rows, 96, 96, PixelFormats.Bgr32, null);
    private readonly SpectrumAnalyzer _spectrum = new();
    private readonly SpectrumHistory _history = new();
    private readonly VisualMotion _motion = new();
    private readonly EffectStepper[] _stepsOf = [.. Enum.GetValues<ScreenVisual>().Select(_ => new EffectStepper(Scales.Length - 1))]; // each has its own weight
    private readonly StageLog _log = new();
    private MilkDropView? _milk; // made when first shown, as it starts a browser
    private MemoryView? _photos;

    /// <summary>The photos "Memories" shows now.</summary>
    public Func<IReadOnlyList<string>> Photos { get; init; } = () => [];
    private readonly double[] _colours = new double[12];
    private (byte R, byte G, byte B)[] _wanted = ScreenVisuals.Colours([], null);
    private bool _running, _hooked, _fresh = true;
    private Window? _hostWindow;
    private TimeSpan _last, _drawn;
    private double _time, _awake, _still;
    private int _swap;

    public ScreenVisualView()
    {
        ClipToBounds = true;
        if (RenderCapability.IsPixelShaderVersionSupported(3, 0))
        {
            _effect.Levels = new ImageBrush(_levels);
            _effect.Noise = new ImageBrush(Table());
            _host.Children.Add(_canvas);
        }
        else
            _host.Children.Add(_plain = new StageBackground());
        Children.Add(_host);
        SizeChanged += (_, _) => _still = 0; // drawn again at the new size, also while paused
        Loaded += (_, _) => AttachWindow();
        Unloaded += (_, _) => DetachWindow();
    }

    private void AttachWindow()
    {
        var window = Window.GetWindow(this);
        if (ReferenceEquals(window, _hostWindow))
        {
            SyncLoop();
            return;
        }
        DetachWindow();
        _hostWindow = window;
        if (_hostWindow is not null)
        {
            _hostWindow.Activated += OnWindowActivity;
            _hostWindow.Deactivated += OnWindowActivity;
            _hostWindow.StateChanged += OnWindowActivity;
            _hostWindow.IsVisibleChanged += OnWindowVisible;
        }
        SyncLoop();
    }

    private void DetachWindow()
    {
        if (_hostWindow is not null)
        {
            _hostWindow.Activated -= OnWindowActivity;
            _hostWindow.Deactivated -= OnWindowActivity;
            _hostWindow.StateChanged -= OnWindowActivity;
            _hostWindow.IsVisibleChanged -= OnWindowVisible;
            _hostWindow = null;
        }
        UnhookLoop();
    }

    private void OnWindowActivity(object? sender, EventArgs e) => SyncLoop();
    private void OnWindowVisible(object? sender, DependencyPropertyChangedEventArgs e) => SyncLoop();

    private bool WindowReady => _hostWindow is null || (_hostWindow.IsVisible && _hostWindow.WindowState != WindowState.Minimized);

    private void SyncLoop()
    {
        if (_running && WindowReady)
        {
            if (_hooked)
                return;
            _hooked = true;
            _last = _drawn = default;
            _awake = _still = 0;
            Steps.Restart();
            CompositionTarget.Rendering += OnFrame;
        }
        else
            UnhookLoop();
    }

    private void UnhookLoop()
    {
        if (!_hooked)
            return;
        _hooked = false;
        CompositionTarget.Rendering -= OnFrame;
    }

    public required Func<bool> Playing { get; init; }
    public required Func<double> SongSeconds { get; init; }
    /// <summary>Reduced effects, or Windows' own animations are off.</summary>
    public required Func<bool> Calm { get; init; }

    public ScreenVisual Visual { get; private set; } = (ScreenVisual)(-1);
    private EffectStepper Steps => _stepsOf[(int)Visual];

    /// <summary>Changes the visual with a short dip into black.</summary>
    public void Show(ScreenVisual visual)
    {
        if (visual == Visual)
            return;
        Visual = visual;
        _still = 0;
        Swap(() =>
        {
            if (visual == ScreenVisual.MilkDrop)
            {
                if (_milk is null)
                    Children.Add(_milk = new MilkDropView(hint: IsHitTestVisible));
            }
            else if (visual == ScreenVisual.Memories)
            {
                if (_photos is null)
                    Children.Add(_photos = new MemoryView(Photos));
            }
            else
            {
                _effect.Load(visual);
                if (_plain is null)
                    _canvas.Effect = _effect; // only with a shader in it, or drawing it throws
            }
            _host.Visibility = visual is ScreenVisual.MilkDrop or ScreenVisual.Memories ? Visibility.Hidden : Visibility.Visible;
            if (_photos is not null)
                _photos.Visibility = visual == ScreenVisual.Memories ? Visibility.Visible : Visibility.Collapsed;
            if (_milk is not null)
                _milk.Visibility = visual == ScreenVisual.MilkDrop ? Visibility.Visible : Visibility.Collapsed;
        });
        Steps.Restart();
    }

    public void SetSong(ImageSource? cover, (byte R, byte G, byte B)[] colours)
    {
        _wanted = colours;
        _still = 0;
        if (ReferenceEquals(_effect.CoverSource, cover))
            return;
        if (Visual is ScreenVisual.Grooves or ScreenVisual.Ripples)
            Swap(() => _effect.CoverSource = cover);
        else
            _effect.CoverSource = cover;
    }

    public void Start()
    {
        _running = true;
        if (IsLoaded)
            AttachWindow();
        else
            SyncLoop();
    }

    public void Stop()
    {
        _running = false;
        UnhookLoop();
    }

    public void NextPreset() => _milk?.NextPreset();

    private void Swap(Action change)
    {
        var token = ++_swap;
        if (!_running || !SystemParameters.ClientAreaAnimation)
        {
            change();
            _host.BeginAnimation(OpacityProperty, null);
            return;
        }
        var fade = new DoubleAnimation(0, TimeSpan.FromSeconds(FadeOut));
        fade.Completed += (_, _) =>
        {
            change(); // each one, also when the next has begun: they may be about different things
            if (token == _swap)
                _host.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromSeconds(FadeIn)));
        };
        _still = 0;
        _host.BeginAnimation(OpacityProperty, fade);
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime;
        if (now == _last)
            return; // WPF can raise it twice for one frame
        var gap = _last == default ? 0 : (now - _last).TotalSeconds;
        _last = now;
        _awake += gap;
        var (playing, calm) = (Playing(), Calm());
        if (_awake > 2) // the first moments are the window changing size
            Steps.Add(gap, playing);
        _log.Frame(gap, () => $"visual={Visual} playing={Playing()} level={Steps.Level} calm={Calm()} size={ActualWidth:0}x{ActualHeight:0}");
        if (_drawn != default && (now - _drawn).TotalSeconds < (calm ? CalmGap : Steps.Level == Scales.Length - 1 ? HalfGap : 0) - Slack)
            return;
        var dt = _drawn == default ? 1.0 / 60 : Math.Clamp((now - _drawn).TotalSeconds, 0.001, 0.1);
        _drawn = now;
        if (ActualWidth < 8 || ActualHeight < 8)
            return;

        // paused: until the last sound has travelled out of the picture, then nothing is drawn at all
        _still = playing || !_motion.Still ? 0 : _still + dt;
        if (_still > SpectrumHistory.Rows / SpectrumHistory.RowsPerSecond + 1)
            return;
        _log.Begin();
        Draw(dt, playing, calm);
        _log.Part("draw");
    }

    private void Draw(double dt, bool playing, bool calm)
    {
        if (Visual == ScreenVisual.Memories)
        {
            _photos?.Draw(dt, playing);
            return;
        }
        if (Visual == ScreenVisual.MilkDrop)
        {
            _milk?.Draw(dt, playing);
            return;
        }
        _time += dt;
        _spectrum.Update(dt, playing);
        _motion.Step(dt, _spectrum.Bass, _spectrum.Mid, _spectrum.High, _spectrum.Beat, playing, calm);
        if (_plain is not null)
        {
            _plain.Draw(dt, _spectrum, _wanted, dark: true, playing, calm ? null : Plain(Visual), playing && !calm);
            return;
        }
        if (_history.Advance(dt, _spectrum.Levels))
            _levels.WritePixels(new Int32Rect(0, 0, SpectrumHistory.Bands, SpectrumHistory.Rows), _history.Pixels, SpectrumHistory.Stride, 0);

        var scale = calm ? 0.5 : Scales[Steps.Level];
        var full = VisualTreeHelper.GetDpi(this).DpiScaleY;
        if (scale == 1)
            _host.CacheMode = null;
        else if (_host.CacheMode is not BitmapCache { RenderAtScale: var at } || at != scale * full)
            _host.CacheMode = new BitmapCache(scale * full);

        var glide = _fresh ? 1 : Math.Min(1, dt * 1.6); // a new song's colours wash in
        _fresh = false;
        for (var i = 0; i < 4; i++)
        {
            var c = _wanted[i];
            _colours[i * 3] += (c.R / 255.0 - _colours[i * 3]) * glide;
            _colours[i * 3 + 1] += (c.G / 255.0 - _colours[i * 3 + 1]) * glide;
            _colours[i * 3 + 2] += (c.B / 255.0 - _colours[i * 3 + 2]) * glide;
        }
        var turn = SystemParameters.ClientAreaAnimation ? SongClock.Angle(SongSeconds(), SongClock.CoverDegreesPerSecond) * Math.PI / 180 : 0;
        // single precision on the chip: both clocks go round long before they are too coarse
        _effect.Set(0, new(_time % 3600, _motion.Flow % 3600, _motion.Pulse, _motion.Light));
        _effect.Set(1, calm ? new(0.4, 0.3, 0.15, _history.Count % 1) : new(_spectrum.Bass, _spectrum.Mid, _spectrum.High, _history.Count % 1));
        _effect.Set(2, new(ActualWidth / ActualHeight, ActualHeight * full * scale, turn, _effect.CoverSource is null ? 0 : 1));
        for (var i = 0; i < 4; i++)
            _effect.Set(3 + i, new(_colours[i * 3], _colours[i * 3 + 1], _colours[i * 3 + 2], 1));
        _effect.Set(7, new(_history.Count % 4000, 0, 0, 0));
    }

    /// <summary>The random values that common.hlsli's noise is made of.</summary>
    private static BitmapSource Table()
    {
        const int block = 4, size = 128 * block, period = 127; // a block for each value: WPF smooths the table as it stretches it to the window, and the middle of a block stays exact
        var values = new byte[period * period];
        new Random(7).NextBytes(values);
        var pixels = new byte[size * size * 4];
        for (var y = 0; y < size; y++)
            for (var x = 0; x < size; x++)
            {
                pixels[(y * size + x) * 4 + 2] = values[y / block % period * period + x / block % period];
                pixels[(y * size + x) * 4 + 1] = values[y / block % period * period + (x / block + 1) % period];
            }
        var table = BitmapSource.Create(size, size, 96, 96, PixelFormats.Bgr32, null, pixels, size * 4);
        table.Freeze();
        return table;
    }

    private static VisualizerPreset Plain(ScreenVisual visual) => visual switch
    {
        ScreenVisual.Orbit => VisualizerPreset.OrbitalGrooves,
        ScreenVisual.Landscape => VisualizerPreset.UnknownPleasures,
        ScreenVisual.Ink => VisualizerPreset.Plasma,
        ScreenVisual.Aurora => VisualizerPreset.ColourField,
        ScreenVisual.Ripples => VisualizerPreset.Warp,
        ScreenVisual.Particles => VisualizerPreset.Particles,
        _ => VisualizerPreset.LcdPixels,
    };

    /// <summary>One of the .ps files, with the inputs that common.hlsli names.</summary>
    private sealed class ChipEffect : ShaderEffect
    {
        private static readonly DependencyProperty LevelsProperty = RegisterPixelShaderSamplerProperty("Levels", typeof(ChipEffect), 0, SamplingMode.Bilinear);
        private static readonly DependencyProperty CoverProperty = RegisterPixelShaderSamplerProperty("Cover", typeof(ChipEffect), 1, SamplingMode.Bilinear);
        private static readonly DependencyProperty NoiseProperty = RegisterPixelShaderSamplerProperty("Noise", typeof(ChipEffect), 2, SamplingMode.NearestNeighbor);
        private static readonly DependencyProperty WideProperty = RegisterPixelShaderSamplerProperty("Wide", typeof(ChipEffect), 3, SamplingMode.Bilinear);
        private static readonly DependencyProperty[] Numbers = [.. Enumerable.Range(0, 8).Select(i => DependencyProperty.Register(
            $"Number{i}", typeof(Point4D), typeof(ChipEffect), new UIPropertyMetadata(new Point4D(), PixelShaderConstantCallback(i))))];
        private static readonly Dictionary<ScreenVisual, PixelShader> Shaders = [];

        private ImageSource? _cover;

        public Brush Noise { set => SetValue(NoiseProperty, value); }
        public Brush Levels { set => SetValue(LevelsProperty, value); }

        public ImageSource? CoverSource
        {
            get => _cover;
            set
            {
                _cover = value;
                SetValue(CoverProperty, value is null ? null : new ImageBrush(value));
                if (value is BitmapSource picture && picture.PixelWidth > 0 && picture.PixelHeight > 0)
                {
                    var scale = new ScaleTransform(32.0 / picture.PixelWidth, 32.0 / picture.PixelHeight);
                    scale.Freeze();
                    var scaled = new TransformedBitmap(picture, scale);
                    scaled.Freeze();
                    var brush = new ImageBrush(scaled);
                    brush.Freeze();
                    SetValue(WideProperty, brush);
                }
                else
                    SetValue(WideProperty, null);
            }
        }

        public void Load(ScreenVisual visual)
        {
            if (!Shaders.TryGetValue(visual, out var shader))
            {
                shader = new PixelShader { UriSource = new Uri($"pack://application:,,,/DiscusDesktop.App;component/Effects/Visuals/{visual}.ps") };
                shader.Freeze();
                Shaders[visual] = shader;
            }
            PixelShader = shader;
            UpdateShaderValue(LevelsProperty);
            UpdateShaderValue(CoverProperty);
            UpdateShaderValue(NoiseProperty);
            UpdateShaderValue(WideProperty);
            foreach (var number in Numbers)
                UpdateShaderValue(number);
        }

        public void Set(int register, Point4D value) => SetValue(Numbers[register], value);
    }
}
