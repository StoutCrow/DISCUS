using System.Runtime.CompilerServices;
using DiscusDesktop.Core;

namespace DiscusDesktop.Tests;

public class ScreenVisualTests
{
    [Fact]
    public void SteppingGoesRoundAllOfThem_BothWays()
    {
        var all = Enum.GetValues<ScreenVisual>();
        var at = ScreenVisual.Grooves;
        foreach (var expected in all.Skip(1).Append(all[0]))
            Assert.Equal(expected, at = ScreenVisuals.Step(at, 1));
        Assert.Equal(all[^1], ScreenVisuals.Step(all[0], -1));
    }

    [Theory]
    [InlineData("Ink", ScreenVisual.Ink)]
    [InlineData("aurora", ScreenVisual.Aurora)]
    [InlineData("99", ScreenVisual.Grooves)]
    [InlineData("from a later version", ScreenVisual.Grooves)]
    [InlineData(null, ScreenVisual.Grooves)]
    public void ASavedNameThatIsUnknownGivesTheFirst(string? saved, ScreenVisual expected) => Assert.Equal(expected, ScreenVisuals.Parse(saved));

    [Fact]
    public void ColoursComeFromTheAccent_ThenTheCover_ThenCopper_AndAreNeverTooDarkToSee()
    {
        (byte, byte, byte)[] cover = [(10, 20, 40), (200, 30, 30)];
        var fromCover = ScreenVisuals.Colours(cover, null);
        Assert.Equal(4, fromCover.Length);
        Assert.Equal((byte)170, fromCover[0].B); // lifted, still blue
        Assert.True(fromCover[0].R < fromCover[0].G && fromCover[0].G < fromCover[0].B);
        Assert.Equal(((byte)200, (byte)30, (byte)30), fromCover[1]);

        Assert.Equal(((byte)0, (byte)200, (byte)0), ScreenVisuals.Colours(cover, (0, 200, 0))[0]);
        Assert.Equal(((byte)0xE3, (byte)0xA0, (byte)0x6B), ScreenVisuals.Colours([], null)[0]);
        Assert.Equal((byte)170, ScreenVisuals.Colours([(0, 0, 0)], null)[0].R);
    }

    [Fact]
    public void TheWholePictureNeverFlashes_HoweverHardTheBeat()
    {
        var motion = new VisualMotion();
        const double dt = 1.0 / 60;
        var light = new List<double>();
        for (var i = 0; i < 600; i++)
        {
            var on = i % 15 < 7; // four times a second between silence and everything
            var before = motion.Light;
            motion.Step(dt, on ? 1 : 0, on ? 1 : 0, on ? 1 : 0, on ? 1 : 0, playing: true, calm: false);
            Assert.True(Math.Abs(motion.Light - before) <= VisualMotion.LightPerSecond * dt + 1e-9);
            light.Add(motion.Light);
        }
        var swing = light.Chunk(30).Max(half => half.Max() - half.Min()); // within half a second, which is what a flash is; a slow drift is fine
        Assert.True(swing < 0.1, $"brightness swings by {swing:0.00}");
    }

    [Fact]
    public void Calm_NoBeatAndASlowerDrift()
    {
        var (lively, calm) = (new VisualMotion(), new VisualMotion());
        for (var i = 0; i < 300; i++)
        {
            lively.Step(1.0 / 60, 1, 1, 1, i % 30 == 0 ? 1 : 0, true, calm: false);
            calm.Step(1.0 / 60, 1, 1, 1, i % 30 == 0 ? 1 : 0, true, calm: true);
            Assert.Equal(0, calm.Pulse);
        }
        Assert.InRange(calm.Flow, 0.1, lively.Flow / 2);
    }

    [Fact]
    public void Paused_ItComesToRest()
    {
        var motion = new VisualMotion();
        for (var i = 0; i < 120; i++)
            motion.Step(1.0 / 60, 1, 1, 1, 1, playing: true, calm: false);
        Assert.False(motion.Still);
        for (var i = 0; i < 120; i++)
            motion.Step(1.0 / 60, 0, 0, 0, 0, playing: false, calm: false);
        Assert.True(motion.Still);
        var flow = motion.Flow;
        motion.Step(1.0 / 60, 0, 0, 0, 0, playing: false, calm: false);
        Assert.Equal(flow, motion.Flow);
    }

    [Fact]
    public void History_NewestFirst_AtTheSamePaceAtAnyFrameRate()
    {
        var (fast, slow) = (new SpectrumHistory(), new SpectrumHistory());
        var loud = Enumerable.Repeat(1f, SpectrumHistory.Bands).ToArray();
        var quiet = new float[SpectrumHistory.Bands];
        for (var i = 0; i < 121; i++)
            fast.Advance(1.0 / 120, loud);
        for (var i = 0; i < 21; i++)
            slow.Advance(1.0 / 20, loud);
        Assert.InRange(slow.Count - fast.Count, -0.1, 1.6);

        for (var i = 0; i < 4; i++)
            fast.Advance(1.0 / 120, quiet);
        Assert.Equal(0, fast.Pixels[2]); // red, first row
        Assert.Equal(255, fast.Pixels[SpectrumHistory.Stride + 2]);
        fast.Advance(1000, quiet); // the PC slept
        Assert.All(Enumerable.Range(0, SpectrumHistory.Rows), row => Assert.Equal(0, fast.Pixels[row * SpectrumHistory.Stride + 2]));
    }

    [Fact]
    public void History_TheWaveRisesWithoutAStep()
    {
        var history = new SpectrumHistory();
        var loud = Enumerable.Repeat(1f, SpectrumHistory.Bands).ToArray();
        for (var i = 0; i < 40; i++)
            history.Advance(1 / SpectrumHistory.RowsPerSecond + 1e-6, loud);
        for (var i = 0; i < 60; i++)
            history.Advance(1 / SpectrumHistory.RowsPerSecond + 1e-6, loud);
        var wave = Enumerable.Range(0, 100).Select(row => (int)history.Pixels[row * SpectrumHistory.Stride + 1]).ToArray();
        Assert.InRange(wave[0], 125, 132); // the same loudness for three seconds: flat water again
        Assert.True(wave.Max() > 220);
        Assert.All(wave.Zip(wave.Skip(1)), p => Assert.InRange(Math.Abs(p.First - p.Second), 0, 45));
    }

    /// <summary>The app loads the .ps files; forgetting tools\visuals\compile.ps1 after an edit would leave the old picture.</summary>
    [Theory]
    [InlineData(ScreenVisual.Grooves)]
    [InlineData(ScreenVisual.Orbit)]
    [InlineData(ScreenVisual.Landscape)]
    [InlineData(ScreenVisual.Ink)]
    [InlineData(ScreenVisual.Aurora)]
    [InlineData(ScreenVisual.Ripples)]
    public void TheCompiledVisualMatchesItsSource(ScreenVisual visual)
    {
        var source = Path.Combine(Folder(), $"{visual}.hlsl");
        Assert.Equal(File.ReadAllBytes(Path.ChangeExtension(source, ".ps")), Hlsl.Compile(source));
    }

    [Fact]
    public void Colours_HarmonizesMissingOrSingleSlots_InsteadOfRepeating()
    {
        var single = ScreenVisuals.Colours([(180, 70, 50)], null);
        Assert.Equal(4, single.Length);
        Assert.True(CoverPalette.Distance(single[0], single[1]) >= 20);
        Assert.True(CoverPalette.Distance(single[0], single[2]) >= 20);
        Assert.True(CoverPalette.Distance(single[1], single[2]) >= 20);

        var fromAccent = ScreenVisuals.Colours([], (40, 120, 220));
        Assert.Equal(4, fromAccent.Length);
        Assert.True(CoverPalette.Distance(fromAccent[0], fromAccent[1]) >= 20);
        Assert.True(CoverPalette.Distance(fromAccent[0], fromAccent[2]) >= 20);
    }

    [Fact]
    public void Motion_PulseHasSmoothAttackAndExponentialDecay()
    {
        var motion = new VisualMotion();
        const double dt = 1.0 / 60;
        motion.Step(dt, 0.8, 0.5, 0.3, 1.0, playing: true, calm: false);
        var first = motion.Pulse;
        Assert.InRange(first, 0.15, 0.55); // smooth attack, not an instant 0->1 snap

        for (var i = 0; i < 15; i++)
            motion.Step(dt, 0.8, 0.5, 0.3, 1.0, playing: true, calm: false);
        var peak = motion.Pulse;
        Assert.True(peak > 0.9);

        var prev = peak;
        for (var i = 0; i < 30; i++)
        {
            motion.Step(dt, 0.4, 0.3, 0.2, 0, playing: true, calm: false);
            Assert.True(motion.Pulse <= prev && motion.Pulse > 0);
            prev = motion.Pulse;
        }
    }

    [Fact]
    public void History_BlueChannelCapturesOnsetAndSettlesOnSteady()
    {
        var history = new SpectrumHistory();
        var loud = Enumerable.Repeat(1f, SpectrumHistory.Bands).ToArray();
        history.Advance(1 / SpectrumHistory.RowsPerSecond + 1e-6, loud);
        var onset = history.Pixels[2 * 4]; // blue channel on first row
        Assert.True(onset > 150);

        for (var i = 0; i < 30; i++)
            history.Advance(1 / SpectrumHistory.RowsPerSecond + 1e-6, loud);
        var settled = history.Pixels[2 * 4];
        Assert.True(settled < 20);
    }

    [Fact]
    public void LowResDot_HasRadialFalloffAndAdditiveGlow()
    {
        var buf = new byte[LowResVisuals.Width * LowResVisuals.Height * 4];
        LowResVisuals.Dot(buf, 40, 30, 4, (200, 100, 50), 0.8);
        var center = (30 * LowResVisuals.Width + 40) * 4;
        var edge = (34 * LowResVisuals.Width + 44) * 4;
        Assert.True(buf[center + 2] > buf[edge + 2]);
        Assert.Equal(0, buf[edge + 3]); // corner of bounding box is outside circle radius
    }

    private static string Folder([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, @"..\..\src\DiscusDesktop.App\Effects\Visuals"));
}
