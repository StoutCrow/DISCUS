namespace DiscusDesktop.Core;

/// <summary>The few dominant colours of a cover, used by the Complex mode's live background. Pure and fast: one pass over a small bitmap.</summary>
public static class CoverPalette
{
    /// <summary>Up to <paramref name="count"/> distinct, mostly saturated colours from 32-bit BGRA pixels, most common first.
    /// Empty for no visible pixels. When the cover has fewer distinct colours than asked for, the rest are lighter and darker shades.</summary>
    public static (byte R, byte G, byte B)[] Extract(ReadOnlySpan<byte> bgra, int count = 4)
    {
        count = Math.Clamp(count, 1, 8);
        var w = new double[4096];
        var sr = new double[4096];
        var sg = new double[4096];
        var sb = new double[4096];
        var seen = false;
        for (var i = 0; i + 3 < bgra.Length; i += 4)
        {
            if (bgra[i + 3] < 32)
                continue;
            int b = bgra[i], g = bgra[i + 1], r = bgra[i + 2];
            int max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
            var sat = max == 0 ? 0 : (max - min) / (double)max;
            var weight = 0.25 + 3 * sat;
            if (max < 24)
                weight *= 0.1; // near black says little about a cover's colour
            var idx = ((r >> 4) << 8) | ((g >> 4) << 4) | (b >> 4);
            w[idx] += weight;
            sr[idx] += r * weight;
            sg[idx] += g * weight;
            sb[idx] += b * weight;
            seen = true;
        }
        if (!seen)
            return [];

        var picked = new List<(byte R, byte G, byte B)>();
        foreach (var idx in Enumerable.Range(0, 4096).Where(i => w[i] > 0).OrderByDescending(i => w[i]))
        {
            var c = ((byte)(sr[idx] / w[idx]), (byte)(sg[idx] / w[idx]), (byte)(sb[idx] / w[idx]));
            if (picked.All(p => Distance(p, c) >= 70))
                picked.Add(c);
            if (picked.Count == count)
                break;
        }
        for (var k = 0; picked.Count < count; k++)
            picked.Add(Shade(picked[k % picked.Count], k % 2 == 0 ? 0.35 : -0.35));
        return picked.ToArray();
    }

    public static double Distance((byte R, byte G, byte B) a, (byte R, byte G, byte B) b)
    {
        double dr = a.R - b.R, dg = a.G - b.G, db = a.B - b.B;
        return Math.Sqrt(dr * dr + dg * dg + db * db);
    }

    /// <summary>Toward white for a positive amount, toward black for a negative one (-1 to 1).</summary>
    public static (byte R, byte G, byte B) Shade((byte R, byte G, byte B) c, double amount)
    {
        var target = amount >= 0 ? 255.0 : 0.0;
        var t = Math.Abs(amount);
        return ((byte)(c.R + (target - c.R) * t), (byte)(c.G + (target - c.G) * t), (byte)(c.B + (target - c.B) * t));
    }
}
