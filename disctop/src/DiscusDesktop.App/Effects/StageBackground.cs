using System.Windows;
using System.Windows.Media;
using DiscusDesktop.Core;

namespace DiscusDesktop.App;

/// <summary>The Complex mode's live backdrop: big soft colour glows in the cover's palette drifting and swelling with the bass, and over
/// them the chosen visualizer preset (Visualizers.cs), if it is on. Redrawn by <see cref="ComplexStage"/> into two DrawingVisuals,
/// so it never triggers layout: the soft washes into one that is rasterised at a quarter of the size and stretched (they have no
/// detail to lose, and it is a sixteenth of the pixels), the sharp presets into one at full size. Sits behind the UI, which is translucent in this mode.</summary>
internal sealed class StageBackground : FrameworkElement
{
    private const int BlobCount = 6;

    private const double SoftScale = 0.25, SimpleScale = 0.5; // the sharp presets at half the size, a quarter of the pixels, when drawing is slow

    private readonly DrawingVisual _soft = new() { CacheMode = new BitmapCache(SoftScale) };
    private readonly DrawingVisual _sharp = new();
    private readonly Color[] _colours = new Color[4];
    private readonly RadialGradientBrush[] _blobBrushes = new RadialGradientBrush[BlobCount];
    private readonly Dictionary<VisualizerPreset, IVisualizer> _visualizers = [];
    private double _time;
    private bool _coloursReady;

    // Per blob: orbit centre (fraction of the window), orbit size, angular speeds, phases, radius (fraction of the larger side), colour slot.
    private static readonly (double Cx, double Cy, double Ax, double Ay, double Sx, double Sy, double Px, double Py, double R, int Slot)[] Blobs =
    [
        (0.25, 0.30, 0.22, 0.18, 0.11, 0.17, 0.0, 1.0, 0.55, 0),
        (0.75, 0.25, 0.20, 0.22, 0.15, 0.09, 2.0, 0.5, 0.50, 1),
        (0.50, 0.70, 0.30, 0.16, 0.08, 0.13, 4.0, 2.5, 0.60, 2),
        (0.20, 0.80, 0.18, 0.15, 0.19, 0.12, 1.2, 3.1, 0.42, 3),
        (0.85, 0.75, 0.16, 0.20, 0.13, 0.21, 5.0, 0.2, 0.45, 1),
        (0.50, 0.15, 0.35, 0.10, 0.07, 0.16, 3.3, 4.4, 0.40, 0),
    ];

    public StageBackground()
    {
        IsHitTestVisible = false;
        AddVisualChild(_soft);
        AddVisualChild(_sharp);
        for (var i = 0; i < BlobCount; i++)
        {
            _blobBrushes[i] = new RadialGradientBrush
            {
                GradientStops = [new GradientStop(Colors.Transparent, 0), new GradientStop(Colors.Transparent, 0.55), new GradientStop(Colors.Transparent, 1)],
            };
        }
    }

    protected override int VisualChildrenCount => 2;

    protected override Visual GetVisualChild(int index) => index == 0 ? _soft : _sharp;

    /// <summary>Empties the visual (when the mode is left or the window is hidden).</summary>
    public void Clear()
    {
        using var soft = _soft.RenderOpen();
        using var sharp = _sharp.RenderOpen();
        _coloursReady = false;
    }

    private const double Settle = 2.5; // long enough for a colour wash and for bars to fall
    private double _settle;
    private int _drawn;
    private double _held;

    /// <summary>Draws a frame, if there is anything new to see. Each redraw makes Windows put the whole window together again, which
    /// costs more than a screen refresh on a laptop's graphics, so while nothing moves (paused, or reduced effects) the picture is
    /// left alone once a change has settled.</summary>
    public void Draw(double dt, SpectrumAnalyzer spectrum, IReadOnlyList<(byte R, byte G, byte B)> palette, bool dark, bool playing,
        VisualizerPreset? preset, bool moving, bool simple = false)
    {
        var w = ActualWidth;
        var h = ActualHeight;
        if (w < 8 || h < 8)
            return;
        if (simple != _sharp.CacheMode is not null)
            _sharp.CacheMode = simple ? new BitmapCache(SimpleScale) : null;
        var state = HashCode.Combine(w, h, dark, preset, palette[0], palette[1 % palette.Count], palette[2 % palette.Count], palette[3 % palette.Count]);
        if (moving || (playing && preset is not null) || state != _drawn || !_coloursReady)
            _settle = Settle;
        else if (_settle <= 0)
            return;
        else
            _settle -= dt;
        if (preset is null && state == _drawn && (_held += dt) < 0.06)
            return; // only the slow washes: every other frame will do, and saves putting the window together again
        if (_held > 0)
            (dt, _held) = (_held, 0);
        _drawn = state;
        _time += dt;

        // Ease the four colours toward the palette (so a track change is a slow wash, not a cut).
        var k = _coloursReady ? Math.Min(1, dt * 1.6) : 1;
        for (var i = 0; i < 4; i++)
        {
            var p = palette[i % palette.Count];
            if (!dark)
                p = CoverColour.LightenForLightBackdrop(p); // however dark the cover, the grey text stays readable
            var target = Color.FromRgb(p.R, p.G, p.B);
            _colours[i] = _coloursReady ? Visualizer.Mix(_colours[i], target, k) : target;
        }
        _coloursReady = true;

        var swell = 1 + 0.13 * spectrum.Bass + 0.18 * spectrum.Beat;
        var blobAlpha = dark ? 0.38 : 0.45; // dark stays near-black, the colour is a soft glow
        var longSide = Math.Max(w, h);

        using var sharp = _sharp.RenderOpen();
        using var dc = _soft.RenderOpen();
        dc.PushClip(new RectangleGeometry(new Rect(0, 0, w, h))); // keeps the cached bitmap to the window, not the blobs' reach
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));

        for (var i = 0; i < BlobCount; i++)
        {
            var b = Blobs[i];
            var c = _colours[b.Slot];
            var cx = (b.Cx + b.Ax * Math.Cos(_time * b.Sx * 2 + b.Px)) * w;
            var cy = (b.Cy + b.Ay * Math.Sin(_time * b.Sy * 2 + b.Py)) * h;
            var r = b.R * longSide * swell * (1 + 0.07 * Math.Sin(_time * 0.5 + i));
            var stops = _blobBrushes[i].GradientStops;
            var a = Math.Min(1, blobAlpha * Math.Min(1.22, 0.78 + 0.55 * spectrum.Mid + 0.25 * spectrum.Beat));
            stops[0].Color = Color.FromArgb((byte)(255 * a), c.R, c.G, c.B);
            stops[1].Color = Color.FromArgb((byte)(255 * a * 0.48), c.R, c.G, c.B);
            stops[2].Color = Color.FromArgb(0, c.R, c.G, c.B);
            dc.DrawEllipse(_blobBrushes[i], null, new Point(cx, cy), r, r);
        }

        // A soft harmonic wash on each kick.
        if (spectrum.Beat > 0.02)
            dc.DrawRectangle(Visualizer.Solid(_colours[0], (dark ? 0.09 : 0.06) * spectrum.Beat), null, new Rect(0, 0, w, h));

        if (preset is { } chosen)
        {
            if (!_visualizers.TryGetValue(chosen, out var visualizer))
                _visualizers[chosen] = visualizer = Visualizer.Create(chosen);
            visualizer.Draw(visualizer.Soft ? dc : sharp, new VisualFrame(w, h, dt, _time, spectrum, _colours, dark, playing));
        }
        dc.Pop();
    }
}
