namespace DiscusDesktop.Core;

public enum TrackSwitchDirection
{
    Neutral,
    Forward,
    Backward,
}

/// <summary>Pure motion state and interpolation helpers for playback lifecycle transitions.</summary>
public static class PlaybackMotionMath
{
    public static TrackSwitchDirection ResolveSwitchDirection(
        int previousIndex,
        int currentIndex,
        int queueCount,
        TrackSwitchDirection hint = TrackSwitchDirection.Neutral)
    {
        if (hint != TrackSwitchDirection.Neutral)
            return hint;
        if (previousIndex < 0 || currentIndex < 0 || previousIndex == currentIndex)
            return TrackSwitchDirection.Neutral;
        if (queueCount > 2)
        {
            if (previousIndex == queueCount - 1 && currentIndex == 0)
                return TrackSwitchDirection.Forward;
            if (previousIndex == 0 && currentIndex == queueCount - 1)
                return TrackSwitchDirection.Backward;
        }
        return currentIndex > previousIndex ? TrackSwitchDirection.Forward : TrackSwitchDirection.Backward;
    }

    public static double Approach(double current, double target, double dt, double rate)
    {
        if (dt <= 0)
            return current;
        var k = 1.0 - Math.Exp(-Math.Clamp(dt, 0, 0.25) * rate);
        return current + (target - current) * k;
    }

    /// <summary>Computes non-mirrored 3D-like showcase transforms for a 3-face (540-degree) case rotation.</summary>
    public static (double ScaleX, double SkewY, int FaceIndex) CaseShowcaseFrame(double cycleDegrees)
    {
        var wrapped = ((cycleDegrees % 540.0) + 540.0) % 540.0;
        var rad = wrapped * (Math.PI / 180.0);
        var scaleX = Math.Max(0.04, Math.Abs(Math.Cos(rad)));
        var skewY = Math.Sin(rad) * 5.5;
        var faceIndex = wrapped switch
        {
            < 90.0 => 0,
            < 270.0 => 1,
            < 450.0 => 2,
            _ => 0,
        };
        return (scaleX, skewY, faceIndex);
    }
}

/// <summary>Smooth spin-up and coast-to-rest inertia for turntables, discs, and reels.</summary>
public sealed class SpinInertia
{
    public const double SpinUpSeconds = 0.35;
    public const double CoastDecayRate = 4.5;
    private const double StopThreshold = 0.003;

    private double _visualSeconds;
    private double _lastSongSeconds;
    private bool _hasSample;
    private bool _wasPlaying;

    public double Velocity { get; private set; }

    public bool IsCoasting => !_wasPlaying && Velocity > StopThreshold;

    public void Reset(double songSeconds = 0)
    {
        _visualSeconds = songSeconds;
        _lastSongSeconds = songSeconds;
        _hasSample = true;
        Velocity = 0;
        _wasPlaying = false;
    }

    public double Step(double dt, bool playing, double songSeconds, double speed = 1.0)
    {
        var clampedDt = Math.Clamp(dt, 0, 0.1);
        if (!_hasSample)
        {
            _visualSeconds = songSeconds;
            _lastSongSeconds = songSeconds;
            _hasSample = true;
            Velocity = playing ? 1.0 : 0.0;
            _wasPlaying = playing;
            return _visualSeconds;
        }

        // User scrubbed/seeked while paused or jumped far in the track: snap cleanly.
        var songJumped = Math.Abs(songSeconds - _lastSongSeconds) > 0.45;
        if (songJumped && !playing)
        {
            _visualSeconds = songSeconds;
            Velocity = 0;
        }
        else if (playing)
        {
            if (!_wasPlaying && Velocity <= StopThreshold)
                _visualSeconds = songSeconds;

            Velocity = Math.Min(1.0, Velocity + clampedDt / SpinUpSeconds);
            _visualSeconds += clampedDt * speed * Velocity;

            if (Math.Abs(songSeconds - _visualSeconds) > 0.5)
                _visualSeconds = songSeconds;
            else
            {
                var catchUp = Math.Min(1.0, clampedDt * 6.0 * Velocity);
                _visualSeconds += (songSeconds - _visualSeconds) * catchUp;
            }
        }
        else
        {
            if (Velocity > StopThreshold)
            {
                Velocity *= Math.Exp(-clampedDt * CoastDecayRate);
                if (Velocity <= StopThreshold)
                    Velocity = 0;
                else
                    _visualSeconds += clampedDt * speed * Velocity;
            }
            else
            {
                Velocity = 0;
            }
        }

        _lastSongSeconds = songSeconds;
        _wasPlaying = playing;
        return _visualSeconds;
    }
}

/// <summary>Shared UI motion durations and hover hint delays.</summary>
public static class MotionTimings
{
    public const int NowTitleSlideMs = 380;
    public const int NowArtistSlideMs = 410;
    public const int MiniTitleSlideMs = 360;
    public const int MiniArtistSlideMs = 390;
    public const int TextStaggerMs = 25;
    public const int CoverSwapMs = 380;
    public const int MiniCoverSwapMs = 360;
    public const int SmartHoverInitialDelayMs = 950;
    public const int MinimalHoverInitialDelayMs = 1200;
}
