// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
//
// Ported to C# and changed for Disctop from am-lyrics 1.11.2, https://github.com/binimum/am-lyrics (the scrolling and wipes of src/AmLyrics.ts).

namespace DiscusDesktop.Core.AmLyrics;

/// <summary>When a line's lead voice is heard, in ms; <see cref="Words"/> tells whether its words have times.</summary>
public readonly record struct SungLine(double Start, double End, bool Words);

/// <summary>Which line the list should be at.</summary>
public static class LyricFocus
{
    /// <summary>The line to hold in view at <paramref name="now"/>: the next one a moment before it starts, so the list arrives with the
    /// voice, but never while the line before it still has something to sing.</summary>
    public static int At(IReadOnlyList<SungLine> lines, double now)
    {
        if (lines.Count == 0)
            return -1;
        var current = -1; // the last line that has started
        int low = 0, high = lines.Count - 1;
        while (low <= high)
        {
            var mid = (low + high) / 2;
            if (lines[mid].Start <= now)
                (current, low) = (mid, mid + 1);
            else
                high = mid - 1;
        }
        var target = current;
        if (current + 1 < lines.Count)
        {
            var next = lines[current + 1];
            var gap = current < 0 ? 0 : Math.Max(0, next.Start - lines[current].End) / 1000;
            if (now >= next.Start - LyricMotion.LookAheadMs(gap, next.Words))
                target = current + 1;
        }
        if (target > 0)
        {
            var before = lines[target - 1];
            if (before.Start <= now && before.End > now + LyricMotion.HoldMs(before.End - before.Start))
                return target - 1;
        }
        return target;
    }
}

/// <summary>The lines follow each other to their new places, each on its own spring and a moment after the one above. The list itself
/// is put in its place at once, and every line starts out as far off as it was. Times are seconds on any steady clock.</summary>
public sealed class LineCascade
{
    private readonly record struct Pose(double Position, double Velocity, double Delay, double Since, double Frequency, double Damping)
    {
        public (double Position, double Velocity) At(double now) =>
            Frequency == 0 ? (0, 0) : LyricMotion.Spring(Position, Velocity, now - Since - Delay, Frequency, Damping);
    }

    private const int Reach = 20; // lines further away than this are not on screen
    private const double Settled = 3;  // s after which a line is home
    private Pose[] _poses = [];
    private double _last = double.NegativeInfinity;

    /// <summary>Whether any line is still on its way.</summary>
    public bool Moving(double now) => now - _last < Settled;

    public void Clear() => (_poses, _last) = ([], double.NegativeInfinity);

    /// <summary>The list was moved on by <paramref name="delta"/> px to hold line <paramref name="reference"/>.</summary>
    public void Retarget(int count, int reference, double delta, (double Frequency, double Damping) spring, double now, bool byHand = false, bool together = false)
    {
        var before = _poses;
        _poses = new Pose[count];
        var (from, to) = (Math.Max(0, reference - Reach), Math.Min(count - 1, reference + Reach));
        bool Moves(int i)
        {
            if (i >= before.Length || before[i].Frequency == 0)
                return false;
            var (p, v) = before[i].At(now);
            return Math.Abs(p) > 1.5 || Math.Abs(v) > 25;
        }
        var underway = false;
        for (var i = from; i <= to && !underway; i++)
            underway = Moves(i);
        for (var i = from; i <= to; i++)
        {
            var (position, velocity) = i < before.Length ? before[i].At(now) : (0, 0);
            // lines already on their way keep what was left of their wait; a new wave starts at the line in focus
            var delay = together ? 0 : !underway ? Math.Max(0, delta >= 0 ? i - reference : reference - i) * (byHand || delta < 0 ? 0.025 : 0.05)
                : i < before.Length && before[i].Frequency != 0 ? Math.Max(0, before[i].Delay - (now - before[i].Since)) : 0;
            _poses[i] = new Pose(position + delta, Moves(i) ? velocity : 0, delay, now, spring.Frequency, spring.Damping);
        }
        _last = now;
    }

    /// <summary>How far line <paramref name="index"/> still is below (above, when negative) its place, in px.</summary>
    public double Offset(int index, double now) => index < _poses.Length && Moving(now) ? _poses[index].At(now).Position : 0;
}

/// <summary>One part of a line that lights up in one go, on one visual row: where it is in px and when it is sung in ms.</summary>
public readonly record struct SweepPart(int Row, double Left, double Right, double Start, double End, int Letters);

/// <summary>Where the edge between sung and unsung is. Parts that follow each other at once share one edge that runs on from one to the
/// next, so it does not stop at every word.</summary>
public sealed class LyricSweep
{
    private const double MostGapMs = 50;
    private readonly IReadOnlyList<SweepPart> _parts;
    private readonly int[] _chainOf;
    private readonly List<List<(double Time, double X)>> _chains = [];
    private readonly double[] _feather;

    public LyricSweep(IReadOnlyList<SweepPart> parts, double fontSize)
    {
        _parts = parts;
        _chainOf = new int[parts.Count];
        _feather = parts.Select(p => LyricMotion.Feather(p.Letters) * fontSize).ToArray();
        var ended = true;
        for (var i = 0; i < parts.Count; i++)
        {
            var part = parts[i];
            var next = i + 1 < parts.Count ? parts[i + 1] : (SweepPart?)null;
            var runsOn = next is { } n && n.Row == part.Row && n.Start >= part.End && n.Start - part.End <= MostGapMs
                && n.Left - part.Right < fontSize * 1.5;
            var tip = part.Right + _feather[i] * (runsOn ? LyricMotion.Carry(part.Letters, next!.Value.Letters) : 1);
            if (ended)
                _chains.Add([(part.Start, part.Left)]);
            _chainOf[i] = _chains.Count - 1;
            _chains[^1].Add((part.End, tip));
            if (runsOn)
                _chains[^1].Add((next!.Value.Start, tip));
            ended = !runsOn;
        }
    }

    /// <summary>The width of the soft edge in part <paramref name="index"/>, in px.</summary>
    public double FeatherOf(int index) => _feather[index];

    /// <summary>The front of the edge as part <paramref name="index"/> sees it: nothing right of it is lit, everything a feather left of it is.</summary>
    public double Tip(int index, double now)
    {
        var part = _parts[index];
        var chain = _chains[_chainOf[index]];
        if (now < chain[0].Time)
            return part.Left;
        for (var k = 1; k < chain.Count; k++)
        {
            var (from, to) = (chain[k - 1], chain[k]);
            if (now >= to.Time)
                continue;
            return Math.Max(part.Left, from.X + (to.X - from.X) * (now - from.Time) / (to.Time - from.Time));
        }
        return Math.Max(part.Right + _feather[index], chain[^1].X);
    }
}
