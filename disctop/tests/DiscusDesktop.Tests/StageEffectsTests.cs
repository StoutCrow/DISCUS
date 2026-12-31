using DiscusDesktop.Core;

namespace DiscusDesktop.Tests;

public class StageEffectsTests
{
    private static void Run(StageEffects e, double ms, double seconds)
    {
        for (var t = 0.0; t < seconds; t += ms / 1000)
            e.Steps.Add(ms / 1000, playing: true);
    }

    [Fact]
    public void OnASlowPc_TheVisualizerGetsSimpler_AfterEverythingElse_AndItAllComesBack()
    {
        var e = new StageEffects();
        Assert.True(e is { Blur: true, Glow: true, Motion: true, Simple: false });
        Run(e, 40, 4);
        Assert.True(e is { Blur: false, Glow: true, Motion: true, Simple: false });
        Run(e, 40, 600); // every step there is
        Assert.True(e is { Blur: false, Glow: false, Motion: false, Simple: true });
        Run(e, 16.7, 200);
        Assert.True(e is { Blur: true, Glow: true, Motion: true, Simple: false });
    }
}
