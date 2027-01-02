using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DiscusDesktop.Core;

namespace DiscusDesktop.App;

/// <summary>What a preset draws from, one frame at a time.</summary>
internal readonly record struct VisualFrame(double Width, double Height, double Dt, double Time, SpectrumAnalyzer Spectrum,
    Color[] Colours, bool Dark, bool Playing);

internal interface IVisualizer
{
    void Draw(DrawingContext dc, VisualFrame f);

    /// <summary>No fine detail: drawn at a quarter of the size.</summary>
    bool Soft => false;
}

internal static class Visualizer
{
    public static IVisualizer Create(VisualizerPreset preset) => preset switch
    {
        VisualizerPreset.Particles => new Particles(),
        VisualizerPreset.UnknownPleasures => new StackedWaves(),
        VisualizerPreset.ColourField => new ColourField(),
        VisualizerPreset.Plasma => new Plasma(),
        VisualizerPreset.Warp => new Warp(),
        VisualizerPreset.OrbitalGrooves => new OrbitalGrooves(),
        _ => new LcdPixels(),
    };

    public static string Name(VisualizerPreset preset) => preset switch
    {
        VisualizerPreset.Particles => "Particles",
        VisualizerPreset.UnknownPleasures => "Ridges",
        VisualizerPreset.ColourField => "Colour field",
        VisualizerPreset.Plasma => "Plasma",
        VisualizerPreset.Warp => "Warp",
        VisualizerPreset.LcdPixels => "LCD Pixels",
        _ when VisualizerPresets.OnChip(preset) is { } visual => ScreenVisuals.Name(visual),
        _ => "Orbital Grooves",
    };

    private static readonly Dictionary<uint, SolidColorBrush> Kept = [];

    public static SolidColorBrush Solid(Color c, double alpha)
    {
        var a = (byte)((int)(63 * Math.Clamp(alpha, 0, 1)) * 255 / 63); // 64 strengths: enough to the eye, and few enough to keep
        var key = (uint)(a << 24 | c.R << 16 | c.G << 8 | c.B);
        if (Kept.TryGetValue(key, out var kept))
            return kept;
        if (Kept.Count > 4000) // a long evening of colour washes
            Kept.Clear();
        var b = new SolidColorBrush(Color.FromArgb(a, c.R, c.G, c.B));
        b.Freeze(); // frozen, so any number of shapes can share it
        Kept[key] = b;
        return b;
    }

    public static Color Mix(Color a, Color b, double t) => Color.FromRgb(
        (byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));

    /// <summary>A preset computed as a small picture and stretched over the window.</summary>
    private abstract class Picture : IVisualizer
    {
        private readonly WriteableBitmap _bitmap = new(LowResVisuals.Width, LowResVisuals.Height, 96, 96, PixelFormats.Pbgra32, null);
        private readonly (byte R, byte G, byte B)[] _four = new (byte, byte, byte)[4];

        public bool Soft => true;

        public void Draw(DrawingContext dc, VisualFrame f)
        {
            for (var i = 0; i < 4; i++)
                _four[i] = (f.Colours[i].R, f.Colours[i].G, f.Colours[i].B);
            var pixels = Paint(f, _four);
            _bitmap.WritePixels(new Int32Rect(0, 0, LowResVisuals.Width, LowResVisuals.Height), pixels, LowResVisuals.Width * 4, 0);
            dc.DrawImage(_bitmap, new Rect(0, 0, f.Width, f.Height));
        }

        protected abstract byte[] Paint(VisualFrame f, (byte R, byte G, byte B)[] colours);
    }

    private sealed class Plasma : Picture
    {
        private readonly byte[] _pixels = new byte[LowResVisuals.Width * LowResVisuals.Height * 4];
        private double _phase;

        protected override byte[] Paint(VisualFrame f, (byte R, byte G, byte B)[] colours)
        {
            _phase += f.Dt * (0.35 + 1.2 * f.Spectrum.Mid + 0.8 * f.Spectrum.Beat);
            LowResVisuals.Plasma(_pixels, _phase, f.Spectrum.Bass, f.Spectrum.Mid, f.Spectrum.Beat, colours, f.Dark ? 0.42 : 0.5);
            return _pixels;
        }
    }

    /// <summary>Four points circle the middle and are swept outwards and round, leaving fading trails, plus fine treble sparks.</summary>
    private sealed class Warp : Picture
    {
        private byte[] _last = new byte[LowResVisuals.Width * LowResVisuals.Height * 4];
        private byte[] _next = new byte[LowResVisuals.Width * LowResVisuals.Height * 4];
        private double _turn;

        protected override byte[] Paint(VisualFrame f, (byte R, byte G, byte B)[] colours)
        {
            var frames = f.Dt * 30;
            var s = f.Spectrum;
            LowResVisuals.Warp(_last, _next, 1 + (0.018 + 0.055 * s.Bass + 0.045 * s.Beat) * frames,
                (0.012 + 0.045 * s.Mid) * frames * Math.Sin(f.Time * 0.13), Math.Pow(0.945, frames));
            _turn += f.Dt * (0.55 + 2.4 * s.High + 0.8 * s.Beat + (f.Playing ? 0.35 : 0));
            for (var i = 0; i < 4; i++)
            {
                var level = s.Levels[i * (SpectrumAnalyzer.Bands / 4) + 1];
                var angle = _turn + i * Math.PI / 2;
                var reach = 9 + 28 * level + 10 * s.Beat;
                var x = LowResVisuals.Width / 2.0 + Math.Cos(angle) * reach * 1.5;
                var y = LowResVisuals.Height / 2.0 + Math.Sin(angle * 1.28) * reach;
                LowResVisuals.Dot(_next, x, y, 2 + (int)(3.5 * level + 1.5 * s.Beat), colours[i], f.Dark ? 0.65 : 0.72);
                // Counter-orbiting treble spark
                var sparkAngle = -_turn * 1.6 + i * Math.PI / 2 + 0.4;
                var sparkReach = 6 + 20 * s.High + 6 * s.Mid;
                LowResVisuals.Dot(_next, LowResVisuals.Width / 2.0 + Math.Cos(sparkAngle) * sparkReach * 1.4,
                    LowResVisuals.Height / 2.0 + Math.Sin(sparkAngle * 1.15) * sparkReach, 1 + (int)(2 * s.High),
                    colours[(i + 2) & 3], (f.Dark ? 0.4 : 0.45) * (0.3 + 0.7 * s.High));
            }
            (_last, _next) = (_next, _last);
            return _last;
        }
    }

    /// <summary>Square dots in columns along the bottom with peak-hold caps; the soft halo behind each stands in for a blur.</summary>
    private sealed class LcdPixels : IVisualizer
    {
        private readonly double[] _peaks = new double[SpectrumAnalyzer.Bands];
        private readonly double[] _peakVel = new double[SpectrumAnalyzer.Bands];

        public void Draw(DrawingContext dc, VisualFrame f)
        {
            var cell = Math.Max(8, f.Width / SpectrumAnalyzer.Bands);
            var rows = Math.Max(1, (int)(f.Height * 0.40 / cell));
            var dot = cell * 0.66;
            var beatGlow = 1 + 0.35 * f.Spectrum.Beat;
            for (var i = 0; i < SpectrumAnalyzer.Bands; i++)
            {
                var level = f.Spectrum.Levels[i];
                if (level >= _peaks[i])
                {
                    _peaks[i] = level;
                    _peakVel[i] = 0;
                }
                else
                {
                    _peakVel[i] += f.Dt * 1.4;
                    _peaks[i] = Math.Max(level, _peaks[i] - _peakVel[i] * f.Dt);
                }

                var t = i / (double)(SpectrumAnalyzer.Bands - 1);
                var c = t < 0.33 ? Mix(f.Colours[0], f.Colours[1], t / 0.33)
                    : t < 0.67 ? Mix(f.Colours[1], f.Colours[2], (t - 0.33) / 0.34)
                    : Mix(f.Colours[2], f.Colours[3], (t - 0.67) / 0.33);
                if (f.Dark)
                    c = Mix(c, Colors.White, 0.18);
                var x = i * cell + (cell - dot) / 2;

                var lit = (int)Math.Ceiling(level * rows - 0.18);
                if (lit > 0)
                {
                    var halo = Solid(c, Math.Min(0.24, (f.Dark ? 0.14 : 0.10) * beatGlow));
                    for (var row = 0; row < lit; row++)
                    {
                        var y = f.Height - (row + 1) * cell;
                        var fade = 1 - 0.55 * row / Math.Max(1, rows);
                        dc.DrawRoundedRectangle(halo, null, new Rect(x - dot * 0.3, y - dot * 0.3, dot * 1.6, dot * 1.6), dot * 0.5, dot * 0.5);
                        dc.DrawRoundedRectangle(Solid(c, (f.Dark ? 0.60 : 0.48) * fade), null, new Rect(x, y, dot, dot), 2, 2);
                    }
                }

                var capRow = (int)Math.Floor(_peaks[i] * rows);
                if (capRow > 0 && _peaks[i] > 0.03)
                {
                    var capY = f.Height - Math.Min(rows, capRow) * cell - cell * 0.25;
                    var capColor = Mix(c, f.Dark ? Colors.White : f.Colours[3], 0.45);
                    dc.DrawRoundedRectangle(Solid(capColor, f.Dark ? 0.78 : 0.68), null, new Rect(x, capY, dot, Math.Max(2, dot * 0.32)), 1.5, 1.5);
                }
            }
        }
    }

    /// <summary>Multi-layer parallax dust that lifts with the highs, drifts with the mids, and swells on the beat.</summary>
    private sealed class Particles : IVisualizer
    {
        private const int Count = 240;
        private readonly (double X, double Y, double Speed, double Size, double Phase, int Layer)[] _dust = new (double, double, double, double, double, int)[Count];

        public Particles()
        {
            var rng = new Random(7);
            for (var i = 0; i < Count; i++)
            {
                var layer = i % 3; // 0: distant stars, 1: mid motes, 2: foreground bokeh
                var speed = layer == 0 ? 0.012 + rng.NextDouble() * 0.025 : layer == 1 ? 0.025 + rng.NextDouble() * 0.045 : 0.04 + rng.NextDouble() * 0.07;
                var size = layer == 0 ? 0.6 + rng.NextDouble() * 1.1 : layer == 1 ? 1.2 + rng.NextDouble() * 1.8 : 2.2 + rng.NextDouble() * 2.4;
                _dust[i] = (rng.NextDouble(), rng.NextDouble(), speed, size, rng.NextDouble() * 6.28, layer);
            }
        }

        public void Draw(DrawingContext dc, VisualFrame f)
        {
            var s = f.Spectrum;
            var lift = 0.35 + 2.4 * s.High + 1.6 * s.Bass + 1.2 * s.Beat + (f.Playing ? 0.35 : 0);
            for (var i = 0; i < Count; i++)
            {
                ref var d = ref _dust[i];
                d.Y -= d.Speed * f.Dt * lift;
                if (d.Y < -0.03)
                {
                    d.Y = 1.03;
                    d.X = (d.X * 7.31 + 0.37) % 1;
                }
                var sway = (0.015 + 0.015 * d.Layer) * Math.Sin(f.Time * (0.45 + 0.2 * d.Layer) + d.Phase);
                var x = (d.X + sway) * f.Width;
                var twinkle = 0.35 + 0.65 * (0.5 + 0.5 * Math.Sin(f.Time * (1.1 + 0.6 * d.Layer) + d.Phase));
                var energy = d.Layer == 0 ? s.High : d.Layer == 1 ? s.Mid : s.Bass + 0.7 * s.Beat;
                var baseAlpha = d.Layer == 2 ? 0.38 : 0.56;
                var alpha = Math.Min(0.88, baseAlpha * twinkle * (0.5 + 1.8 * energy + 0.7 * s.Beat));
                var size = d.Size * (1 + (d.Layer == 2 ? 1.15 : 0.65) * s.Beat + 0.75 * energy);
                var c = f.Dark ? Mix(f.Colours[i % 4], Colors.White, d.Layer == 0 ? 0.65 : 0.45) : f.Colours[i % 4];
                dc.DrawEllipse(Solid(c, alpha), null, new Point(x, d.Y * f.Height), size, size);
            }
        }
    }

    /// <summary>Stacked wavy lines: each is a moment of the spectrum, the newest in front, mirrored so the middle stands tallest.
    /// They travel back continuously, and the front one is the sound as it is now.</summary>
    private sealed class StackedWaves : IVisualizer
    {
        private const int Rows = 30;
        private const int Points = 96;
        private const double Every = 0.07; // seconds between one line and the next
        private readonly float[][] _history = [.. Enumerable.Range(0, Rows).Select(_ => new float[SpectrumAnalyzer.Bands])];
        private readonly float[] _live = new float[SpectrumAnalyzer.Bands];
        private double _since;
        private int _made;

        public void Draw(DrawingContext dc, VisualFrame f)
        {
            if (f.Playing)
            {
                var ease = (float)Math.Min(1, f.Dt * 20);
                for (var b = 0; b < _live.Length; b++)
                    _live[b] += (f.Spectrum.Levels[b] - _live[b]) * ease;
                _since += f.Dt;
                if (_since >= Every)
                {
                    _since = Math.Min(_since - Every, Every); // a long pause does not pile lines up
                    var oldest = _history[0];
                    Array.Copy(_history, 1, _history, 0, Rows - 1);
                    Array.Copy(_live, oldest, _live.Length);
                    _history[Rows - 1] = oldest;
                    _made++;
                }
            }
            var travelled = Math.Min(1, _since / Every);
            var width = f.Width * 0.72;
            var left = (f.Width - width) / 2;
            var top = f.Height * 0.16;
            var gap = f.Height * 0.68 / Rows;
            var baseLine = f.Dark ? Colors.White : Color.FromRgb(20, 20, 26);
            var under = f.Dark ? Color.FromRgb(10, 10, 15) : Color.FromRgb(241, 242, 248);
            var fill = Solid(under, 0.58); // hides most of the lines behind
            for (var row = 0; row <= Rows; row++)
            {
                var levels = row == Rows ? _live : _history[row];
                var seed = _made + row;
                var y = top + (row + 1 - travelled) * gap;
                var depth = Math.Min(1, (row + 1 - travelled) / Rows);
                var geometry = new StreamGeometry();
                using (var g = geometry.Open())
                {
                    g.BeginFigure(new Point(left, y), true, false);
                    for (var i = 1; i <= Points; i++)
                    {
                        var t = i / (double)Points;
                        var fromMiddle = Math.Abs(t - 0.5) * 2;
                        var at = fromMiddle * (SpectrumAnalyzer.Bands * 0.72);
                        var low = (int)at;
                        var high = Math.Min(low + 1, SpectrumAnalyzer.Bands - 1);
                        var level = levels[low] + (levels[high] - levels[low]) * (at - low);
                        var envelope = Math.Pow(Math.Max(0, 1 - fromMiddle), 0.78);
                        var ripple = 0.8 + 0.2 * Math.Sin(i * 0.7 + seed * 2.1);
                        g.LineTo(new Point(left + t * width, y - level * envelope * ripple * gap * 8), true, true);
                    }
                }
                geometry.Freeze();
                var fade = row == 0 ? 1 - travelled : row == Rows ? Math.Max(0.35, travelled) : 1; // in at the front, out at the back
                var tint = Mix(baseLine, f.Colours[seed % 4], 0.25 + 0.55 * depth * (0.4 + 0.6 * f.Spectrum.Beat));
                if (row == Rows)
                {
                    var glow = new Pen(Solid(tint, 0.18 + 0.3 * f.Spectrum.Beat), 7);
                    glow.Freeze();
                    dc.DrawGeometry(null, glow, geometry);
                }
                var pen = new Pen(Solid(tint, (0.12 + 0.55 * depth) * fade), row >= Rows - 2 ? 1.9 : 1.2);
                pen.Freeze();
                dc.DrawGeometry(fill, pen, geometry);
            }
        }
    }

    /// <summary>Large overlapping washes of the cover's colours that turn slowly and surge with the music.</summary>
    private sealed class ColourField : IVisualizer
    {
        private const int WashCount = 6;
        private readonly RadialGradientBrush[] _brushes = new RadialGradientBrush[WashCount];
        private readonly RotateTransform[] _rotations = new RotateTransform[WashCount];
        private double _angle;

        public ColourField()
        {
            for (var i = 0; i < WashCount; i++)
            {
                _brushes[i] = new RadialGradientBrush
                {
                    GradientStops = [new GradientStop(Colors.Transparent, 0), new GradientStop(Colors.Transparent, 0.55), new GradientStop(Colors.Transparent, 1)],
                };
                _rotations[i] = new RotateTransform();
            }
        }

        public bool Soft => true;

        public void Draw(DrawingContext dc, VisualFrame f)
        {
            var s = f.Spectrum;
            _angle += f.Dt * (0.14 + 0.95 * s.Mid + 0.75 * s.Beat);
            var side = Math.Max(f.Width, f.Height);
            var levels = new[] { s.Bass, s.Mid, s.High, s.Beat, s.Bass * 0.8 + s.Mid * 0.2, s.High * 0.6 + s.Beat * 0.4 };
            var peakAlpha = f.Dark ? 0.52 : 0.46;
            for (var i = 0; i < WashCount; i++)
            {
                var a = _angle * (i % 2 == 0 ? 1 : -0.72) + i * 1.15;
                var centre = new Point(f.Width / 2 + Math.Cos(a) * f.Width * 0.34, f.Height / 2 + Math.Sin(a * 1.28) * f.Height * 0.32);
                var c = f.Colours[i % 4];
                var stops = _brushes[i].GradientStops;
                var alpha = (byte)(255 * Math.Min(0.85, peakAlpha * (0.75 + 0.45 * levels[i])));
                stops[0].Color = Color.FromArgb(alpha, c.R, c.G, c.B);
                stops[1].Color = Color.FromArgb((byte)(alpha * 0.42), c.R, c.G, c.B);
                stops[2].Color = Color.FromArgb(0, c.R, c.G, c.B);

                _rotations[i].Angle = a * 40;
                _rotations[i].CenterX = centre.X;
                _rotations[i].CenterY = centre.Y;
                dc.PushTransform(_rotations[i]);
                var r = side * (0.18 + 0.30 * levels[i]);
                dc.DrawEllipse(_brushes[i], null, centre, r * 1.55, r * 0.72);
                dc.Pop();
            }
        }
    }

    /// <summary>Concentric broken-arc rings rotating at alternating speeds with 4-colour palette cycling, bass-reactive thickness, and radial bloom.</summary>
    private sealed class OrbitalGrooves : IVisualizer
    {
        private const int Rings = 18;
        private readonly RadialGradientBrush _bloomA = new()
        {
            GradientStops = [new GradientStop(Colors.Transparent, 0), new GradientStop(Colors.Transparent, 1)],
        };
        private readonly RadialGradientBrush _bloomB = new()
        {
            GradientStops = [new GradientStop(Colors.Transparent, 0), new GradientStop(Colors.Transparent, 1)],
        };
        private double _phase;

        public void Draw(DrawingContext dc, VisualFrame f)
        {
            var s = f.Spectrum;
            _phase += f.Dt * (0.35 + 1.1 * s.Mid + 0.6 * s.Beat + (f.Playing ? 0.25 : 0));
            var cx = f.Width * 0.5;
            var cy = f.Height * 0.48;
            var centre = new Point(cx, cy);
            var maxR = Math.Min(f.Width, f.Height) * 0.48;
            var scaleW = Math.Max(0.6, f.Width / 420.0);
            var alphaScale = f.Dark ? 0.92 : 0.78;

            // Soft radial bloom at the centre
            var cA = f.Colours[0];
            var cC = f.Colours[2];
            _bloomA.GradientStops[0].Color = Color.FromArgb((byte)(255 * Math.Min(0.4, (0.12 + 0.14 * s.Bass + 0.08 * s.Beat) * alphaScale)), cA.R, cA.G, cA.B);
            _bloomA.GradientStops[1].Color = Color.FromArgb(0, cA.R, cA.G, cA.B);
            dc.DrawEllipse(_bloomA, null, centre, maxR * 0.85, maxR * 0.85);

            _bloomB.GradientStops[0].Color = Color.FromArgb((byte)(255 * Math.Min(0.32, (0.08 + 0.12 * s.High) * alphaScale)), cC.R, cC.G, cC.B);
            _bloomB.GradientStops[1].Color = Color.FromArgb(0, cC.R, cC.G, cC.B);
            dc.DrawEllipse(_bloomB, null, centre, maxR * 0.52, maxR * 0.52);

            var arcSpan = (0.35 + s.Mid * 1.4) * Math.PI * 0.5;
            var isLargeArc = arcSpan > Math.PI;
            var baseThick = (1.1 + s.Bass * 2.1) * scaleW;
            var arcThick = (2.2 + s.High * 3.0) * scaleW;
            var arcAlpha = (0.28 + s.High * 0.35) * alphaScale;

            for (var i = 1; i <= Rings; i++)
            {
                var t = i / (double)Rings;
                var baseR = maxR * (0.16 + t * 0.84);
                var band = i % 3 == 0 ? s.Bass : i % 3 == 1 ? s.Mid : s.High;
                var r = baseR + band * (maxR * 0.042) + s.Beat * (maxR * 0.016);
                var c = f.Colours[i & 3];
                if (f.Dark)
                    c = Mix(c, Colors.White, 0.12);

                var basePen = new Pen(Solid(c, (0.11 + (1 - t) * 0.22 + s.Mid * 0.16) * alphaScale), baseThick);
                basePen.Freeze();
                dc.DrawEllipse(null, basePen, centre, r, r);

                var start = _phase * (i % 2 == 0 ? 0.35 : -0.25) + i * 0.85;
                var end = start + arcSpan;
                var p0 = new Point(cx + Math.Cos(start) * r, cy + Math.Sin(start) * r);
                var p1 = new Point(cx + Math.Cos(end) * r, cy + Math.Sin(end) * r);

                var geom = new StreamGeometry();
                using (var ctx = geom.Open())
                {
                    ctx.BeginFigure(p0, false, false);
                    ctx.ArcTo(p1, new Size(r, r), 0, isLargeArc, SweepDirection.Clockwise, true, false);
                }
                geom.Freeze();

                var glowPen = new Pen(Solid(c, arcAlpha * 0.3), arcThick * 2.6) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
                glowPen.Freeze();
                dc.DrawGeometry(null, glowPen, geom);

                var arcPen = new Pen(Solid(c, arcAlpha), arcThick) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
                arcPen.Freeze();
                dc.DrawGeometry(null, arcPen, geom);

                if (i % 4 == 0)
                {
                    var dotR = (2.2 + s.High * 2.0) * scaleW;
                    dc.DrawEllipse(Solid(c, (0.45 + s.High * 0.45) * alphaScale), null, p1, dotR, dotR);
                }
            }
        }
    }
}
