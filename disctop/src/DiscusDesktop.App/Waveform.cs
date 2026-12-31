using System.Windows;
using System.Windows.Media;

namespace DiscusDesktop.App;

/// <summary>A song's peaks as one filled shape, mirrored about its middle. Shared by the studio and the transition editor.</summary>
internal static class Waveform
{
    /// <summary>Draws from <paramref name="left"/> to <paramref name="right"/> only, so a long song costs what is seen of it.
    /// <paramref name="timeAt"/> gives the second of the song under an x; <paramref name="gain"/> how loud it is played there.</summary>
    public static void Draw(DrawingContext dc, SongAudio audio, double left, double right, double middle, double half,
        Func<double, double> timeAt, Func<double, double> gain, Brush brush)
    {
        if (right - left < 1 || half < 1)
            return;
        const double Column = 2;
        var top = new List<Point>((int)((right - left) / Column) + 2);
        for (var x = left; x < right; x += Column)
        {
            var from = Math.Max(0, (int)(timeAt(x) * SongAudio.PeakRate));
            var to = Math.Min(audio.Peaks.Length, Math.Max(from + 1, (int)(timeAt(x + Column) * SongAudio.PeakRate)));
            var peak = 0f;
            for (var i = from; i < to; i++)
                peak = Math.Max(peak, audio.Peaks[i]);
            top.Add(new Point(x, middle - Math.Max(0.5, peak * half * Math.Min(1, gain(x)))));
        }
        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            g.BeginFigure(top[0], true, true);
            g.PolyLineTo(top, false, false);
            for (var i = top.Count - 1; i >= 0; i--)
                g.LineTo(new Point(top[i].X, 2 * middle - top[i].Y), false, false);
        }
        geometry.Freeze();
        dc.DrawGeometry(brush, null, geometry);
    }
}
