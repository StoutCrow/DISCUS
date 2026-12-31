using DiscusDesktop.Core;

namespace DiscusDesktop.Tests;

public sealed class DiscBurnPlanTests
{
    private static Track MakeTrack(string title, string? artist = "The Band", double seconds = 180) => new()
    {
        Id = title,
        Title = title,
        Artist = artist,
        Source = TrackSource.Local,
        PlaybackUri = $@"C:\music\{title}.mp3",
        Duration = TimeSpan.FromSeconds(seconds),
    };

    [Theory]
    [InlineData(0, 0)]
    [InlineData(-5, 0)]
    [InlineData(1, 2352)]
    [InlineData(2352, 2352)]
    [InlineData(2353, 4704)]
    [InlineData(4704, 4704)]
    public void PadToAudioSector_RoundsUpTo2352Multiple(long input, long expected)
    {
        Assert.Equal(expected, DiscBurnPlan.PadToAudioSector(input));
    }

    [Fact]
    public void AudioSecondsAndDataBytes_SumTrackTotals()
    {
        var tracks = new[]
        {
            new BurnTrack(MakeTrack("One", seconds: 125.5), "one.flac", 10_000_000),
            new BurnTrack(MakeTrack("Two", seconds: 200.0), "two.mp3", 5_500_000),
        };

        Assert.Equal(325.5, DiscBurnPlan.AudioSeconds(tracks), 3);
        Assert.Equal(15_500_000L, DiscBurnPlan.DataBytes(tracks));
    }

    [Fact]
    public void Fits_Checks74Min80MinAnd700MbCapacities()
    {
        var shortSet = new[] { new BurnTrack(MakeTrack("A", seconds: 4440), "a.wav", 500_000_000) };
        var mediumSet = new[] { new BurnTrack(MakeTrack("B", seconds: 4600), "b.flac", DiscBurnPlan.DataCdBytes) };
        var oversizedSet = new[] { new BurnTrack(MakeTrack("C", seconds: 4801), "c.flac", DiscBurnPlan.DataCdBytes + 1) };

        Assert.True(DiscBurnPlan.Fits(BurnMode.AudioCd, shortSet, DiscBurnPlan.Cd74Seconds));
        Assert.False(DiscBurnPlan.Fits(BurnMode.AudioCd, mediumSet, DiscBurnPlan.Cd74Seconds));
        Assert.True(DiscBurnPlan.Fits(BurnMode.AudioCd, mediumSet, DiscBurnPlan.Cd80Seconds));
        Assert.False(DiscBurnPlan.Fits(BurnMode.AudioCd, oversizedSet, DiscBurnPlan.Cd80Seconds));

        Assert.True(DiscBurnPlan.Fits(BurnMode.DataCd, mediumSet, DiscBurnPlan.DataCdBytes));
        Assert.False(DiscBurnPlan.Fits(BurnMode.DataCd, oversizedSet, DiscBurnPlan.DataCdBytes));
    }

    [Fact]
    public void UniqueDataNames_SanitizesInvalidCharsAndAvoidsCollisions()
    {
        var longArtist = new string('A', 40);
        var longTitle = new string('T', 40);

        var tracks = new[]
        {
            new BurnTrack(MakeTrack("Song: One?", "AC/DC"), @"C:\music\01.flac", 100),
            new BurnTrack(MakeTrack("   ", null), @"C:\music\02.mp3", 200),
            new BurnTrack(MakeTrack(longTitle, longArtist), @"C:\music\03.opus", 300),
            new BurnTrack(MakeTrack(longTitle, longArtist), @"C:\music\04.opus", 300),
        };

        var names = DiscBurnPlan.UniqueDataNames(tracks);

        Assert.Equal(4, names.Count);
        Assert.Equal("01 - AC_DC - Song_ One_.flac", names[0]);
        Assert.Equal("02 - Unknown Artist - Track.mp3", names[1]);
        Assert.All(names, n => Assert.True(n.Length <= 64));
        Assert.Equal(names.Count, names.Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    [Theory]
    [InlineData("Preparing to burn...", 0.02, BurnPhase.Verifying)]
    [InlineData("Decoding 1/10: Intro", 0.12, BurnPhase.Verifying)]
    [InlineData("Staging files...", 0.10, BurnPhase.Verifying)]
    [InlineData("Burning track 3/10...", 0.58, BurnPhase.Writing)]
    [InlineData("Burning data CD...", 0.50, BurnPhase.Writing)]
    [InlineData("Finalizing audio CD...", 0.92, BurnPhase.Finalizing)]
    [InlineData("Ejecting disc...", 0.98, BurnPhase.Finalizing)]
    [InlineData("Done", 1.0, BurnPhase.Complete)]
    [InlineData("Burn cancelled.", 0.42, BurnPhase.Failed)]
    public void ClassifyPhase_MapsBurnStagesToVisualPhases(string stage, double fraction, BurnPhase expected)
    {
        Assert.Equal(expected, DiscBurnPlan.ClassifyPhase(stage, fraction));
    }

    [Fact]
    public void ArcGeometry_ClampsSweepAndComputesClockwisePoints()
    {
        Assert.Equal(0.0, DiscBurnPlan.ArcSweepDegrees(-0.2), 6);
        Assert.Equal(179.995, DiscBurnPlan.ArcSweepDegrees(0.5), 3);
        Assert.Equal(359.99, DiscBurnPlan.ArcSweepDegrees(1.5), 6);

        var (topX, topY) = DiscBurnPlan.ArcPoint(42, 42, 39, 0);
        Assert.Equal(42, topX, 4);
        Assert.Equal(3, topY, 4);

        var (rightX, rightY) = DiscBurnPlan.ArcPoint(42, 42, 39, 90);
        Assert.Equal(81, rightX, 4);
        Assert.Equal(42, rightY, 4);
    }
}
