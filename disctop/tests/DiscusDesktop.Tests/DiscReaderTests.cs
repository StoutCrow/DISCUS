using DiscusDesktop.Core;

namespace DiscusDesktop.Tests;

public class DiscReaderTests
{
    [Fact]
    public void ComputeMusicBrainzDiscId_SingleTrack_MatchesExpectedVector()
    {
        var toc = new CdToc(
            FirstTrack: 1,
            LastTrack: 1,
            LeadOutLba: 15000,
            Tracks: [new CdTrackEntry(1, 0, 15000, DiscReader.DurationFromSectors(15000))]);

        var discId = DiscReader.ComputeMusicBrainzDiscId(toc);

        Assert.Equal("7V9VbL0ETnT9G9qMYcT2pyge1Q0-", discId);
    }

    [Fact]
    public void ComputeMusicBrainzDiscId_MultiTrack_UsesUrlSafeBase64()
    {
        var toc = new CdToc(
            FirstTrack: 1,
            LastTrack: 3,
            LeadOutLba: 45000,
            Tracks:
            [
                new CdTrackEntry(1, 0, 15000, DiscReader.DurationFromSectors(15000)),
                new CdTrackEntry(2, 15000, 17000, DiscReader.DurationFromSectors(17000)),
                new CdTrackEntry(3, 32000, 13000, DiscReader.DurationFromSectors(13000))
            ]);

        var discId = DiscReader.ComputeMusicBrainzDiscId(toc);

        Assert.Equal("p9ycIVdq_we2_orugaYvYQtp2m4-", discId);
    }

    [Fact]
    public void DurationFromSectors_ConvertsRedBookFramesAt75PerSecond()
    {
        Assert.Equal(TimeSpan.Zero, DiscReader.DurationFromSectors(0));
        Assert.Equal(TimeSpan.FromSeconds(1), DiscReader.DurationFromSectors(75));
        Assert.Equal(TimeSpan.FromMinutes(1), DiscReader.DurationFromSectors(4500));
    }

    [Fact]
    public void ComputeMusicBrainzDiscId_InvalidTrackRange_Throws()
    {
        var toc = new CdToc(0, 1, 15000, []);
        Assert.Throws<ArgumentOutOfRangeException>(() => DiscReader.ComputeMusicBrainzDiscId(toc));
    }
}
