namespace DiscusDesktop.Core;

/// <summary>Print, pixel, screen and light effects, worked out on 32-bit BGRA pixels. Sizes are a share of the
/// picture's longest side, so a small preview looks like the saved one.</summary>
public sealed record PhotoEffect(string Name = "None", double Strength = 1, double Size = 0.3, double Angle = 0,
    int Dark = 0x1D3F8F, int Middle = 0xE8483C, int Light = 0xF4EFE2)
{
    private readonly record struct Rgb(double R, double G, double B)
    {
        public double Light => 0.299 * R + 0.587 * G + 0.114 * B;
        public static Rgb operator *(Rgb c, double v) => new(c.R * v, c.G * v, c.B * v);
        public static Rgb operator +(Rgb a, Rgb b) => new(a.R + b.R, a.G + b.G, a.B + b.B);
        public static Rgb Mix(Rgb a, Rgb b, double t) => a * (1 - t) + b * t;
        public static Rgb Of(int hex) => new((hex >> 16) / 255.0, (hex >> 8 & 255) / 255.0, (hex & 255) / 255.0);
    }

    /// <summary>Every effect, and which of the controls it listens to.</summary>
    public static readonly IReadOnlyList<(string Name, bool Size, bool Angle, bool Inks)> All =
    [
        ("None", false, false, false),
        ("Colour halftone", true, true, false), ("Two-ink print", true, true, true), ("Photocopy", false, false, false),
        ("Blueprint", true, false, false), ("Comic", true, false, false),
        ("Dither", true, false, true), ("ASCII art", true, false, false), ("LED matrix", true, false, false),
        ("Bricks", true, false, false), ("Beads", true, false, false), ("Pixel sort", true, true, false),
        ("CRT screen", true, false, false), ("Scan lines", true, false, false), ("Thermal camera", false, false, false),
        ("Night vision", false, false, false), ("3D glasses", true, false, false),
        ("Gradient map", false, false, true), ("Zoom burst", true, false, false), ("Black mist", true, false, false),
        ("Ribbed glass", true, true, false),
    ];

    /// <summary>Dark, middle and light.</summary>
    public static readonly IReadOnlyList<(string Name, int Dark, int Middle, int Light)> Palettes =
    [
        ("Blue and red", 0x1D3F8F, 0xE8483C, 0xF4EFE2), ("Sunset", 0x2B1340, 0xD9534F, 0xFFD27A),
        ("Forest", 0x0F2A1D, 0x4F7D4A, 0xE9E4C9), ("Teal and orange", 0x073B4C, 0xF08A24, 0xF7F3E8),
        ("Ink", 0x101010, 0x707070, 0xF2F0EA),
    ];

    private static readonly int[] Bayer = [0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5];

    private static readonly byte[][] Glyphs = // " .:-=+*#%@", 5 by 7
    [
        [0, 0, 0, 0, 0, 0, 0], [0, 0, 0, 0, 0, 12, 12], [0, 12, 12, 0, 12, 12, 0], [0, 0, 0, 31, 0, 0, 0],
        [0, 0, 31, 0, 31, 0, 0], [0, 4, 4, 31, 4, 4, 0], [0, 4, 21, 14, 21, 4, 0], [10, 10, 31, 10, 31, 10, 10],
        [24, 25, 2, 4, 8, 19, 3], [14, 17, 23, 21, 23, 16, 14],
    ];

    /// <summary>A changed copy; the pixels given are left as they are.</summary>
    public byte[] Apply(byte[] pixels, int width, int height)
    {
        var result = (byte[])pixels.Clone();
        var kind = All.FirstOrDefault(e => e.Name == Name);
        if (kind.Name is null or "None" || Strength <= 0)
            return result;
        var longest = Math.Max(width, height);
        var cell = longest * (0.006 + Size * 0.03); // a dot, block or letter
        var (dark, middle, light) = (Rgb.Of(Dark), Rgb.Of(Middle), Rgb.Of(Light));
        var (sin, cos) = Math.SinCos(Angle * Math.PI / 180);

        Rgb At(double x, double y)
        {
            var i = (Math.Clamp((int)y, 0, height - 1) * width + Math.Clamp((int)x, 0, width - 1)) * 4;
            return new(pixels[i + 2] / 255.0, pixels[i + 1] / 255.0, pixels[i] / 255.0);
        }
        // the colour of a whole cell: nine places across it
        Rgb Cell(double left, double top, double w, double h)
        {
            var sum = new Rgb();
            for (var j = 0; j < 3; j++)
                for (var i = 0; i < 3; i++)
                    sum += At(left + (i + 0.5) * w / 3, top + (j + 0.5) * h / 3);
            return sum * (1.0 / 9);
        }
        Rgb Block(int x, int y, double size) => Cell(Math.Floor(x / size) * size, Math.Floor(y / size) * size, size, size);
        double Edge(int x, int y)
        {
            var step = Math.Max(1, longest / 700.0);
            var across = At(x + step, y).Light - At(x - step, y).Light;
            var down = At(x, y + step).Light - At(x, y - step).Light;
            return Math.Clamp(Math.Sqrt(across * across + down * down) * 2.5, 0, 1);
        }
        // how much of a dot of a screen turned by some degrees covers this pixel
        bool Dot(int x, int y, double degrees, Func<Rgb, double> amount)
        {
            var (s, c) = Math.SinCos((degrees + Angle) * Math.PI / 180);
            double u = (x * c + y * s) / cell, v = (y * c - x * s) / cell;
            double cu = (Math.Floor(u) + 0.5) * cell, cv = (Math.Floor(v) + 0.5) * cell;
            var much = amount(At(cu * c - cv * s, cu * s + cv * c));
            double du = u - Math.Floor(u) - 0.5, dv = v - Math.Floor(v) - 0.5;
            return du * du + dv * dv < much / 2.2;
        }

        Func<int, int, Rgb> paint = kind.Name switch
        {
            "Colour halftone" => (x, y) =>
            {
                var k = Dot(x, y, 45, p => 1 - Math.Max(p.R, Math.Max(p.G, p.B)));
                // what black already covers is taken out of the three colours
                static double Ink(double channel, Rgb p) => 1 - channel / Math.Max(0.001, Math.Max(p.R, Math.Max(p.G, p.B)));
                var c = Dot(x, y, 15, p => Ink(p.R, p));
                var m = Dot(x, y, 75, p => Ink(p.G, p));
                var yellow = Dot(x, y, 0, p => Ink(p.B, p));
                return k ? new Rgb(0.06, 0.06, 0.06) : new Rgb(c ? 0.05 : 0.97, m ? 0.08 : 0.96, yellow ? 0.1 : 0.93);
            }
            ,
            "Two-ink print" => (x, y) =>
            {
                var colour = light;
                if (Dot(x + (int)(cell / 2), y, 75, p => 1 - p.R * 0.5 - p.G * 0.5))
                    colour = new(colour.R * middle.R, colour.G * middle.G, colour.B * middle.B);
                if (Dot(x, y, 15, p => (1 - p.Light) * 0.9))
                    colour = new(colour.R * dark.R, colour.G * dark.G, colour.B * dark.B);
                return colour * (1 - (Noise(x, y) - 0.5) * 0.12);
            }
            ,
            "Photocopy" => (x, y) =>
            {
                var v = (At(x, y).Light - 0.5) * 3 + 0.55 - Edge(x, y) * 0.8 + (Noise(x / Math.Max(1, longest / 450), y / Math.Max(1, longest / 450)) - 0.5) * 0.35;
                return Rgb.Mix(new(0.08, 0.08, 0.09), new(0.93, 0.92, 0.89), Math.Clamp(v, 0, 1));
            }
            ,
            "Blueprint" => (x, y) =>
            {
                var line = Math.Max(1, longest / 600.0);
                var grid = x % (cell * 3) < line || y % (cell * 3) < line ? 0.14 : 0;
                return Rgb.Mix(Rgb.Of(0x143F7A), Rgb.Of(0xE6F0FF), Math.Clamp(Edge(x, y) * 1.4 + grid + At(x, y).Light * 0.12, 0, 1));
            }
            ,
            "Comic" => (x, y) =>
            {
                var p = At(x, y);
                var flat = new Rgb(Math.Round(p.R * 4) / 4, Math.Round(p.G * 4) / 4, Math.Round(p.B * 4) / 4);
                if (p.Light < 0.6 && Dot(x, y, 45, q => (1 - q.Light) * 0.6))
                    flat *= 0.65;
                return Edge(x, y) > 0.45 ? new Rgb(0.05, 0.05, 0.05) : flat;
            }
            ,
            "Dither" => (x, y) =>
            {
                var dot = Math.Max(1, cell / 5);
                int bx = (int)(x / dot), by = (int)(y / dot);
                var grey = Block(x, y, dot).Light * 2 + (Bayer[(by & 3) * 4 + (bx & 3)] + 0.5) / 16 - 0.5;
                return grey < 0.5 ? dark : grey < 1.5 ? middle : light;
            }
            ,
            "ASCII art" => (x, y) =>
            {
                double w = cell * 0.75, h = cell * 1.1;
                double left = Math.Floor(x / w) * w, top = Math.Floor(y / h) * h;
                var colour = Cell(left, top, w, h);
                var glyph = Glyphs[Math.Clamp((int)(colour.Light * Glyphs.Length), 0, Glyphs.Length - 1)];
                int gx = (int)((x - left) / w * 6), gy = (int)((y - top) / h * 8);
                var on = gx < 5 && gy < 7 && (glyph[gy] >> (4 - gx) & 1) != 0;
                return on ? Rgb.Mix(colour, new(1, 1, 1), 0.35) : new(0.03, 0.03, 0.04);
            }
            ,
            "LED matrix" => (x, y) =>
            {
                double dx = x / cell - Math.Floor(x / cell) - 0.5, dy = y / cell - Math.Floor(y / cell) - 0.5;
                var far = Math.Sqrt(dx * dx + dy * dy);
                var colour = Block(x, y, cell);
                return far < 0.38 ? colour * 1.25 : colour * Math.Max(0, 0.35 - (far - 0.38)) + new Rgb(0.03, 0.03, 0.03);
            }
            ,
            "Bricks" or "Beads" => (x, y) =>
            {
                var size = cell * 1.5;
                double dx = x / size - Math.Floor(x / size) - 0.5, dy = y / size - Math.Floor(y / size) - 0.5;
                var far = Math.Sqrt(dx * dx + dy * dy);
                var colour = Block(x, y, size);
                if (kind.Name == "Beads") // round, with a hole
                    return far > 0.48 || far < 0.16 ? new Rgb(0.93, 0.91, 0.86) : colour * (1.1 - far * 0.4);
                var shade = Math.Max(Math.Abs(dx), Math.Abs(dy)) > 0.46 ? 0.65 // the seam
                    : far < 0.3 ? 1.08 - (dx + dy) * 0.35 // the stud, lit from above left
                    : far < 0.36 && dx + dy > 0 ? 0.72 : 1;
                return colour * shade;
            }
            ,
            "CRT screen" => (x, y) =>
            {
                double u = x / (double)width * 2 - 1, v = y / (double)height * 2 - 1;
                double bu = u * (1 + v * v * 0.08), bv = v * (1 + u * u * 0.08); // the bulge of the glass
                if (Math.Abs(bu) > 1 || Math.Abs(bv) > 1)
                    return new Rgb(0.01, 0.01, 0.01);
                double px = (bu + 1) / 2 * width, py = (bv + 1) / 2 * height, part = cell / 4;
                var p = At(px, py);
                var stripe = (int)(x / Math.Max(1, part)) % 3;
                var line = py / Math.Max(2, part * 2) % 1 < 0.5 ? 1.15 : 0.7;
                return new Rgb(p.R * (stripe == 0 ? 1.4 : 0.8), p.G * (stripe == 1 ? 1.4 : 0.8), p.B * (stripe == 2 ? 1.4 : 0.8)) * line;
            }
            ,
            "Scan lines" => (x, y) =>
            {
                var row = Math.Max(2, cell / 2);
                var top = Math.Floor(y / row) * row;
                var bend = (At(x, top + row / 2).Light - 0.5) * row * 1.6;
                var on = Math.Abs(y - top - row / 2 + bend) < row * 0.28;
                return on ? At(x, top + row / 2) * 1.35 : new Rgb(0.02, 0.02, 0.03);
            }
            ,
            "Thermal camera" => (x, y) =>
            {
                Rgb[] heat = [Rgb.Of(0x05021C), Rgb.Of(0x4B0F8A), Rgb.Of(0xC4215F), Rgb.Of(0xF7771B), Rgb.Of(0xFFD93B), Rgb.Of(0xFFFDE8)];
                var t = At(x, y).Light * (heat.Length - 1);
                var i = Math.Min(heat.Length - 2, (int)t);
                return Rgb.Mix(heat[i], heat[i + 1], t - i);
            }
            ,
            "Night vision" => (x, y) =>
            {
                double u = x / (double)width * 2 - 1, v = y / (double)height * 2 - 1;
                var g = Math.Pow(At(x, y).Light, 0.7) * (y / Math.Max(2, longest / 300) % 2 == 0 ? 1.1 : 0.85);
                g += (Noise(x / Math.Max(1, longest / 800), y / Math.Max(1, longest / 800)) - 0.5) * 0.25;
                return new Rgb(g * 0.2, g, g * 0.28) * (1 - Math.Clamp((u * u + v * v - 0.5) / 1.2, 0, 0.9));
            }
            ,
            "3D glasses" => (x, y) => new Rgb(At(x - cell * 0.6, y).R, At(x + cell * 0.6, y).G, At(x + cell * 0.6, y).B),
            "Gradient map" => (x, y) =>
            {
                var t = At(x, y).Light * 2;
                return t < 1 ? Rgb.Mix(dark, middle, t) : Rgb.Mix(middle, light, t - 1);
            }
            ,
            "Zoom burst" => (x, y) =>
            {
                double dx = x - width / 2.0, dy = y - height / 2.0;
                var reach = (0.04 + Size * 0.25) * Math.Clamp(Math.Sqrt(dx * dx + dy * dy) / (longest * 0.35), 0, 1);
                var sum = new Rgb();
                for (var i = 0; i < 24; i++)
                {
                    var s = 1 - reach * i / 23;
                    sum += At(width / 2.0 + dx * s, height / 2.0 + dy * s);
                }
                return sum * (1.0 / 24);
            }
            ,
            "Black mist" => (x, y) =>
            {
                var glow = new Rgb();
                for (var i = 0; i < 24; i++) // the bright places round about spill over
                {
                    var (s, c) = Math.SinCos(i * 2.399963);
                    var away = cell * 3 * Math.Sqrt((i + 0.5) / 24);
                    var q = At(x + c * away, y + s * away);
                    glow += q * Math.Max(0, q.Light - 0.5);
                }
                var p = At(x, y);
                glow *= 1.6 / 24;
                return new(1 - (1 - p.R) * (1 - glow.R), 1 - (1 - p.G) * (1 - glow.G), 1 - (1 - p.B) * (1 - glow.B));
            }
            ,
            "Ribbed glass" => (x, y) =>
            {
                var rib = cell * 2;
                var along = x * cos + y * sin;
                var off = along / rib - Math.Floor(along / rib) - 0.5;
                var bend = off * rib * 0.9;
                return At(x + cos * bend, y + sin * bend) * (1.05 - off * off * 0.5);
            }
            ,
            _ => (x, y) => At(x, y), // Pixel sort is done below
        };

        if (kind.Name == "Pixel sort")
            Sort(result, width, height);
        else
            Parallel.For(0, height, y =>
            {
                for (var x = 0; x < width; x++)
                {
                    var c = paint(x, y);
                    var i = (y * width + x) * 4;
                    result[i] = Byte(c.B);
                    result[i + 1] = Byte(c.G);
                    result[i + 2] = Byte(c.R);
                }
            });
        if (Strength < 1)
            for (var i = 0; i < result.Length; i++)
                result[i] = (byte)(pixels[i] + (result[i] - pixels[i]) * Strength + 0.5);
        return result;
    }

    private static byte Byte(double v) => (byte)(Math.Clamp(v, 0, 1) * 255 + 0.5);

    private static double Noise(int x, int y)
    {
        var n = (x * 374761393 + y * 668265263) ^ 0x5bf03635;
        return (((n ^ (n >> 13)) * 1274126177 >>> 16) & 1023) / 1023.0;
    }

    // runs of pixels brighter than a threshold are put in order of brightness, across or (past 45 degrees) down
    private void Sort(byte[] p, int width, int height)
    {
        var down = Math.Abs(Angle) > 45;
        var (lines, count) = down ? (width, height) : (height, width);
        var threshold = (int)((0.15 + Size * 0.7) * 255_000);
        Parallel.For(0, lines, line =>
        {
            int Index(int i) => (down ? i * width + line : line * width + i) * 4;
            int Light(uint v) => (int)(v >> 16 & 255) * 299 + (int)(v >> 8 & 255) * 587 + (int)(v & 255) * 114;
            var row = new uint[count];
            for (var i = 0; i < count; i++)
                row[i] = BitConverter.ToUInt32(p, Index(i));
            for (var start = 0; start < count;)
            {
                var end = start;
                while (end < count && Light(row[end]) > threshold)
                    end++;
                if (end > start + 1)
                    row.AsSpan(start, end - start).Sort((a, b) => Light(a) - Light(b));
                start = end + 1;
            }
            for (var i = 0; i < count; i++)
                BitConverter.TryWriteBytes(p.AsSpan(Index(i), 4), row[i]);
        });
    }
}
