using DiscusDesktop.Core;

namespace DiscusDesktop.Tests;

public class VersionCompareTests
{
    private static Track MakeTrack(string id, string title, int year = 0, string? album = "Album", string? format = "FLAC",
        double? trackGain = null, double? trackPeak = null, string? uri = null) => new()
    {
        Id = id,
        Title = title,
        Artist = "Pink Floyd",
        Album = album,
        Year = year,
        Format = format,
        Source = TrackSource.Local,
        PlaybackUri = uri ?? $@"C:\Music\{id}.flac",
        Gain = trackGain is not null || trackPeak is not null
            ? new ReplayGainInfo(trackGain, null, trackPeak, null)
            : null,
    };

    [Fact]
    public void Classify_DetectsOriginalRemasterLiveAndVinylRip()
    {
        Assert.Equal(VersionKind.Original, VersionCompare.Classify(MakeTrack("1", "Time", 1973)));
        Assert.Equal(VersionKind.Remaster, VersionCompare.Classify(MakeTrack("2", "Time (2011 Remaster)", 2011)));
        Assert.Equal(VersionKind.Live, VersionCompare.Classify(MakeTrack("3", "Time (Live at Wembley)", 1974)));
        Assert.Equal(VersionKind.VinylRip, VersionCompare.Classify(MakeTrack("4", "Time [Vinyl Rip]", 1973)));
    }

    [Fact]
    public void GroupVersions_GroupsAndOrdersOriginalFirst()
    {
        var remaster = MakeTrack("2", "Time (2011 Remaster)", 2011);
        var original = MakeTrack("1", "Time", 1973);
        var live = MakeTrack("3", "Time - Live", 1994);
        var otherSong = MakeTrack("4", "Money", 1973);

        var grouped = VersionCompare.GroupVersions(remaster, [remaster, otherSong, live, original]);

        Assert.Equal(["1", "2", "3"], grouped.Select(t => t.Id));
        Assert.Same(original, VersionCompare.PreferOriginalMaster(remaster, original));
    }

    [Fact]
    public void LevelMatchedGain_AndCompareSummary_ReflectLoudnessAndHeadroom()
    {
        var orig = MakeTrack("1", "Time", 1973, trackGain: -1.5, trackPeak: 0.70);
        var remaster = MakeTrack("2", "Time (2011 Remaster)", 2011, trackGain: -7.5, trackPeak: 0.99);

        var gainA = VersionCompare.LevelMatchedGain(orig, null);
        var gainB = VersionCompare.LevelMatchedGain(remaster, null);
        Assert.True(gainA > gainB);

        var descA = VersionCompare.Describe(orig, null);
        var descB = VersionCompare.Describe(remaster, null);
        var summary = VersionCompare.CompareSummary(descA, descB);

        Assert.Contains("louder than A", summary);
        Assert.Contains("A has +", summary);
        Assert.Contains("more peak headroom", summary);
    }
}
