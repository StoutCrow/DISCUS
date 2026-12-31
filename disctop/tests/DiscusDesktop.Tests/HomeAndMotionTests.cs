using DiscusDesktop.Core;
using Xunit;

namespace DiscusDesktop.Tests;

public class HomeAndMotionTests
{
    [Fact]
    public void FormatDisplayArtist_FormatsSemicolonsWithoutMutatingTrack()
    {
        var track = new Track
        {
            Id = "id-1",
            Title = "Black Sheep",
            Artist = "Metric; Brie Larson",
            Album = "Scott Pilgrim",
            Source = TrackSource.Local,
            PlaybackUri = "song.flac",
        };
        Assert.Equal("Metric, Brie Larson", TrackFormat.FormatDisplayArtist(track.Artist));
        Assert.Equal("Metric; Brie Larson", track.Artist);
        Assert.Equal("Single Artist", TrackFormat.FormatDisplayArtist("Single Artist"));
        Assert.Equal("", TrackFormat.FormatDisplayArtist(null));
    }

    [Fact]
    public void AppSettings_ListeningGroupIsOpenByDefault()
    {
        var settings = new AppSettings();
        Assert.Contains("Listening", settings.OpenGroups);
    }

    [Theory]
    [InlineData(0, 1, 5, TrackSwitchDirection.Neutral, TrackSwitchDirection.Forward)]
    [InlineData(3, 1, 5, TrackSwitchDirection.Neutral, TrackSwitchDirection.Backward)]
    [InlineData(4, 0, 5, TrackSwitchDirection.Neutral, TrackSwitchDirection.Forward)]
    [InlineData(0, 4, 5, TrackSwitchDirection.Neutral, TrackSwitchDirection.Backward)]
    [InlineData(1, 1, 5, TrackSwitchDirection.Neutral, TrackSwitchDirection.Neutral)]
    [InlineData(1, 0, 2, TrackSwitchDirection.Forward, TrackSwitchDirection.Forward)]
    [InlineData(0, 1, 2, TrackSwitchDirection.Backward, TrackSwitchDirection.Backward)]
    public void ResolveSwitchDirection_HandlesIndexWrapAndHints(
        int previousIndex,
        int currentIndex,
        int queueCount,
        TrackSwitchDirection hint,
        TrackSwitchDirection expected)
    {
        Assert.Equal(expected, PlaybackMotionMath.ResolveSwitchDirection(previousIndex, currentIndex, queueCount, hint));
    }

    [Fact]
    public void SpinInertia_RampsUpOnPlayAndCoastsToRestOnPause()
    {
        var inertia = new SpinInertia();
        inertia.Reset(10.0);
        Assert.Equal(0.0, inertia.Velocity);
        Assert.False(inertia.IsCoasting);

        // Ramp up over several 60fps frames while playing
        var t = 10.0;
        for (var i = 0; i < 30; i++)
        {
            t += 1.0 / 60;
            inertia.Step(1.0 / 60, playing: true, songSeconds: t);
        }
        Assert.InRange(inertia.Velocity, 0.99, 1.0);
        Assert.False(inertia.IsCoasting);

        // Pause: should coast smoothly instead of freezing immediately
        var atPause = inertia.Step(1.0 / 60, playing: false, songSeconds: t);
        Assert.True(inertia.IsCoasting);
        Assert.True(inertia.Velocity > 0.8);
        var nextCoast = inertia.Step(1.0 / 60, playing: false, songSeconds: t);
        Assert.True(nextCoast > atPause);

        // After ~1.5s of coasting, velocity reaches zero
        for (var i = 0; i < 100; i++)
            inertia.Step(1.0 / 60, playing: false, songSeconds: t);
        Assert.Equal(0.0, inertia.Velocity);
        Assert.False(inertia.IsCoasting);
    }

    [Fact]
    public void SpinInertia_SnapsWhenSeekingWhilePaused()
    {
        var inertia = new SpinInertia();
        inertia.Reset(5.0);
        inertia.Step(1.0 / 60, playing: true, songSeconds: 5.0);
        inertia.Step(1.0 / 60, playing: false, songSeconds: 5.0);
        Assert.True(inertia.IsCoasting);

        var snapped = inertia.Step(1.0 / 60, playing: false, songSeconds: 42.0);
        Assert.Equal(42.0, snapped);
        Assert.Equal(0.0, inertia.Velocity);
        Assert.False(inertia.IsCoasting);
    }

    [Fact]
    public void Approach_SmoothlyConvergesTowardTarget()
    {
        var val = 0.0;
        for (var i = 0; i < 20; i++)
            val = PlaybackMotionMath.Approach(val, 1.0, 1.0 / 60, 12.0);
        Assert.InRange(val, 0.95, 1.0);
        Assert.Equal(val, PlaybackMotionMath.Approach(val, 1.0, 0, 12.0));
    }

    [Fact]
    public void HoverHints_DefaultsToSmartAndRoundTrips()
    {
        var settings = new AppSettings();
        Assert.Equal(HoverHintsMode.Smart, settings.HoverHints);

        var temp = Path.Combine(Path.GetTempPath(), $"discus-hover-{Guid.NewGuid():N}.json");
        try
        {
            settings.HoverHints = HoverHintsMode.Minimal;
            settings.Save(temp);
            var loaded = AppSettings.Load(temp);
            Assert.Equal(HoverHintsMode.Minimal, loaded.HoverHints);
        }
        finally
        {
            if (File.Exists(temp))
                File.Delete(temp);
        }
    }

    [Fact]
    public void HoverHintsPolicy_SuppressesObviousButtonsInSmartAndAllInOff()
    {
        Assert.Equal(950, HoverHintsPolicy.InitialShowDelayMs(HoverHintsMode.Smart));
        Assert.True(HoverHintsPolicy.InitialShowDelayMs(HoverHintsMode.Minimal) >= 950);

        Assert.False(HoverHintsPolicy.IsToolTipEnabled(HoverHintsMode.Smart, "PlayButton"));
        Assert.False(HoverHintsPolicy.IsToolTipEnabled(HoverHintsMode.Smart, "PrevButton"));
        Assert.False(HoverHintsPolicy.IsToolTipEnabled(HoverHintsMode.Smart, "NextButton"));
        Assert.False(HoverHintsPolicy.IsToolTipEnabled(HoverHintsMode.Smart, "HomeButton"));
        Assert.False(HoverHintsPolicy.IsToolTipEnabled(HoverHintsMode.Smart, "LibraryNav"));
        Assert.False(HoverHintsPolicy.IsToolTipEnabled(HoverHintsMode.Smart, "PlaylistsTab"));
        Assert.False(HoverHintsPolicy.IsToolTipEnabled(HoverHintsMode.Smart, "VolumeSlider"));

        Assert.True(HoverHintsPolicy.IsToolTipEnabled(HoverHintsMode.Smart, "BurnButton"));
        Assert.True(HoverHintsPolicy.IsToolTipEnabled(HoverHintsMode.Smart, "VisualizerButton"));
        Assert.True(HoverHintsPolicy.IsToolTipEnabled(HoverHintsMode.Smart, "LyricsTab"));
        Assert.True(HoverHintsPolicy.IsToolTipEnabled(HoverHintsMode.Smart, null));

        Assert.False(HoverHintsPolicy.IsToolTipEnabled(HoverHintsMode.Off, "BurnButton"));
        Assert.False(HoverHintsPolicy.IsToolTipEnabled(HoverHintsMode.Off, "PlayButton"));
        Assert.False(HoverHintsPolicy.IsToolTipEnabled(HoverHintsMode.Off, null));
    }

    [Fact]
    public void MotionTimings_UseSmoothSlowerSwapAndTitleRollDurations()
    {
        Assert.InRange(MotionTimings.NowTitleSlideMs, 360, 420);
        Assert.InRange(MotionTimings.NowArtistSlideMs, 360, 420);
        Assert.InRange(MotionTimings.MiniTitleSlideMs, 360, 420);
        Assert.InRange(MotionTimings.MiniArtistSlideMs, 360, 420);
        Assert.InRange(MotionTimings.CoverSwapMs, 320, 380);
        Assert.InRange(MotionTimings.SmartHoverInitialDelayMs, 900, 1200);
    }

    [Fact]
    public void CaseShowcaseFrame_NeverMirrorsAndCyclesAllThreeFaces()
    {
        var seenFaces = new HashSet<int>();
        for (var deg = 0; deg < 540; deg += 15)
        {
            var (scaleX, skewY, faceIndex) = PlaybackMotionMath.CaseShowcaseFrame(deg);
            Assert.InRange(scaleX, 0.04, 1.0);
            Assert.InRange(skewY, -5.5001, 5.5001);
            Assert.InRange(faceIndex, 0, 2);
            seenFaces.Add(faceIndex);
        }
        Assert.Equal([0, 1, 2], seenFaces.OrderBy(x => x).ToArray());

        // Negative wrap-around behaves identically
        var (negScale, negSkew, negFace) = PlaybackMotionMath.CaseShowcaseFrame(-180);
        Assert.Equal(1.0, negScale, 6);
        Assert.Equal(0.0, negSkew, 4);
        Assert.Equal(2, negFace);
    }
}
