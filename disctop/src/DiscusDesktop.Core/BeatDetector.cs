namespace DiscusDesktop.Core;

/// <summary>Finds kicks from how much the low end rises from one frame to the next (spectral flux). The threshold follows the
/// last second and a half of the music itself, so a loud, steady bass or a quiet recording does not stop it; a rise must also
/// be a real part of the low end's level, so the flutter of a held bass note is not taken for a beat.</summary>
public sealed class BeatDetector
{
    private const double History = 1.5, Gap = 0.25, Sensitivity = 1.5, Floor = 0.02, Share = 0.1;
    private readonly Queue<(double Dt, double Flux, double Level)> _past = new();
    private double _span, _since = Gap;

    /// <summary>Adds one frame's rise (a full-scale onset is about 1) and the low end's level; true on a beat.</summary>
    public bool Add(double dt, double flux, double level)
    {
        _since += dt;
        double mean = 0, spread = 0, loud = 0;
        if (_past.Count > 0)
        {
            mean = _past.Average(p => p.Flux);
            loud = _past.Average(p => p.Level);
            spread = Math.Sqrt(_past.Average(p => (p.Flux - mean) * (p.Flux - mean)));
        }
        var beat = _since >= Gap && flux > Floor && flux > mean + Sensitivity * spread && flux > Share * loud;
        if (beat)
            _since = 0;
        _past.Enqueue((dt, flux, level));
        _span += dt;
        while (_span > History && _past.Count > 1)
            _span -= _past.Dequeue().Dt;
        return beat;
    }
}
