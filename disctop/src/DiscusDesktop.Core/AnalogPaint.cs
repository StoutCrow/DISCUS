namespace DiscusDesktop.Core;

/// <summary>A painted picture for one part of an analog deck: premultiplied 32-bit BGRA, and the place it covers in the deck's units.</summary>
public sealed record AnalogPicture(double X, double Y, double Width, double Height, int PixelWidth, int PixelHeight, byte[] Bgra);

/// <summary>Paints the parts of the analog decks pixel by pixel at the size they are shown, so they are sharp on any screen and a
/// frame only has to turn finished pictures. Light falls from the upper left and stays there while a disc turns, as on a real one.
/// Pure sums, safe on any thread.</summary>
public static class AnalogPaint
{
    /// <summary>Pixels per unit are kept to this, about 1,250 pixels of height: more could not be seen, and costs memory.</summary>
    public const double MaxScale = 5;

    private const double Rx = AnalogDecks.RecordX, Ry = AnalogDecks.RecordY;
    private const double Px = AnalogDecks.PivotX, Py = AnalogDecks.PivotY;

    // ---- record player ----

    /// <summary>The platter and the record on it, with its light. The machine around it is <see cref="AnalogMachine"/>'s.</summary>
    public static AnalogPicture Platter(double scale, RecordColour vinyl) => Paint(Rx - 122, Ry - 122, 246, 246, scale, (x, y, s) =>
    {
        var ink = new Ink();
        // platter
        double dx = x - Rx, dy = y - Ry, r = Math.Sqrt(dx * dx + dy * dy), a = Math.Atan2(dy, dx);
        ink.Over(0x000000, 0.5 * Soft(Length(x - Rx - 3, y - Ry - 4) - 114, 7));
        ink.Over(Mix(0x55555A, 0xD6D6DC, 0.5 + 0.5 * Math.Cos(2 * (a + 0.8))), Cover(r - 115, s));
        ink.Over(0x151517, Cover(r - 113, s));
        var dot = Math.Abs(Frac(a / Math.Tau * 120) - 0.5) - 0.22;
        ink.Over(0xE8E8EC, 0.75 * Cover(Math.Max(Math.Abs(r - 110.6) - 0.9, dot * Math.Tau * 110 / 120), s));

        // record: fine grooves, the smooth gaps between songs, and light lying across them
        var onRecord = Cover(r - AnalogDecks.RecordRadius, s);
        if (onRecord > 0)
        {
            var groove = Noise(r * Math.Min(2.6, s * 0.8), 7);
            var gap = 0.0;
            foreach (var g in new[] { 88.0, 77.5, 68.0, 57.0 })
                gap = Math.Max(gap, Cover(Math.Abs(r - g) - 0.45, s));
            if (r is < 46.5 or > 102.5)
                gap = 1; // the run-in and run-out
            var sheen = Math.Pow(Math.Abs(Math.Cos(a + 0.86)), 14) + 0.45 * Math.Pow(Math.Abs(Math.Cos(a - 0.62)), 34);
            var fade = Math.Clamp((r - 40) / 30, 0, 1);
            var light = 0.045 + 0.05 * groove * (1 - gap) + sheen * fade * (0.20 + 0.20 * groove * (1 - gap));
            ink.Over(Mix(vinyl.Dark, vinyl.Light, light), onRecord);
            ink.Over(0xFFFFFF, 0.22 * Edge(r - AnalogDecks.RecordRadius, 0.9, s) * Lit(dx, dy));
        }
        return ink;
    });

    /// <summary>What turns on the record: a barely visible change of light, and the rim of the label.</summary>
    public static AnalogPicture RecordTurning(double scale) => Paint(Rx - 106, Ry - 106, 212, 212, scale, (x, y, s) =>
    {
        var ink = new Ink();
        double dx = x - Rx, dy = y - Ry, r = Math.Sqrt(dx * dx + dy * dy), a = Math.Atan2(dy, dx);
        var on = Cover(r - 104, s) * Cover(43 - r, s);
        var fleck = Math.Pow(Noise(r * 0.8 + 50, (a + Math.PI) * 5), 7);
        ink.Over(0xFFFFFF, on * (0.05 * Math.Pow(Math.Max(0, Math.Cos(a)), 6) + 0.08 * fleck * Seam(a)));
        ink.Over(0xEDE6D6, Cover(r - AnalogDecks.LabelRadius, s));
        return ink;
    });

    /// <summary>The arm hanging straight down from its pivot, weight and needle head included.</summary>
    public static AnalogPicture Arm(double scale) => Paint(Px - 22, Py - 36, 44, 212, scale, (x, y, s) =>
    {
        var ink = new Ink();
        double dx = x - Px, dy = y - Py;
        Tube(ref ink, dx, s, Box(dx, dy, -7.5, -34, 15, 20, 3), 7.5, 0x2B2B2F, 0x9A9AA2); // weight
        Tube(ref ink, dx, s, Box(dx, dy, -2.6, -16, 5.2, 160, 2.6), 2.6, 0x6C6C72, 0xFAFAFC); // tube
        Disc(ref ink, x, y, s, Px, Py, 12, 0x3A3A3F, 0x8E8E96);
        Disc(ref ink, x, y, s, Px, Py, 6.5, 0x9C9CA3, 0xF4F4F7);
        Tube(ref ink, dx, s, Box(dx, dy, -4, 136, 8, 8, 1.5), 4, 0x55555A, 0xD0D0D6); // collar
        Tube(ref ink, dx, s, Box(dx, dy, -8, 143, 16, 25, 3), 8, 0x1E1E21, 0x5D5D65); // head
        ink.Over(0xE8833A, Cover(Box(dx, dy, -4.5, 160, 9, 6, 1.2), s)); // cartridge
        Tube(ref ink, dx, s, Box(dx, dy, 8, 147, 8, 2.4, 1.2), 14, 0x8A8A90, 0xE2E2E6); // finger lift
        return ink;
    });

    /// <summary>The shadow under the arm, drawn a little to the lower right of it.</summary>
    public static AnalogPicture ArmShadow(double scale) => Paint(Px - 26, Py - 40, 52, 220, Math.Min(scale, 2), (x, y, s) =>
    {
        var ink = new Ink();
        double dx = x - Px, dy = y - Py;
        var shape = Math.Min(Math.Min(Box(dx, dy, -7.5, -34, 15, 20, 3), Box(dx, dy, -2.6, -16, 5.2, 160, 2.6)), Box(dx, dy, -8, 143, 16, 25, 3));
        ink.Over(0x000000, 0.45 * Soft(shape, 4.5));
        return ink;
    });

    // ---- CD player ----

    private const double Dx = AnalogDecks.CdX, Dy = AnalogDecks.CdY;

    /// <summary>The well and the disc in it, with the rainbow that light makes on it, which stays where the light is.</summary>
    public static AnalogPicture CdWell(double scale) => Paint(Dx - 119, Dy - 119, 238, 238, scale, (x, y, s) =>
    {
        var ink = new Ink();
        double dx = x - Dx, dy = y - Dy, r = Math.Sqrt(dx * dx + dy * dy), a = Math.Atan2(dy, dx);
        ink.Over(Mix(0x08090A, 0x6A6E76, 0.5 + 0.5 * Math.Sin(a - 0.8)), Cover(r - 116.5, s)); // the well's bevelled rim
        ink.Over(0x0E0F11, Cover(r - 114, s));
        ink.Over(0x000000, 0.6 * Soft(Length(dx - 2, dy - 3) - 106, 5));

        var disc = Cover(r - 106, s);
        if (disc > 0)
        {
            var track = Noise(r * Math.Min(2.2, s * 0.8), 21);
            ink.Over(Mix(0xA9AEB6, 0xE9ECF1, 0.35 + 0.35 * Math.Cos(2 * (a + 0.95)) + 0.16 * (track - 0.5)), disc);
            foreach (var (at, wide, strong) in new[] { (-1.05, 0.44, 0.85), (2.09, 0.44, 0.7), (0.35, 0.22, 0.4), (-2.79, 0.22, 0.4) })
            {
                var off = Math.IEEERemainder(a - at, Math.Tau) / wide;
                if (Math.Abs(off) >= 1)
                    continue;
                var hue = 0.5 + 0.5 * off + 0.12 * (r - 76) / 30;
                var on = Math.Pow(1 - off * off, 1.5) * strong * Math.Clamp((r - 47) / 14, 0, 1) * Math.Clamp((106 - r) / 5, 0, 1);
                ink.Over(Spectrum(hue), disc * on * 0.8);
                ink.Over(0xFFFFFF, disc * on * 0.35 * Math.Exp(-off * off * 14));
            }
            ink.Over(0xFFFFFF, 0.75 * Edge(r - 106, 1.1, s) * Lit(dx, dy)); // clear rim
            ink.Over(0x3C4048, 0.35 * Cover(Math.Abs(r - 103.2) - 0.35, s));
            ink.Over(0x3C4048, 0.30 * Cover(Math.Abs(r - 47.4) - 0.6, s));
        }
        return ink;
    });

    /// <summary>What turns with the disc: faint streaks, so that the silver is seen to move.</summary>
    public static AnalogPicture CdTurning(double scale) => Paint(Dx - 106, Dy - 106, 212, 212, scale, (x, y, s) =>
    {
        var ink = new Ink();
        double dx = x - Dx, dy = y - Dy, r = Math.Sqrt(dx * dx + dy * dy), a = Math.Atan2(dy, dx);
        var on = Cover(r - 102, s) * Cover(48 - r, s);
        ink.Over(0xFFFFFF, on * 0.20 * Math.Pow(Math.Abs(Math.Cos(a * 1.5 + 0.4)), 10));
        ink.Over(0x20242C, on * 0.10 * Math.Pow(Math.Abs(Math.Sin(a * 1.5 + 0.4)), 10));
        // small print along the edge
        var letter = Noise((a + Math.PI) * 60, 3) > 0.42 && a is > -0.75 and < 0.75 ? 1 : 0;
        ink.Over(0x3A3F48, 0.28 * letter * Cover(Math.Abs(r - 97) - 1.1, s));
        return ink;
    });

    /// <summary>The clear middle of the disc and the spindle that holds it.</summary>
    public static AnalogPicture CdHub(double scale) => Paint(Dx - 22, Dy - 22, 44, 44, scale, (x, y, s) =>
    {
        var ink = new Ink();
        double dx = x - Dx, dy = y - Dy, r = Math.Sqrt(dx * dx + dy * dy), a = Math.Atan2(dy, dx);
        ink.Over(Mix(0xB9BEC6, 0xF6F8FA, 0.5 + 0.5 * Math.Cos(2 * (a + 0.9))), Cover(r - 19, s));
        ink.Over(0x6B717B, 0.6 * Cover(Math.Abs(r - 18.4) - 0.5, s));
        ink.Over(0x6B717B, 0.4 * Cover(Math.Abs(r - 14.5) - 0.4, s));
        ink.Over(Mix(0x1A1C20, 0x3A3E45, 0.5 - 0.5 * (dx + dy) / 14), Cover(r - 9.5, s));
        for (var i = 0; i < 3; i++)
        {
            var (sin, cos) = Math.SinCos(i * Math.Tau / 3);
            ink.Over(0xC8CCD3, Cover(Length(dx - 6.6 * cos, dy - 6.6 * sin) - 1.5, s));
        }
        ink.Over(0x0B0C0E, Cover(r - 2.6, s));
        return ink;
    });

    // ---- cassette ----

    private const double Lx = AnalogDecks.LeftReelX, Tx = AnalogDecks.RightReelX, Ty = AnalogDecks.ReelY;

    /// <summary>The shell, with the label see-through for the cover's colour behind it and the window open to the tape.</summary>
    public static AnalogPicture CassetteShell(double scale) => Paint(0, 0, AnalogDecks.Width, AnalogDecks.Height, scale, (x, y, s) =>
    {
        var ink = new Ink();
        ink.Over(0x000000, 0.45 * Soft(Box(x, y, 3, 30, 287, 197, 14), 6));
        var shell = Box(x, y, 0, 25, 290, 200, 12);
        var speck = Noise(x * 1.9, y * 1.9);
        ink.Over(Mix(0xB9B3A3, 0xECE8DC, 0.72 - 0.42 * (y - 25) / 200 + 0.05 * (speck - 0.5)), Cover(shell, s));
        ink.Over(0xFFFFFF, 0.65 * Edge(shell, 1.4, s) * Lit(x - 145, y - 125));
        ink.Over(0x4A4436, 0.45 * Edge(shell, 2.2, s) * Lit(145 - x, 125 - y));
        ink.Over(0x6B6554, 0.35 * Cover(Math.Abs(Box(x, y, 5, 30, 280, 190, 9)) - 0.35, s)); // the seam

        // the raised part around the tape's opening
        var foot = Trapezoid(x, y);
        ink.Over(0x3A3528, 0.35 * Soft(foot - 0.5, 2.5));
        ink.Over(Mix(0xA9A290, 0xD8D3C4, 0.8 - 0.6 * (y - 183) / 42), Cover(foot, s));
        ink.Over(0xFFFFFF, 0.5 * Edge(foot, 1, s) * (y < 190 ? 1 : 0.2));
        foreach (var (hx, hy, hr) in new[] { (100.0, 207.0, 6.0), (190.0, 207.0, 6.0), (124.0, 213.0, 3.6), (166.0, 213.0, 3.6) })
        {
            ink.Over(0xFFFFFF, 0.5 * Cover(Length(x - hx - 0.6, y - hy - 0.8) - hr - 0.4, s));
            ink.Over(0x17140F, Cover(Length(x - hx, y - hy) - hr, s));
        }
        foreach (var (hx, hy) in new[] { (12.0, 37.0), (278.0, 37.0), (12.0, 213.0), (278.0, 213.0), (145.0, 197.0) })
            Screw(ref ink, x, y, s, hx, hy);

        // label: the colour comes from behind; paper strip, lines and stripes on it
        var label = Cover(Box(x, y, 16, 41, 258, 128, 6), s);
        if (label > 0)
        {
            ink.Clear(label);
            ink.Over(0xFFFFFF, label * 0.10 * (1 - (y - 41) / 128));
            foreach (var (top, high, light) in new[] { (161.0, 2.5, 0.75), (156.0, 2.5, 0.45) })
                ink.Over(0xFFFFFF, label * light * Cover(Math.Abs(y - top - high / 2) - high / 2, s));
            var paper = Box(x, y, 26, 48, 238, 33, 3);
            ink.Over(0x000000, label * 0.25 * Soft(paper - 0.5, 2));
            ink.Over(Mix(0xEFEADB, 0xFBF9F1, 0.5 + 0.5 * Noise(x * 1.2, y * 1.2)), Cover(paper, s));
            ink.Over(0xC4574B, 0.7 * Cover(Math.Max(paper + 3, Math.Abs(y - 68.5) - 0.3), s));
            ink.Over(0x000000, 0.30 * Edge(Box(x, y, 16, 41, 258, 128, 6), 1, s));
        }

        var window = Window(x, y);
        ink.Over(0x0F0D0B, Cover(window - 2.4, s));
        ink.Over(0xFFFFFF, 0.25 * Cover(Math.Abs(window - 2.4) - 0.35, s));
        ink.Clear(Cover(window, s));
        return ink;
    });

    /// <summary>The dark inside behind the tape, seen through the window.</summary>
    public static AnalogPicture CassetteInside(double scale) => Paint(44, 87, 202, 72, scale, (x, y, s) =>
    {
        var ink = new Ink();
        ink.Over(Mix(0x141210, 0x37322C, 0.2 + 0.5 * (y - 89) / 68), Cover(Window(x, y) - 1, s));
        return ink;
    });

    /// <summary>A full reel of tape, centred; the deck shrinks it to what is wound.</summary>
    public static AnalogPicture TapePack(double scale) => Paint(-47, -47, 94, 94, scale, (x, y, s) =>
    {
        var ink = new Ink();
        double r = Length(x, y), a = Math.Atan2(y, x);
        var layer = Noise(r * Math.Min(2.4, s * 0.8), 63);
        var sheen = Math.Pow(Math.Abs(Math.Cos(a + 0.86)), 10);
        ink.Over(Mix(0x2C1A10, 0xA0765A, 0.18 + 0.16 * layer + sheen * (0.22 + 0.2 * layer)), Cover(r - AnalogDecks.FullReel, s));
        ink.Over(0x000000, 0.4 * Edge(r - AnalogDecks.FullReel, 1, s));
        return ink;
    });

    /// <summary>The toothed hub a reel turns on, centred.</summary>
    public static AnalogPicture ReelHub(double scale) => Paint(-22, -22, 44, 44, scale, (x, y, s) =>
    {
        var ink = new Ink();
        double r = Length(x, y), a = Math.Atan2(y, x);
        ink.Over(0x000000, 0.4 * Soft(r - 19.5, 2));
        ink.Over(Mix(0xC9C4B6, 0xFBFAF5, 0.85 - 0.5 * Math.Abs(r - 14) / 7), Cover(r - 19.5, s));
        ink.Over(0x8E8877, 0.6 * Cover(Math.Abs(r - 18.6) - 0.35, s));
        ink.Over(0x8E8877, 0.55 * Cover(Length(x - 15.6, y) - 1.5, s)); // where the tape's end is clamped
        ink.Over(0x100E0C, Cover(r - 11.5, s));
        for (var i = 0; i < 6; i++)
        {
            var (sin, cos) = Math.SinCos(i * Math.Tau / 6);
            double along = x * cos + y * sin, across = -x * sin + y * cos;
            ink.Over(0xEDEADF, Cover(Math.Max(Box(along, across, 7, -1.5, 6, 3, 0.8), r - 12.5), s));
        }
        return ink;
    });

    /// <summary>Light on the window, over the reels.</summary>
    public static AnalogPicture CassetteGlass(double scale) => Paint(44, 87, 202, 72, scale, (x, y, s) =>
    {
        var ink = new Ink();
        var glass = Cover(Window(x, y), s);
        ink.Over(0x000000, glass * 0.5 * Soft(-Window(x, y) - 1, 5));
        ink.Over(0xFFFFFF, glass * 0.13 * Math.Clamp((112 - y) / 18, 0, 1));
        var slant = x + (y - 89) * 0.7;
        ink.Over(0xFFFFFF, glass * 0.07 * (Cover(Math.Abs(slant - 175) - 11, s) + Cover(Math.Abs(slant - 195) - 3, s)));
        return ink;
    });

    // ---- shapes: each gives the distance to its edge in units, negative inside ----

    internal static double Length(double x, double y) => Math.Sqrt(x * x + y * y);

    internal static double Box(double x, double y, double left, double top, double width, double height, double corner)
    {
        double qx = Math.Abs(x - left - width / 2) - width / 2 + corner, qy = Math.Abs(y - top - height / 2) - height / 2 + corner;
        return Length(Math.Max(qx, 0), Math.Max(qy, 0)) + Math.Min(Math.Max(qx, qy), 0) - corner;
    }

    private static double Window(double x, double y) => Box(x, y, 46, 89, 198, 68, 34);

    private static double Trapezoid(double x, double y)
    {
        var side = Math.Abs(x - 145) - (71 + (y - 183) / 3);
        return Math.Max(Math.Max(183 - y, y - 225), side * 0.95);
    }

    private static void Screw(ref Ink ink, double x, double y, double s, double cx, double cy)
    {
        double dx = x - cx, dy = y - cy, r = Length(dx, dy);
        ink.Over(0x3A3528, 0.7 * Cover(r - 4.6, s));
        ink.Over(Mix(0x6F6F74, 0xDCDCE2, 0.5 - 0.09 * (dx + dy)), Cover(r - 3.9, s));
        double u = (dx + dy) * 0.707, v = (dx - dy) * 0.707;
        ink.Over(0x232326, Cover(Math.Max(Math.Min(Math.Abs(u), Math.Abs(v)) - 0.6, r - 2.8), s));
    }

    /// <summary>Turned metal: two bright and two dark quarters.</summary>
    private static void Disc(ref Ink ink, double x, double y, double s, double cx, double cy, double radius, int dark, int light)
    {
        double dx = x - cx, dy = y - cy, d = Length(dx, dy) - radius;
        ink.Over(Mix(dark, light, 0.5 + 0.5 * Math.Cos(2 * (Math.Atan2(dy, dx) + 0.8))), Cover(d, s));
        ink.Over(0xFFFFFF, 0.35 * Edge(d, 0.8, s) * Lit(dx, dy));
    }

    /// <summary>A round bar seen from above, brightest left of its middle.</summary>
    private static void Tube(ref Ink ink, double dx, double s, double shape, double half, int dark, int light)
    {
        var t = dx / half + 0.35;
        ink.Over(Mix(dark, light, Math.Exp(-t * t * 2.6)), Cover(shape, s));
    }

    // ---- light and colour ----

    /// <summary>How much of a pixel lies inside the edge at distance <paramref name="d"/>.</summary>
    internal static double Cover(double d, double scale) => Math.Clamp(0.5 - d * scale, 0, 1);

    /// <summary>A band along the inside of an edge.</summary>
    internal static double Edge(double d, double width, double scale) => Cover(d, scale) * Math.Clamp(1 + d / width, 0, 1);

    /// <summary>A soft shadow that fades out over <paramref name="reach"/> units outside the edge.</summary>
    internal static double Soft(double d, double reach)
    {
        var t = Math.Clamp(1 - d / reach, 0, 1);
        return d <= 0 ? 1 : t * t;
    }

    /// <summary>1 on the side the light comes from, 0 on the other.</summary>
    internal static double Lit(double dx, double dy) => Math.Clamp(-(dx + dy) / (Math.Abs(dx) + Math.Abs(dy) + 1e-6), 0, 1);

    /// <summary>Fades the join where an angle jumps from half a turn to minus half a turn.</summary>
    private static double Seam(double angle) => Math.Clamp((Math.PI - Math.Abs(angle)) * 3, 0, 1);

    internal static double Frac(double v) => v - Math.Floor(v);

    internal static int Mix(int a, int b, double t)
    {
        t = Math.Clamp(t, 0, 1);
        int One(int shift)
        {
            double from = (a >> shift) & 255, to = (b >> shift) & 255;
            return (int)(from + (to - from) * t + 0.5) << shift;
        }
        return One(16) | One(8) | One(0);
    }

    /// <summary>Violet at 0 through blue, green and yellow to red at 1, in the soft colours seen on a disc.</summary>
    private static int Spectrum(double t)
    {
        ReadOnlySpan<int> stops = [0x9A7CF0, 0x5FA0F5, 0x5FE0C0, 0xC8EE7A, 0xFBD064, 0xF58A7E, 0xE77CC0];
        t = Math.Clamp(t, 0, 1) * (stops.Length - 1);
        var i = Math.Min((int)t, stops.Length - 2);
        return Mix(stops[i], stops[i + 1], t - i);
    }

    /// <summary>Smooth noise from 0 to 1, the same every time.</summary>
    internal static double Noise(double x, double y)
    {
        double fx = Math.Floor(x), fy = Math.Floor(y), tx = x - fx, ty = y - fy;
        tx = tx * tx * (3 - 2 * tx);
        ty = ty * ty * (3 - 2 * ty);
        int ix = (int)fx, iy = (int)fy;
        var top = At(ix, iy) + (At(ix + 1, iy) - At(ix, iy)) * tx;
        var bottom = At(ix, iy + 1) + (At(ix + 1, iy + 1) - At(ix, iy + 1)) * tx;
        return top + (bottom - top) * ty;

        static double At(int x, int y)
        {
            var h = unchecked((uint)(x * 374761393 + y * 668265263));
            h = unchecked((h ^ (h >> 13)) * 1274126177);
            return ((h ^ (h >> 16)) & 0xFFFF) / 65535.0;
        }
    }

    /// <summary>One pixel being painted, premultiplied, 0 to 1.</summary>
    internal struct Ink
    {
        public double R, G, B, A;

        public void Over(int rgb, double alpha)
        {
            if (alpha <= 0)
                return;
            alpha = Math.Min(alpha, 1);
            var keep = 1 - alpha;
            R = R * keep + ((rgb >> 16) & 255) / 255.0 * alpha;
            G = G * keep + ((rgb >> 8) & 255) / 255.0 * alpha;
            B = B * keep + (rgb & 255) / 255.0 * alpha;
            A = A * keep + alpha;
        }

        /// <summary>Cuts a hole.</summary>
        public void Clear(double share)
        {
            var keep = 1 - Math.Clamp(share, 0, 1);
            (R, G, B, A) = (R * keep, G * keep, B * keep, A * keep);
        }
    }

    private static AnalogPicture Paint(double left, double top, double width, double height, double scale, Func<double, double, double, Ink> pixel)
    {
        scale = Math.Clamp(scale, 0.25, MaxScale);
        int w = Math.Max(1, (int)Math.Round(width * scale)), h = Math.Max(1, (int)Math.Round(height * scale));
        var bgra = new byte[w * h * 4];
        Parallel.For(0, h, py =>
        {
            for (int px = 0, i = py * w * 4; px < w; px++, i += 4)
            {
                var ink = pixel(left + (px + 0.5) / scale, top + (py + 0.5) / scale, scale);
                bgra[i] = (byte)(ink.B * 255 + 0.5);
                bgra[i + 1] = (byte)(ink.G * 255 + 0.5);
                bgra[i + 2] = (byte)(ink.R * 255 + 0.5);
                bgra[i + 3] = (byte)(ink.A * 255 + 0.5);
            }
        });
        return new(left, top, width, height, w, h, bgra);
    }
}
