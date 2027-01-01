namespace DiscusDesktop.Core;

/// <summary>Which visualizer presets can be chosen.</summary>
public static class VisualizerPresets
{
    /// <summary>The order they are offered in: first the ones of every Discus app, in its order, then Disctop's own four.</summary>
    public static readonly IReadOnlyList<VisualizerPreset> InOrder =
    [
        VisualizerPreset.Grooves, VisualizerPreset.OrbitalGrooves, VisualizerPreset.Landscape, VisualizerPreset.Ink, VisualizerPreset.Aurora,
        VisualizerPreset.Ripples, VisualizerPreset.LcdPixels, VisualizerPreset.Particles, VisualizerPreset.Bars,
        VisualizerPreset.UnknownPleasures, VisualizerPreset.ColourField, VisualizerPreset.Plasma, VisualizerPreset.Warp,
        VisualizerPreset.MilkDrop,
    ];

    /// <summary>The full-screen visual that also draws this preset behind the player; null for one the backdrop draws itself.</summary>
    public static ScreenVisual? OnChip(VisualizerPreset preset) => preset switch
    {
        VisualizerPreset.Grooves => ScreenVisual.Grooves,
        VisualizerPreset.Landscape => ScreenVisual.Landscape,
        VisualizerPreset.Ink => ScreenVisual.Ink,
        VisualizerPreset.Aurora => ScreenVisual.Aurora,
        VisualizerPreset.Ripples => ScreenVisual.Ripples,
        VisualizerPreset.Bars => ScreenVisual.Bars,
        VisualizerPreset.MilkDrop => ScreenVisual.MilkDrop,
        _ => null,
    };

    /// <summary>How far the levels go for each <see cref="Reactivity"/>.</summary>
    public static float Gain(Reactivity reactivity) => reactivity switch
    {
        Reactivity.Calm => 0.65f,
        Reactivity.Vivid => 1.35f,
        _ => 1f,
    };

    /// <summary>Every preset, without the two computed ones (Plasma, Warp) while effects are reduced.</summary>
    public static IReadOnlyList<VisualizerPreset> Available(bool reduced) =>
        InOrder.Where(p => !reduced || p is not (VisualizerPreset.Plasma or VisualizerPreset.Warp or VisualizerPreset.MilkDrop)).ToList();

    /// <summary>The preset <paramref name="by"/> places on from <paramref name="current"/>, going round.</summary>
    public static VisualizerPreset Step(VisualizerPreset current, int by, bool reduced)
    {
        var list = Available(reduced);
        var at = 0;
        while (at < list.Count && list[at] != current)
            at++;
        if (at == list.Count) // not on offer just now: start from an end
            at = by > 0 ? -1 : 0;
        return list[((at + by) % list.Count + list.Count) % list.Count];
    }
}

/// <summary>The pixels of the two computed presets: small premultiplied BGRA pictures that the app stretches over the window.
/// <paramref name="colours"/> is always four colours.</summary>
public static class LowResVisuals
{
    public const int Width = 128, Height = 72;

    /// <summary>Slowly warping bands of the four colours: multi-octave sine waves bent by each other with beat-reactive crests.</summary>
    public static void Plasma(byte[] bgra, double time, double bass, double mid, double beat,
        IReadOnlyList<(byte R, byte G, byte B)> colours, double alpha)
    {
        var bend = 0.65 + 1.8 * bass + 0.45 * beat;
        var a = (byte)(255 * Math.Clamp(alpha * (0.82 + 0.28 * mid + 0.24 * beat), 0, 1));
        var crestBoost = 0.14 * beat;
        for (var y = 0; y < Height; y++)
        {
            var v = (double)y / Height * 2 - 1;
            var sinV = Math.Sin(2.1 * v + time * 0.7);
            for (var x = 0; x < Width; x++)
            {
                var u = ((double)x / Width * 2 - 1) * 1.6;
                var wu = u + 0.26 * bend * sinV;
                var wv = v + 0.26 * bend * Math.Sin(1.7 * u - time * 0.5);
                var sum = Math.Sin(2.4 * wu + time * 0.6)
                    + Math.Sin(3.1 * wv - time * 0.8)
                    + Math.Sin(2.0 * (wu + wv) + time * 0.4)
                    + Math.Sin(4.2 * Math.Sqrt(wu * wu + wv * wv) - time * 1.25 - beat * 1.3);
                var at = (sum + 4) / 8 * 3.999; // between two neighbouring colours of the four
                var i = (int)at;
                var f = at - i;
                var (p, q) = (colours[i & 3], colours[(i + 1) & 3]);
                var highlight = 1.0 + crestBoost * Math.Max(0, sum * 0.25);
                var o = (y * Width + x) * 4;
                bgra[o] = (byte)(Math.Min(255, (p.B + (q.B - p.B) * f) * highlight) * a / 255);
                bgra[o + 1] = (byte)(Math.Min(255, (p.G + (q.G - p.G) * f) * highlight) * a / 255);
                bgra[o + 2] = (byte)(Math.Min(255, (p.R + (q.R - p.R) * f) * highlight) * a / 255);
                bgra[o + 3] = a;
            }
        }
    }

    /// <summary>One frame of feedback: the last picture is drawn again a little bigger, turned and fainter.</summary>
    public static void Warp(byte[] from, byte[] to, double zoom, double angle, double keep)
    {
        var (cos, sin) = (Math.Cos(angle) / zoom, Math.Sin(angle) / zoom);
        const double cx = (Width - 1) / 2.0, cy = (Height - 1) / 2.0;
        for (var y = 0; y < Height; y++)
            for (var x = 0; x < Width; x++)
            {
                var (dx, dy) = (x - cx, y - cy);
                var sx = Math.Clamp(cx + dx * cos - dy * sin, 0, Width - 1.001);
                var sy = Math.Clamp(cy + dx * sin + dy * cos, 0, Height - 1.001);
                var (ix, iy) = ((int)sx, (int)sy);
                var (fx, fy) = (sx - ix, sy - iy);
                var s = (iy * Width + ix) * 4;
                var d = (y * Width + x) * 4;
                for (var c = 0; c < 4; c++)
                {
                    var top = from[s + c] + (from[s + 4 + c] - from[s + c]) * fx;
                    var low = from[s + Width * 4 + c] + (from[s + Width * 4 + 4 + c] - from[s + Width * 4 + c]) * fx;
                    to[d + c] = (byte)((top + (low - top) * fy) * keep); // rounds down, so trails always die out
                }
            }
    }

    /// <summary>A soft radial-falloff orb of one colour blended smoothly over the buffer, for the warp to carry away.</summary>
    public static void Dot(byte[] bgra, double x, double y, int radius, (byte R, byte G, byte B) colour, double alpha)
    {
        var r = Math.Max(1, radius);
        var maxR2 = (r + 0.5) * (r + 0.5);
        var baseA = Math.Clamp(alpha, 0, 1);
        for (var py = Math.Max(0, (int)y - r); py <= Math.Min(Height - 1, (int)y + r); py++)
        {
            var dy = py - y;
            for (var px = Math.Max(0, (int)x - r); px <= Math.Min(Width - 1, (int)x + r); px++)
            {
                var dx = px - x;
                var d2 = dx * dx + dy * dy;
                if (d2 >= maxR2)
                    continue;
                var falloff = 1.0 - d2 / maxR2;
                var a = (int)(255 * baseA * falloff * falloff);
                if (a <= 0)
                    continue;
                var o = (py * Width + px) * 4;
                bgra[o] = (byte)Math.Min(255, bgra[o] + colour.B * a / 255);
                bgra[o + 1] = (byte)Math.Min(255, bgra[o + 1] + colour.G * a / 255);
                bgra[o + 2] = (byte)Math.Min(255, bgra[o + 2] + colour.R * a / 255);
                bgra[o + 3] = (byte)Math.Min(255, bgra[o + 3] + a);
            }
        }
    }
}
