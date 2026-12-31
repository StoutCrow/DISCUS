namespace DiscusDesktop.Core;

/// <summary>The song's position, smoothed for drawing the discs: the player only reports it in chunks.</summary>
public sealed class SongClock
{
    /// <summary>The big cover disc turns once in 18 s of the song.</summary>
    public const double CoverDegreesPerSecond = 20;

    private double _at, _seconds;
    private bool _wasPlaying;

    /// <param name="now">Any steadily rising clock, in seconds.</param>
    public double Read(double now, double position, bool playing, double speed = 1)
    {
        var passed = (now - _at) * speed;
        // paused, just started or seeked: exactly where the player is
        if (!playing || !_wasPlaying || Math.Abs(position - _seconds) > 0.4)
            _seconds = position;
        else
        {
            _seconds += passed;
            _seconds += (position - _seconds) * Math.Min(1, passed * 4);
        }
        (_at, _wasPlaying) = (now, playing);
        return _seconds;
    }

    public static double Angle(double seconds, double degreesPerSecond) => seconds * degreesPerSecond % 360;
}