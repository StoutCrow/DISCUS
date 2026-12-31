namespace DiscusDesktop.Core;

/// <summary>Turns the Complex mode's effects off one at a time while drawing is slow, dearest first, and brings them back one at a
/// time once it has been fast for a good while. Time is counted from the frame gaps it is given, and only while something plays
/// (a still screen is always fast and would say nothing about playback).
/// What each step does is up to its owner (<see cref="StageEffects"/>).
/// <para>Three seconds averaging over 25 ms a frame takes a level away. Twenty seconds under 19 ms (a 60 Hz screen cannot go below
/// 16.7, and Windows adds a little) gives one back; between the two nothing happens. An effect that was given back and had to be taken away again within a
/// minute waits twice as long next time, up to about five minutes.</para></summary>
public sealed class EffectStepper(int levels)
{
    public const double Slow = 0.025, Fast = 0.019, Window = 3, Settle = 2, FirstWait = 20, LongestWait = 320, Trial = 60;
    private const double Pause = 0.5;

    private readonly double[] _wait = Enumerable.Repeat(FirstWait, levels).ToArray();
    private double _sum, _fast, _settle, _sinceRestore = double.PositiveInfinity;
    private int _count, _restored = -1;

    /// <summary>How many effects are off now: 0 is everything on.</summary>
    public int Level { get; private set; }

    /// <summary>The seconds of fast drawing needed to get effect <paramref name="index"/> back.</summary>
    public double WaitFor(int index) => _wait[index];

    /// <summary>Forgets the stretch being measured (the window was hidden); the level and the waits stay.</summary>
    public void Restart() => (_sum, _count, _fast) = (0, 0, 0);

    /// <summary>Resets all throttled levels back to full quality (e.g. when the user explicitly picks a visualizer).</summary>
    public void Reset()
    {
        Level = 0;
        (_sum, _count, _fast, _settle, _restored) = (0, 0, 0, 0, -1);
        _sinceRestore = double.PositiveInfinity;
        Array.Fill(_wait, FirstWait);
    }

    /// <summary>Adds one frame gap in seconds; true when the level changed.</summary>
    public bool Add(double seconds, bool playing)
    {
        if (!playing || seconds > Pause) // nothing to measure, or the window was dragged or the PC slept
        {
            (_sum, _count) = (0, 0);
            return false;
        }
        if (_settle > 0) // the change itself makes a few odd frames
        {
            _settle -= seconds;
            return false;
        }
        _sum += seconds;
        _count++;
        _sinceRestore += seconds;
        if (_restored >= 0 && _sinceRestore >= Trial)
        {
            _wait[_restored] = FirstWait; // it has held: forget the earlier failures
            _restored = -1;
        }
        if (_sum < Window)
            return false;
        var (average, length) = (_sum / _count, _sum);
        (_sum, _count) = (0, 0);
        if (average > Slow)
        {
            _fast = 0;
            if (Level >= _wait.Length)
                return false;
            if (_restored == Level) // the one just given back was too much
            {
                _wait[_restored] = Math.Min(LongestWait, _wait[_restored] * 2);
                _restored = -1;
            }
            Level++;
        }
        else
        {
            _fast = average < Fast ? _fast + length : 0;
            if (Level == 0 || _fast < _wait[Level - 1])
                return false;
            _fast = 0;
            _restored = --Level;
            _sinceRestore = 0;
        }
        _settle = Settle;
        return true;
    }
}
