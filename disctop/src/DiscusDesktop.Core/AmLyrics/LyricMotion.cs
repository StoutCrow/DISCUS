// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
//
// Ported to C# and changed for Disctop from am-lyrics 1.11.2, https://github.com/binimum/am-lyrics (src/LyricMotion.ts).

namespace DiscusDesktop.Core.AmLyrics;

/// <summary>How the lyrics move, as plain functions of time: springs for lines and words, the wave of a held word, its glow.
/// Times are seconds unless a name says otherwise.</summary>
public static class LyricMotion
{
    /// <summary>A held word gets its own motion from here on, in seconds; the motion is full <see cref="FullEmphasis"/> seconds in.
    /// am-lyrics starts at 1 s, the phone app always did at 0.7 s, so short held notes move a little instead of not at all.</summary>
    public const double LongNote = 0.7, FullEmphasis = 2;

    /// <summary>Where a damped spring with its rest at 0 is after <paramref name="time"/>, and how fast it moves.</summary>
    public static (double Position, double Velocity) Spring(double position, double velocity, double time, double frequency, double damping)
    {
        if (time <= 0)
            return (position, velocity);
        var diff = frequency * frequency - damping * damping;
        if (Math.Abs(diff) < 1e-6)
        {
            var fade = Math.Exp(-damping * time);
            var c = velocity + damping * position;
            return (fade * (position + c * time), fade * (c - damping * (position + c * time)));
        }
        if (diff < 0)
        {
            var root = Math.Sqrt(-diff);
            var (r1, r2) = (-damping + root, -damping - root);
            var a = (r2 * position - velocity) / (r2 - r1);
            var b = (velocity - r1 * position) / (r2 - r1);
            var (e1, e2) = (Math.Exp(r1 * time), Math.Exp(r2 * time));
            return (a * e1 + b * e2, a * r1 * e1 + b * r2 * e2);
        }
        var omega = Math.Sqrt(diff);
        var decay = Math.Exp(-damping * time);
        var (sin, cos) = Math.SinCos(omega * time);
        return (decay * (position * cos + (velocity + damping * position) / omega * sin),
            decay * (velocity * cos - (damping * velocity + frequency * frequency * position) / omega * sin));
    }

    /// <summary>The spring that carries the lines on: brisk when the next line follows at once, slower after a pause.</summary>
    public static (double Frequency, double Damping) LineSpring(double gap)
    {
        var norm = (Math.Clamp(gap, 0.2, 0.75) - 0.2) / 0.55;
        var frequency = 2 * Math.PI / (0.58 + norm * 0.17);
        return (frequency, (0.82 + (1 - norm) * 0.1) * frequency);
    }

    /// <summary>How long before a line starts the list sets off for it, in ms, so it arrives as the voice does.</summary>
    public static double LookAheadMs(double gap, bool wordTimes)
    {
        var (frequency, damping) = wordTimes ? LineSpring(gap) : (10, 9);
        var zeta = damping / frequency; // always below 1 here
        var settled = Math.Round(Math.Log(1000 / Math.Sqrt(1 - zeta * zeta)) / damping * 1000, MidpointRounding.AwayFromZero);
        return Math.Round(settled * 0.58, MidpointRounding.AwayFromZero);
    }

    /// <summary>The list stays on a line until this many ms before its end, however near the next one is.</summary>
    public static double HoldMs(double lineMs) => Math.Min(280, Math.Round(Math.Max(0, lineMs) * 0.45, MidpointRounding.AwayFromZero));

    /// <summary>0 to 1 without overshoot, about there after <paramref name="response"/>.</summary>
    public static double Step(double time, double response)
    {
        if (time <= 0)
            return 0;
        var phase = 2 * Math.PI * time / Math.Max(0.001, response);
        return 1 - (1 + phase) * Math.Exp(-phase);
    }

    /// <summary>How far a word has risen (0 to 1, a touch over 1 on the way) this long after its first sound.</summary>
    public static double WordRise(double time) => time >= 2 ? 1 : 1 - Spring(1, 0, time, Math.Sqrt(14), 3.5).Position;

    /// <summary>How strongly a word held this long moves and glows, 0 to 1.</summary>
    public static double Emphasis(double duration) => Math.Clamp((duration - LongNote) / (FullEmphasis - LongNote), 0, 1);

    /// <summary>The wave through a held word: how far letter <paramref name="index"/> of <paramref name="count"/> is in it (0 to 1)
    /// and how far it has risen for good, this long after the word began. Each letter sets off a little after the one before.</summary>
    public static (double Wave, double Rise) Letter(double duration, int count, int index, double time)
    {
        var own = time - (index + 1) * Math.Min(duration / count * 0.4, 0.4);
        var response = Math.Min(3, duration);
        var hold = 2 * duration / count;
        var rise = Step(own, response);
        return (rise * (1 - Step(own - hold, response)), rise);
    }

    /// <summary>The glow of a held word, 0 to 1: it swells while the note lasts and takes a moment to go.</summary>
    public static double Glow(double duration, double time)
    {
        var response = Math.Clamp(duration, 0.05, 3);
        return time <= duration ? Step(time, response) : Step(duration, response) * (1 - Step(time - duration, 1.5));
    }

    /// <summary>The width of the soft edge between sung and unsung, in font sizes; long words get a wider one.</summary>
    public static double Feather(int letters) => 0.75 + Math.Clamp((letters - 6) / 10.0, 0, 1) * 0.45;

    /// <summary>How far past the end of a word the edge is when the next word follows at once, in feathers.</summary>
    public static double Carry(int letters, int nextLetters) => letters <= 2 ? 0.5 : nextLetters < 3 ? 0.25 : 0.12;

    /// <summary>How far back a line sits, 0 to 4, this many lines after (before, when negative) the one in focus. What was sung sits
    /// further back than what comes next.</summary>
    public static double Depth(double away) => Math.Min(4, away >= 0 ? away : Math.Min(-2 * away, 1 - away));

    /// <summary>The opacity of a line at <see cref="Depth"/>.</summary>
    public static double Opacity(double away) => 1 - 0.14 * Depth(away);
}
