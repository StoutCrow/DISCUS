using DiscusDesktop.Core;

namespace DiscusDesktop.Tests;

public class ComplexLookTests
{
    private static TimeSpan S(double seconds) => TimeSpan.FromSeconds(seconds);

    [Fact]
    public void WordTags_AreKeptAsPositionsInTheText()
    {
        var line = LrcParser.Parse("[00:10.00] <00:10.00>Hello <00:11.50>world<00:12.00>")!.Lines[0];
        Assert.Equal("Hello world", line.Text);
        Assert.Equal([new LyricWord(0, S(10)), new LyricWord(6, S(11.5)), new LyricWord(11, S(12))], line.Words);
    }

    [Fact]
    public void WordTags_FollowRepeatedStampsAndOffset()
    {
        var lines = LrcParser.Parse("[offset:1000]\n[00:10.00][00:30.00]<00:10.00>la <00:11.00>la")!.Lines;
        Assert.Equal([S(9), S(10)], lines[0].Words!.Select(w => w.Time));
        Assert.Equal([S(29), S(30)], lines[1].Words!.Select(w => w.Time));
    }

    [Fact]
    public void LineWithoutWordTags_HasNoWords() => Assert.Null(LrcParser.Parse("[00:01.00]plain")!.Lines[0].Words);

    [Fact]
    public void Pieces_WithoutWordTimes_ShareTheLineByCharacters_At130MsEachAtMost()
    {
        var line = new LyricLine(S(10), "ab cd ef gh"); // 11 characters: 1.43 s at most
        var parts = LyricPieces.Cut(line, S(60));
        Assert.Equal([0, 3, 6, 9], parts.Select(p => p.Start));
        Assert.Equal(10000, parts[0].From);
        Assert.Equal(11430, parts[^1].To, 6);
        Assert.Equal(10475, LyricPieces.Cut(line, S(10.5))[^1].To, 6); // the next line cuts it off, at 95% of the gap
    }

    [Fact]
    public void Pieces_WithWordTimes_RunFromTagToTag_AndTheClosingTagEndsTheLastOne()
    {
        var line = LrcParser.Parse("[00:10.00]<00:10.00>Hello <00:13.00>world<00:14.00>")!.Lines[0];
        var parts = LyricPieces.Cut(line, S(20));
        Assert.Equal([(0, 6, 10000.0, 13000.0), (6, 11, 13000.0, 14000.0)], parts.Select(p => (p.Start, p.End, p.From, p.To)));
        Assert.Equal(S(14), LyricPieces.EndOf(line));
        Assert.Null(LyricPieces.EndOf(new LyricLine(S(10), "no tags")));
    }

    [Theory]
    [InlineData("flac", 16, 44100, 900, "FLAC 16/44.1")]
    [InlineData(".flac", 24, 96000, 0, "FLAC 24/96")]
    [InlineData("mp3", 0, 44100, 320, "MP3 320")]
    [InlineData("m4a", 0, 44100, 256, "AAC 256")]
    [InlineData("flac", 0, 0, 0, "FLAC")]
    [InlineData("", 16, 44100, 0, null)]
    public void FormatBadge_SkipsWhatIsUnknown(string suffix, int depth, int rate, int kbps, string? badge) =>
        Assert.Equal(badge, TrackFormat.Badge(suffix, depth, rate, kbps));

    [Fact]
    public void Envelope_ScalesToTheLoudestBar_AndPlaceholderIsStable()
    {
        var bars = Waveforms.Envelope([.. Enumerable.Range(0, 1000).Select(i => i < 500 ? 0f : 0.5f)])!;
        Assert.Equal(Waveforms.Bars, bars.Length);
        Assert.Equal(0.06f, bars[0]);
        Assert.Equal(1f, bars[^1]);
        Assert.Null(Waveforms.Envelope([]));
        Assert.Equal(Waveforms.Placeholder("abc"), Waveforms.Placeholder("abc"));
        Assert.NotEqual(Waveforms.Placeholder("abc"), Waveforms.Placeholder("abd"));
    }

    [Fact]
    public void VisualizerSettings_SurviveASave_AndABadPresetFallsBack()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        try
        {
            new AppSettings { VisualizerOn = false, Visualizer = VisualizerPreset.ColourField, ReducedEffects = true }.Save(path);
            var loaded = AppSettings.Load(path);
            Assert.False(loaded.VisualizerOn);
            Assert.True(loaded.ReducedEffects);
            Assert.Equal(VisualizerPreset.ColourField, loaded.Visualizer);
            File.WriteAllText(path, "{\"Visualizer\":99}");
            Assert.Equal(VisualizerPreset.Grooves, AppSettings.Load(path).Visualizer);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void AWordWithItsOwnEnd_IsSungUntilThen_AndMayBeHeldIntoTheNextLine()
    {
        var line = new LyricLine(TimeSpan.Zero, "ah oh",
            [new LyricWord(0, TimeSpan.Zero, TimeSpan.FromSeconds(1)), new LyricWord(3, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5))]);
        var pieces = LyricPieces.Cut(line, TimeSpan.FromSeconds(4));
        Assert.Equal([1000.0, 5000.0], pieces.Select(p => p.To));
        Assert.All(pieces, p => Assert.True(p.Real));
        Assert.Equal(TimeSpan.FromSeconds(5), LyricPieces.EndOf(line));
    }

    [Fact]
    public void ComputedPresets_AreNotOfferedWhileReduced()
    {
        Assert.Contains(VisualizerPreset.Warp, VisualizerPresets.Available(false));
        Assert.DoesNotContain(VisualizerPresets.Available(true), p => p is VisualizerPreset.Plasma or VisualizerPreset.Warp);
        // Orbital Grooves is drawn, not computed, so it is still offered while reduced
        Assert.Equal(VisualizerPreset.Grooves, VisualizerPresets.Step(VisualizerPreset.ColourField, 1, true));
        Assert.Equal(VisualizerPreset.Plasma, VisualizerPresets.Step(VisualizerPreset.ColourField, 1, false));
        Assert.Equal(VisualizerPreset.MilkDrop, VisualizerPresets.Step(VisualizerPreset.Grooves, -1, false)); // the list wraps round to its last preset
        Assert.Contains(VisualizerPresets.Step(VisualizerPreset.Warp, 1, true), VisualizerPresets.Available(true));
        Assert.Equal(VisualizerPreset.Landscape, VisualizerPresets.Step(VisualizerPreset.OrbitalGrooves, 1, true));
    }

    [Fact]
    public void ComputedPresets_DrawValidPictures_AndWarpTrailsDieOut()
    {
        var size = LowResVisuals.Width * LowResVisuals.Height * 4;
        (byte, byte, byte)[] colours = [(255, 0, 0), (0, 255, 0), (0, 0, 255), (255, 255, 255)];
        var plasma = new byte[size];
        LowResVisuals.Plasma(plasma, 3, 1, 1, 1, colours, 0.5);
        for (var o = 0; o < size; o += 4)
            Assert.True(plasma[o] <= plasma[o + 3] && plasma[o + 1] <= plasma[o + 3] && plasma[o + 2] <= plasma[o + 3]); // premultiplied

        var a = new byte[size];
        var b = new byte[size];
        LowResVisuals.Dot(a, 80, 45, 3, (255, 255, 255), 1);
        LowResVisuals.Dot(a, -5, 500, 3, (255, 255, 255), 1); // off the picture: nothing, no crash
        for (var i = 0; i < 200; i++)
        {
            LowResVisuals.Warp(a, b, 1.03, 0.02, 0.95);
            (a, b) = (b, a);
        }
        Assert.All(a, v => Assert.Equal(0, v));
    }

    [Fact]
    public void TheVisualizersOfEveryDiscusComeFirst_InTheSameOrder()
    {
        Assert.Equal(["Grooves", "Orbital Grooves", "Landscape", "Ink", "Aurora", "Ripples", "LCD Pixels", "Particles", "Bars"],
            VisualizerPresets.InOrder.Take(9).Select(p => VisualizerPresets.OnChip(p) is { } v ? ScreenVisuals.Name(v) : p switch
            {
                VisualizerPreset.OrbitalGrooves => ScreenVisuals.Name(ScreenVisual.Orbit),
                VisualizerPreset.LcdPixels => ScreenVisuals.Name(ScreenVisual.Pixels),
                _ => p.ToString(),
            }));
        Assert.Equal(Enum.GetValues<VisualizerPreset>().Length, VisualizerPresets.InOrder.Distinct().Count());
        Assert.Equal(Enum.GetValues<ScreenVisual>().Select(ScreenVisuals.Name), ["Grooves", "Orbital Grooves", "Landscape", "Ink", "Aurora", "Ripples", "LCD Pixels", "Particles", "Bars", "MilkDrop", "Memories"]);
        Assert.True(VisualizerPresets.Gain(Reactivity.Calm) < 1 && VisualizerPresets.Gain(Reactivity.Vivid) > 1);
    }
}
