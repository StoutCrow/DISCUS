using DiscusDesktop.Core.AmLyrics;

namespace DiscusDesktop.Tests;

/// <summary>The expected numbers were worked out by running am-lyrics 1.11.2 itself.</summary>
public class AmLyricsTests
{
    private const double Near = 1e-4;

    private static void Close(double expected, double actual, double within = Near) =>
        Assert.True(Math.Abs(expected - actual) <= within, $"expected {expected}, got {actual}");

    [Fact]
    public void Spring_MatchesTheOriginal()
    {
        foreach (var (x, v, t, f, d, px, pv) in new (double, double, double, double, double, double, double)[]
        {
            (1, 0, 0.3, 10, 9, 0.151466, -1.488734), (1.0, 0.0, 0.5, Math.Sqrt(14), 3.5, 0.419537, -1.129641),
            (-120, 40, 0.2, 9, 8, -49.526131, 343.469349), (1, 0, 0.25, 5, 5, 0.644636, -1.790655), (1, 0, 0.4, 4, 9, 0.727126, -0.680838),
        })
        {
            var (position, velocity) = LyricMotion.Spring(x, v, t, f, d);
            Close(px, position);
            Close(pv, velocity);
        }
    }

    [Fact]
    public void ListSetsOffEarlier_AfterAPause()
    {
        foreach (var (gap, f, d, ahead) in new (double, double, double, double)[] { (0, 10.833078, 9.966432, 456), (0.4, 9.789665, 8.650504, 514), (0.75, 8.37758, 6.869616, 630), (3, 8.37758, 6.869616, 630.0) })
        {
            var (frequency, damping) = LyricMotion.LineSpring(gap);
            Close(f, frequency);
            Close(d, damping);
            Assert.Equal(ahead, LyricMotion.LookAheadMs(gap, true));
            Assert.Equal(499, LyricMotion.LookAheadMs(gap, false));
        }
    }

    [Fact]
    public void HeldLetters_MatchTheOriginalWave()
    {
        // size = 1 + 0.14 * wave in the original, for words of 2 s and more; its own clock leaves the letters' delay out
        foreach (var (duration, count, index, t, size) in new (double, int, int, double, double)[]
        {
            (2, 4, 0, 0.2, 1.0186), (2, 4, 0, 0.6, 1.07857), (2, 4, 3, 1.2, 1.108182), (2, 4, 3, 2.5, 1.00727), (3, 6, 1, 0.6, 1.050041), (3.0, 6, 1, 2.5, 1.024397),
        })
        {
            var delay = (index + 1) * duration / count * 0.4;
            Close(size, 1 + 0.14 * LyricMotion.Letter(duration, count, index, t + delay).Wave, 2e-3); // its keyframes are thinned out
        }
        Assert.Equal(0, LyricMotion.Letter(2, 4, 0, 0).Wave);
        Assert.True(LyricMotion.Letter(2, 4, 0, 0.5).Wave > LyricMotion.Letter(2, 4, 3, 0.5).Wave);
    }

    [Fact]
    public void Glow_MatchesTheOriginal()
    {
        foreach (var (duration, t, glow) in new (double, double, double)[] { (1.5, 0.3, 0.35736), (1.5, 1, 0.9213), (2, 2, 0.9864), (2, 2.5, 0.3759), (4, 1, 0.61802), (4.0, 4.5, 0.38568) })
            Close(glow, LyricMotion.Glow(duration, t), 1e-2); // its keyframes are thinned out
    }

    [Fact]
    public void ShortNotes_HaveNoEmphasis_LongOnesGrowIntoIt()
    {
        Assert.Equal(0, LyricMotion.Emphasis(0.6));
        Assert.True(LyricMotion.Emphasis(1) is > 0.1 and < 0.5);
        Assert.Equal(1, LyricMotion.Emphasis(2.5));
    }

    [Fact]
    public void Breaks_BreatheAndShrink_AsInTheOriginal()
    {
        foreach (var (t, exit, size) in new (double, double, double)[] { (0, 8000, 0.9), (1500, 8000, 1.17472), (2900, 8000, 1.079264), (5000, 8000, 1.05), (7999, 8000, 0.9), (900, 1500, 1.2) })
            Close(size, LyricBreak.Breath(t, exit));
        foreach (var (duration, exit) in new (double, double)[] { (10000, 8200), (7000, 5200) })
            foreach (var (after, size) in new (double, double)[] { (500, 1.140289), (1000, 1.2), (1150, 0.883667), (1300, 0.2) })
                Close(size, LyricBreak.Scale(exit + after, duration), 4e-3);
        Assert.Equal(1, LyricBreak.Opacity(8000, 10000));
        Assert.Equal(0, LyricBreak.Opacity(9700, 10000));
    }

    [Fact]
    public void Dots_FillOneAfterTheOther()
    {
        Assert.Equal(0, LyricBreak.Fill(0, 0, 10000));
        Close(0.25, LyricBreak.Fill(2, 2000, 10000));
        Assert.True(LyricBreak.Fill(0, 3000, 10000) > LyricBreak.Fill(1, 3000, 10000));
        Assert.All(Enumerable.Range(0, 3), i => Assert.Equal(1, LyricBreak.Fill(i, 8200, 10000)));
    }

    [Fact]
    public void List_GoesAheadToTheNextLine_ButWaitsForALineStillSung()
    {
        // a pause of 1 s before the second line: 630 ms ahead
        SungLine[] paused = [new(1000, 3000, true), new(4000, 6000, true)];
        Assert.Equal(-1, LyricFocus.At(paused, 500));
        Assert.Equal(0, LyricFocus.At(paused, 600)); // 456 ms ahead of the first
        Assert.Equal(0, LyricFocus.At(paused, 3360));
        Assert.Equal(1, LyricFocus.At(paused, 3380));

        // sung right up to the next line: only the last 280 ms
        SungLine[] close = [new(1000, 4000, true), new(4000, 6000, true)];
        Assert.Equal(0, LyricFocus.At(close, 3700));
        Assert.Equal(1, LyricFocus.At(close, 3730));

        // the first voice goes on after the second line began
        SungLine[] over = [new(1000, 5000, true), new(4000, 6000, true)];
        Assert.Equal(0, LyricFocus.At(over, 4500));
        Assert.Equal(1, LyricFocus.At(over, 4750));
        Assert.Equal(-1, LyricFocus.At([], 0));
    }

    [Fact]
    public void Lines_LeaveOneAfterTheOther_AndArrive()
    {
        var cascade = new LineCascade();
        cascade.Retarget(6, 2, 50, LyricMotion.LineSpring(0), 10);
        Assert.All(Enumerable.Range(0, 6), i => Assert.Equal(50, cascade.Offset(i, 10), 6)); // nothing jumps
        Assert.True(cascade.Offset(1, 10.1) == cascade.Offset(2, 10.1)); // what is above goes along
        Assert.True(cascade.Offset(2, 10.1) < cascade.Offset(3, 10.1) && cascade.Offset(3, 10.1) < cascade.Offset(5, 10.1));
        Assert.All(Enumerable.Range(0, 6), i => Assert.True(Math.Abs(cascade.Offset(i, 12)) < 0.5));
        Assert.False(cascade.Moving(13.1));
    }

    [Fact]
    public void ANewGoalOnTheWay_DoesNotMakeLinesJump()
    {
        var cascade = new LineCascade();
        cascade.Retarget(8, 2, 50, LyricMotion.LineSpring(0), 0);
        var was = Enumerable.Range(0, 8).Select(i => cascade.Offset(i, 0.2)).ToList();
        cascade.Retarget(8, 3, 40, LyricMotion.LineSpring(0), 0.2);
        for (var i = 0; i < 8; i++)
            Assert.Equal(was[i] + 40, cascade.Offset(i, 0.2), 6);
    }

    [Fact]
    public void Edge_RunsOnThroughWordsThatFollowAtOnce()
    {
        var sweep = new LyricSweep([new(0, 0, 60, 0, 500, 4), new(0, 70, 130, 500, 900, 4), new(0, 140, 200, 1500, 2000, 4), new(1, 0, 60, 2000, 2400, 4)], 30);
        Assert.Equal(0, sweep.Tip(0, -5));
        Assert.Equal(sweep.Tip(0, 499.999), sweep.Tip(0, 500), 2);     // no step where the words meet
        Assert.Equal(sweep.Tip(0, 700), sweep.Tip(1, 700), 6);         // one edge for both
        Assert.True(sweep.Tip(1, 900) >= 130 + sweep.FeatherOf(1) - 1e-9); // all lit before the pause
        Assert.Equal(140, sweep.Tip(2, 1200));                          // the word after the pause waits
        Assert.Equal(0, sweep.Tip(3, 1999));                            // and so does the next row
        Assert.True(sweep.Tip(0, 9999) >= 60 + sweep.FeatherOf(0));
        for (var (t, last) = (0.0, 0.0); t < 900; t += 10)
        {
            Assert.True(sweep.Tip(1, t) >= last);
            last = sweep.Tip(1, t);
        }
    }

    [Fact]
    public void SungLines_SitFurtherBack_ThanThoseToCome()
    {
        Assert.Equal(1, LyricMotion.Opacity(0));
        Assert.True(LyricMotion.Opacity(-1) < LyricMotion.Opacity(1));
        Assert.Equal(LyricMotion.Opacity(9), LyricMotion.Opacity(-9));
        Assert.Equal(LyricMotion.Depth(-1), LyricMotion.Depth(-1.000001), 4);
    }
}
