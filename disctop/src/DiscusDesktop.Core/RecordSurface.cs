namespace DiscusDesktop.Core;

/// <summary>Where each song lies on a drawing of a record: one band per song, the first outermost, as wide as the song is
/// long, with a smooth gap between two. Radii are parts of the disc's radius.</summary>
public static class RecordSurface
{
    public const double Edge = 0.96, Label = 0.36, Gap = 0.012;

    public static IReadOnlyList<(double Outer, double Inner)> Bands(IReadOnlyList<TimeSpan> songs)
    {
        // a song of unknown length still gets a band that can be seen and clicked
        var lengths = songs.Select(s => s > TimeSpan.Zero ? s.TotalSeconds : 180).ToList();
        var room = Edge - Label - Gap * Math.Max(0, songs.Count - 1);
        var total = lengths.Sum();
        var bands = new List<(double, double)>(songs.Count);
        var outer = Edge;
        foreach (var length in lengths)
        {
            var inner = outer - room * length / total;
            bands.Add((outer, inner));
            outer = inner - Gap;
        }
        return bands;
    }

    /// <summary>The song at this distance from the centre; -1 between two, on the label and off the disc.</summary>
    public static int At(IReadOnlyList<(double Outer, double Inner)> bands, double radius)
    {
        for (var i = 0; i < bands.Count; i++)
            if (radius <= bands[i].Outer && radius >= bands[i].Inner)
                return i;
        return -1;
    }
}