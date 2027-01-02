namespace DiscusDesktop.Core;

/// <summary>The full-screen visualizers, in the order they are offered. Saved by name.</summary>
public enum ScreenVisual
{
    Grooves,
    Orbit,
    Landscape,
    Ink,
    Aurora,
    Ripples,
    Pixels,
    Particles,
    Bars,
    MilkDrop,
    Memories,
}

public static class ScreenVisuals
{
    public static ScreenVisual Parse(string? name) =>
        Enum.TryParse<ScreenVisual>(name, ignoreCase: true, out var v) && Enum.IsDefined(v) ? v : ScreenVisual.Grooves;

    public static string Name(ScreenVisual visual) => visual switch
    {
        ScreenVisual.Orbit => "Orbital Grooves",
        ScreenVisual.Pixels => "LCD Pixels",
        _ => visual.ToString(),
    };

    public static ScreenVisual Step(ScreenVisual from, int by)
    {
        var count = Enum.GetValues<ScreenVisual>().Length;
        return (ScreenVisual)((((int)from + by) % count + count) % count);
    }

    /// <summary>The four colours the visuals draw with: the chosen accent with harmonic counterparts, else the cover's with any
    /// missing or too-similar slots filled by harmonic shifts, else copper. Each is made light enough to be seen on black.</summary>
    public static (byte R, byte G, byte B)[] Colours(IReadOnlyList<(byte R, byte G, byte B)> cover, (byte R, byte G, byte B)? accent)
    {
        if (accent is null && cover.Count > 0)
        {
            var picked = new List<(byte R, byte G, byte B)>(4) { Lift(cover[0]) };
            for (var i = 1; i < cover.Count && picked.Count < 4; i++)
            {
                var next = Lift(cover[i]);
                if (picked.All(p => CoverPalette.Distance(p, next) >= 42))
                    picked.Add(next);
            }
            if (picked.Count < 2)
                picked.Add(Lift(ShiftHue(picked[0], 32, 0.08)));
            if (picked.Count < 3)
                picked.Add(Lift(ShiftHue(picked[0], -40, -0.05)));
            if (picked.Count < 4)
                picked.Add(Lift(CoverPalette.Shade(ShiftHue(picked[0], 18, 0.06), 0.38)));
            return [.. picked];
        }
        var c = Lift(accent ?? (0xE3, 0xA0, 0x6B));
        return
        [
            c,
            Lift(ShiftHue(c, 32, 0.06)),
            Lift(ShiftHue(c, -42, -0.08)),
            Lift(CoverPalette.Shade(ShiftHue(c, 16, 0.04), 0.42)),
        ];
    }

    /// <summary>Rotates hue by <paramref name="degrees"/> and nudges saturation, keeping luminance balanced.</summary>
    public static (byte R, byte G, byte B) ShiftHue((byte R, byte G, byte B) c, double degrees, double satDelta = 0)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
        var l = (max + min) * 0.5;
        var d = max - min;
        if (d < 1e-4)
        {
            // Achromatic: give it a subtle warm/cool tint based on shift direction instead of leaving all 4 slots identical grey.
            var tint = Math.Clamp(l + (degrees > 0 ? 0.12 : -0.12), 0.15, 0.92);
            return degrees >= 0
                ? ((byte)(tint * 255), (byte)(tint * 235), (byte)(tint * 210))
                : ((byte)(tint * 210), (byte)(tint * 230), (byte)(tint * 255));
        }
        var s = l > 0.5 ? d / (2.0 - max - min) : d / (max + min);
        double h;
        if (max == r) h = ((g - b) / d + (g < b ? 6 : 0)) / 6.0;
        else if (max == g) h = ((b - r) / d + 2) / 6.0;
        else h = ((r - g) / d + 4) / 6.0;

        h = ((h + degrees / 360.0) % 1.0 + 1.0) % 1.0;
        s = Math.Clamp(s + satDelta, 0.18, 0.95);
        l = Math.Clamp(l, 0.25, 0.82);

        var q = l < 0.5 ? l * (1 + s) : l + s - l * s;
        var p = 2 * l - q;
        static double Channel(double p, double q, double t)
        {
            t = ((t % 1.0) + 1.0) % 1.0;
            if (t < 1.0 / 6) return p + (q - p) * 6 * t;
            if (t < 0.5) return q;
            if (t < 2.0 / 3) return p + (q - p) * (2.0 / 3 - t) * 6;
            return p;
        }
        return ((byte)Math.Round(Channel(p, q, h + 1.0 / 3) * 255),
                (byte)Math.Round(Channel(p, q, h) * 255),
                (byte)Math.Round(Channel(p, q, h - 1.0 / 3) * 255));
    }

    private const double Brightest = 170; // the least a colour's strongest channel may be

    private static (byte R, byte G, byte B) Lift((byte R, byte G, byte B) c)
    {
        var top = Math.Max(c.R, Math.Max(c.G, c.B));
        if (top >= Brightest)
            return c;
        if (top < 8) // black has no hue to keep
            return ((byte)Brightest, (byte)Brightest, (byte)Brightest);
        var k = Brightest / top;
        return ((byte)(c.R * k), (byte)(c.G * k), (byte)(c.B * k));
    }
}

/// <summary>What the sound does to a visual, one frame at a time. A beat may move and swell things (<see cref="Pulse"/>); the
/// brightness of the whole picture follows only <see cref="Light"/>, which is far too slow to flash.</summary>
public sealed class VisualMotion
{
    /// <summary>The most <see cref="Light"/> changes in a second.</summary>
    public const double LightPerSecond = 0.4;

    private double _going;

    /// <summary>A clock that runs faster with louder music and stands still when it is paused.</summary>
    public double Flow { get; private set; }
    /// <summary>0 to 1: a beat with its edge taken off.</summary>
    public double Pulse { get; private set; }
    /// <summary>0 to 1: how loud it has been lately.</summary>
    public double Light { get; private set; } = 0.4;

    /// <summary>Nothing moves any more: the music stopped a while ago.</summary>
    public bool Still => _going <= 0 && Pulse <= 0;

    /// <param name="calm">Reduced effects: a slow, even drift that no beat touches.</param>
    public void Step(double dt, double bass, double mid, double high, double beat, bool playing, bool calm)
    {
        _going = Math.Clamp(_going + (playing ? dt : -dt) / 1.2, 0, 1);
        var loud = calm ? 0.4 : 0.5 * bass + 0.3 * mid + 0.2 * high;
        Light += Math.Clamp(loud - Light, -LightPerSecond * dt, LightPerSecond * dt);
        var targetPulse = calm || !playing ? 0 : Math.Clamp(beat, 0, 1);
        if (targetPulse > Pulse)
            Pulse += (targetPulse - Pulse) * (1 - Math.Exp(-dt * 24));
        else
            Pulse *= Math.Exp(-dt * 4.5);
        if (calm || (!playing && Pulse < 0.002))
            Pulse = 0;
        Flow += dt * _going * (calm ? 0.35 : 0.3 + 1.5 * Light + 0.35 * bass + 0.45 * Pulse);
    }
}

/// <summary>The last four seconds of the spectrum as a small picture: 48 bands across, 128 moments down, the newest first. The visuals
/// read it to let sound travel.</summary>
public sealed class SpectrumHistory
{
    public const int Bands = 48, Rows = 128, Stride = Bands * 4;
    public const double RowsPerSecond = 30;

    /// <summary>Blue, green, red and an unused byte for each cell. Red is the level; green is how much stronger the low notes are than lately, with the edges taken off (128 is the same), the same across a row.</summary>
    public byte[] Pixels { get; } = new byte[Stride * Rows];
    /// <summary>Rows added so far, with the part of the next that has passed.</summary>
    public double Count { get; private set; }

    /// <summary>Moves on; true when <see cref="Pixels"/> changed.</summary>
    public bool Advance(double dt, IReadOnlyList<float> levels)
    {
        var before = (long)Count;
        Count += dt * RowsPerSecond;
        var rows = (int)Math.Min(Rows, (long)Count - before);
        for (var i = 0; i < rows; i++)
            Add(levels);
        return rows > 0;
    }

    private double _low, _swell, _lately;
    private readonly double[] _bandAvg = new double[Bands];

    private void Add(IReadOnlyList<float> levels)
    {
        // twice smoothed, about a quarter of a second: a wave made of it bends a picture without tearing it
        _low += 0.35 * (Math.Clamp((levels[1] + levels[4] + 0.7 * levels[9]) / 2.7, 0, 1) - _low);
        _swell += 0.35 * (_low - _swell);
        _lately += 0.06 * (_swell - _lately);
        Buffer.BlockCopy(Pixels, 0, Pixels, Stride, Stride * (Rows - 1));
        for (var b = 0; b < Bands; b++)
        {
            // a little of the neighbours, so that shapes made of the bands are rounded
            var v = (levels[Math.Max(0, b - 1)] + 2 * levels[b] + levels[Math.Min(Bands - 1, b + 1)]) / 4;
            var onset = Math.Clamp((v - _bandAvg[b]) * 2.2, 0, 1);
            _bandAvg[b] += 0.22 * (v - _bandAvg[b]);
            Pixels[b * 4] = (byte)(255 * onset);
            Pixels[b * 4 + 2] = (byte)(255 * Math.Clamp(v, 0, 1));
            Pixels[b * 4 + 1] = (byte)(255 * Math.Clamp(0.5 + 1.2 * (_swell - _lately), 0, 1));
        }
    }
}
