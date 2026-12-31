namespace DiscusDesktop.Core;

/// <summary>The bar heights of the Complex mode's waveform progress bar.</summary>
public static class Waveforms
{
    public const int Bars = 200;

    /// <summary>Reduces loudness blocks to <see cref="Bars"/> heights from 0.06 to 1, the loudest being 1; null for no blocks.</summary>
    public static float[]? Envelope(IReadOnlyList<float> blocks)
    {
        if (blocks.Count == 0)
            return null;
        var bars = new float[Bars];
        for (var i = 0; i < Bars; i++)
        {
            var from = (int)((long)i * blocks.Count / Bars);
            var to = Math.Max(from + 1, (int)((long)(i + 1) * blocks.Count / Bars));
            var sum = 0f;
            for (var j = from; j < to; j++)
                sum += blocks[j];
            bars[i] = sum / (to - from);
        }
        var max = bars.Max();
        for (var i = 0; i < Bars; i++)
            bars[i] = max > 0 ? Math.Max(0.06f, MathF.Pow(bars[i] / max, 1.6f)) : 0.06f; // the power spreads out loud, level masters
        return bars;
    }

    /// <summary>A made-up shape for a song whose audio is not on this computer: the same id always gives the same bars.</summary>
    public static float[] Placeholder(string id)
    {
        var seed = 2166136261u; // FNV-1a: string.GetHashCode differs from run to run
        foreach (var ch in id)
            seed = (seed ^ ch) * 16777619u;
        var rng = new Random((int)seed);
        var bars = new float[Bars];
        var level = 0.5;
        for (var i = 0; i < Bars; i++)
        {
            level = Math.Clamp(level + (rng.NextDouble() - 0.5) * 0.3, 0.2, 0.85);
            bars[i] = (float)(level * (0.6 + 0.4 * rng.NextDouble()));
        }
        return bars;
    }
}
