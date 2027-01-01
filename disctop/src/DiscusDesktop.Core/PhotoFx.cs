namespace DiscusDesktop.Core;

/// <summary>How a photo is changed. Adjustments run -1 to 1, the rest 0 to 1; every default leaves it alone.
/// Blur, pixels, grain and colour shift go by the picture's size, so a small preview looks like the saved one.</summary>
public sealed record PhotoLook(double Exposure = 0, double Contrast = 0, double Saturation = 0, double Warmth = 0,
    double Highlights = 0, double Shadows = 0, double Fade = 0, double Vignette = 0, double Grain = 0, double Sharpen = 0,
    double Blur = 0, double Mono = 0, double Sepia = 0, double Duotone = 0, double Posterize = 0, double Pixelate = 0, double Shift = 0)
{
    /// <summary>The filters, by name.</summary>
    public static readonly IReadOnlyList<(string Name, PhotoLook Look)> Filters =
    [
        ("Original", new()),
        ("Vivid", new(Contrast: 0.15, Saturation: 0.35)),
        ("Warm", new(Warmth: 0.35, Saturation: 0.1)),
        ("Cool", new(Warmth: -0.35, Contrast: 0.05)),
        ("Film", new(Fade: 0.35, Grain: 0.25, Warmth: 0.15, Saturation: -0.1)),
        ("Faded", new(Fade: 0.6, Contrast: -0.15, Saturation: -0.25)),
        ("Noir", new(Mono: 1, Contrast: 0.4, Vignette: 0.45)),
        ("Silver", new(Mono: 1, Fade: 0.25, Highlights: 0.15)),
        ("Sepia", new(Sepia: 1, Vignette: 0.25)),
        ("Duotone", new(Duotone: 1, Contrast: 0.1)),
        ("Poster", new(Posterize: 0.8, Saturation: 0.25)),
        ("Glitch", new(Shift: 0.6, Contrast: 0.15, Grain: 0.15)),
        ("VHS", new(Shift: 0.3, Blur: 0.15, Grain: 0.4, Fade: 0.2, Saturation: 0.2)),
        ("Pixel", new(Pixelate: 0.4, Saturation: 0.15)),
    ];

    /// <summary>This filter at part of its strength, on top of <paramref name="own"/> adjustments.</summary>
    public PhotoLook Over(PhotoLook own, double strength)
    {
        double Mix(double mine, double filter) => Math.Clamp(mine + filter * strength, -1, 1);
        return new(Mix(own.Exposure, Exposure), Mix(own.Contrast, Contrast), Mix(own.Saturation, Saturation), Mix(own.Warmth, Warmth),
            Mix(own.Highlights, Highlights), Mix(own.Shadows, Shadows), Mix(own.Fade, Fade), Mix(own.Vignette, Vignette),
            Mix(own.Grain, Grain), Mix(own.Sharpen, Sharpen), Mix(own.Blur, Blur), Mix(own.Mono, Mono), Mix(own.Sepia, Sepia),
            Mix(own.Duotone, Duotone), Mix(own.Posterize, Posterize), Mix(own.Pixelate, Pixelate), Mix(own.Shift, Shift));
    }

    /// <summary>A changed copy of 32-bit BGRA pixels.</summary>
    public byte[] Apply(byte[] pixels, int width, int height)
    {
        var result = (byte[])pixels.Clone();
        if (this == new PhotoLook())
            return result;
        var longest = Math.Max(width, height);
        if (Pixelate > 0)
            Blocks(result, width, height, 1 + (int)(Pixelate * longest / 50));
        if (Blur > 0)
            Smooth(result, width, height, Math.Max(1, (int)(Blur * longest / 100)));
        if (Sharpen > 0)
        {
            var soft = (byte[])result.Clone();
            Smooth(soft, width, height, Math.Max(1, longest / 800));
            for (var i = 0; i < result.Length; i++)
                if (i % 4 != 3)
                    result[i] = (byte)Math.Clamp(result[i] + (result[i] - soft[i]) * Sharpen * 2, 0, 255);
        }
        if (Shift > 0) // red one way, blue the other
        {
            var from = (byte[])result.Clone();
            var by = Math.Max(1, (int)(Shift * longest / 60));
            for (var y = 0; y < height; y++)
                for (var x = 0; x < width; x++)
                {
                    var i = (y * width + x) * 4;
                    result[i] = from[(y * width + Math.Min(width - 1, x + by)) * 4];
                    result[i + 2] = from[(y * width + Math.Max(0, x - by)) * 4 + 2];
                }
        }
        Tones(result, width, height);
        return result;
    }

    private void Tones(byte[] p, int width, int height)
    {
        var gain = Math.Pow(2, Exposure);
        var contrast = Contrast >= 0 ? 1 + Contrast * 1.5 : 1 + Contrast * 0.8;
        var grain = Math.Max(1, Math.Max(width, height) / 600);
        var levels = 2 + (int)Math.Round((1 - Posterize) * 10);
        Parallel.For(0, height, y =>
        {
            for (var x = 0; x < width; x++)
            {
                var i = (y * width + x) * 4;
                double b = p[i] / 255.0, g = p[i + 1] / 255.0, r = p[i + 2] / 255.0;
                (r, g, b) = (r * gain, g * gain, b * gain);
                var light = Math.Clamp(0.299 * r + 0.587 * g + 0.114 * b, 0, 1);
                var lift = Shadows * 0.35 * (1 - light) * (1 - light) + Highlights * 0.35 * light * light;
                (r, g, b) = (r + lift, g + lift, b + lift);
                (r, g, b) = ((r - 0.5) * contrast + 0.5, (g - 0.5) * contrast + 0.5, (b - 0.5) * contrast + 0.5);
                (r, b) = (r + Warmth * 0.12, b - Warmth * 0.12);
                var grey = 0.299 * r + 0.587 * g + 0.114 * b;
                var colour = (1 + Saturation) * (1 - Mono);
                (r, g, b) = (grey + (r - grey) * colour, grey + (g - grey) * colour, grey + (b - grey) * colour);
                if (Sepia > 0)
                    (r, g, b) = (r + (grey * 1.15 + 0.03 - r) * Sepia, g + (grey * 0.95 - g) * Sepia, b + (grey * 0.72 - b) * Sepia);
                if (Duotone > 0) // dark blue shadows to copper light
                {
                    var t = Math.Clamp(grey, 0, 1);
                    (r, g, b) = (r + (0.07 + 0.86 * t - r) * Duotone, g + (0.09 + 0.62 * t - g) * Duotone, b + (0.22 + 0.22 * t - b) * Duotone);
                }
                if (Posterize > 0)
                    (r, g, b) = (Math.Round(r * levels) / levels, Math.Round(g * levels) / levels, Math.Round(b * levels) / levels);
                (r, g, b) = (r * (1 - Fade * 0.25) + Fade * 0.18, g * (1 - Fade * 0.25) + Fade * 0.18, b * (1 - Fade * 0.25) + Fade * 0.18);
                if (Vignette > 0)
                {
                    double dx = (x - width / 2.0) / (width / 2.0), dy = (y - height / 2.0) / (height / 2.0);
                    var dark = 1 - Vignette * 0.8 * Math.Clamp((dx * dx + dy * dy - 0.3) / 1.4, 0, 1);
                    (r, g, b) = (r * dark, g * dark, b * dark);
                }
                if (Grain > 0) // the same speckle every time
                {
                    var n = (x / grain * 374761393 + y / grain * 668265263) ^ 0x5bf03635;
                    var speck = (((n ^ (n >> 13)) * 1274126177 >>> 16 & 1023) / 1023.0 - 0.5) * Grain * 0.3;
                    (r, g, b) = (r + speck, g + speck, b + speck);
                }
                p[i] = (byte)(Math.Clamp(b, 0, 1) * 255 + 0.5);
                p[i + 1] = (byte)(Math.Clamp(g, 0, 1) * 255 + 0.5);
                p[i + 2] = (byte)(Math.Clamp(r, 0, 1) * 255 + 0.5);
            }
        });
    }

    private static void Blocks(byte[] p, int width, int height, int size)
    {
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
            {
                var from = (Math.Min(height - 1, y / size * size + size / 2) * width + Math.Min(width - 1, x / size * size + size / 2)) * 4;
                var to = (y * width + x) * 4;
                if (to != from)
                    (p[to], p[to + 1], p[to + 2]) = (p[from], p[from + 1], p[from + 2]);
            }
    }

    // a running average across, then down
    private static void Smooth(byte[] p, int width, int height, int reach)
    {
        void Line(int start, int step, int count)
        {
            var line = new byte[count];
            for (var c = 0; c < 3; c++)
            {
                for (var i = 0; i < count; i++)
                    line[i] = p[start + i * step + c];
                var sum = 0;
                for (var i = -reach; i <= reach; i++)
                    sum += line[Math.Clamp(i, 0, count - 1)];
                for (var i = 0; i < count; i++)
                {
                    p[start + i * step + c] = (byte)(sum / (reach * 2 + 1));
                    sum += line[Math.Min(count - 1, i + reach + 1)] - line[Math.Max(0, i - reach)];
                }
            }
        }
        Parallel.For(0, height, y => Line(y * width * 4, 4, width));
        Parallel.For(0, width, x => Line(x * 4, width * 4, height));
    }
}

