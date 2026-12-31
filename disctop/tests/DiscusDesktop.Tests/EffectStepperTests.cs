using DiscusDesktop.Core;

namespace DiscusDesktop.Tests;

public class EffectStepperTests
{
    /// <summary>A fake clock: feeds frames of <paramref name="ms"/> for <paramref name="seconds"/> and returns the changes of level.</summary>
    private static int Run(EffectStepper s, double ms, double seconds, bool playing = true)
    {
        var changes = 0;
        for (var t = 0.0; t < seconds; t += ms / 1000)
            if (s.Add(ms / 1000, playing))
                changes++;
        return changes;
    }

    [Fact]
    public void StepsDownOneLevelAtATime_AndStopsAtTheLast()
    {
        var s = new EffectStepper(4);
        Run(s, 30, 2.9);
        Assert.Equal(0, s.Level);
        Run(s, 30, 0.2);
        Assert.Equal(1, s.Level);
        Run(s, 30, 4.8); // two seconds to settle, then not yet three more
        Assert.Equal(1, s.Level);
        Run(s, 30, 60);
        Assert.Equal(4, s.Level);
    }

    [Fact]
    public void ComesBackOneAtATime_AfterTwentyFastSeconds()
    {
        var s = new EffectStepper(4);
        Run(s, 30, 9);
        Assert.Equal(2, s.Level);
        Run(s, 16.7, 19);
        Assert.Equal(2, s.Level);
        Run(s, 16.7, 6);
        Assert.Equal(1, s.Level);
        Run(s, 16.7, 30);
        Assert.Equal(0, s.Level);
    }

    [Fact]
    public void BetweenFastAndSlow_NothingChanges_AndOneSlowStretchStartsTheCountAgain()
    {
        var s = new EffectStepper(4);
        Run(s, 30, 4);
        Assert.Equal(1, s.Level);
        Assert.Equal(0, Run(s, 22, 300));
        Run(s, 16.7, 15);
        Run(s, 22, 4);
        Run(s, 16.7, 15);
        Assert.Equal(1, s.Level);
    }

    [Fact]
    public void AnEffectThatFailsAgain_WaitsTwiceAsLong_UntilItHolds()
    {
        var s = new EffectStepper(4);
        Run(s, 30, 4);
        Run(s, 16.7, 27);
        Assert.Equal(0, s.Level);
        Run(s, 30, 6); // too much again
        Assert.Equal(1, s.Level);
        Assert.Equal(40, s.WaitFor(0));
        Run(s, 16.7, 30);
        Assert.Equal(1, s.Level);
        Run(s, 16.7, 16);
        Assert.Equal(0, s.Level);
        Run(s, 16.7, 70); // held for over a minute
        Assert.Equal(20, s.WaitFor(0));
    }

    [Fact]
    public void Backoff_IsCapped_AndNeverFlickers()
    {
        var s = new EffectStepper(1);
        var changes = 0;
        for (var i = 0; i < 3600; i++) // an hour in which the effect is always too much: slow with it on, fast without
            changes += Run(s, s.Level == 0 ? 30 : 16.7, 1);
        Assert.Equal(320, s.WaitFor(0));
        Assert.InRange(changes, 10, 35);
    }

    [Fact]
    public void PausedOrStalledFrames_CountForNothing()
    {
        var s = new EffectStepper(4);
        Run(s, 66, 60, playing: false);
        Assert.Equal(0, s.Level);
        Run(s, 30, 4);
        Run(s, 16.7, 100, playing: false); // a still screen gives nothing back
        Assert.Equal(1, s.Level);
        Run(s, 30, 2.5);
        s.Add(5, true); // slept
        Run(s, 30, 2.5);
        Assert.Equal(1, s.Level);
    }
}
