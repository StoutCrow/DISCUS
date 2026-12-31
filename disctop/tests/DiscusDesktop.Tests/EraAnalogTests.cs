using System.Text.Json;
using DiscusDesktop.Core;

namespace DiscusDesktop.Tests;

public class EraAnalogTests
{
    [Theory]
    [InlineData(1958)]
    [InlineData(1969)]
    [InlineData(1977)]
    [InlineData(1981)]
    public void Resolve_Pre1982_MapsToVinylTurntable(int year)
    {
        var style = EraAnalog.Resolve(year, isHomemadeMixtape: false);
        Assert.Equal(EraAnalogMedium.Vinyl, style.Medium);
        Assert.Equal(AnalogLook.Vinyl, style.Look);
        Assert.False(style.IsHomemadeMixtape);
    }

    [Theory]
    [InlineData(1982)]
    [InlineData(1986)]
    [InlineData(1992)]
    public void Resolve_1982To1992_MapsToCassetteTape(int year)
    {
        var style = EraAnalog.Resolve(year, isHomemadeMixtape: false);
        Assert.Equal(EraAnalogMedium.Cassette, style.Medium);
        Assert.Equal(AnalogLook.Cassette, style.Look);
        Assert.False(style.IsHomemadeMixtape);
    }

    [Theory]
    [InlineData(1993)]
    [InlineData(2004)]
    [InlineData(2025)]
    [InlineData(null)]
    [InlineData(0)]
    [InlineData(-1)]
    public void Resolve_1993PlusOrUnknown_MapsToCompactDisc(int? year)
    {
        var style = EraAnalog.Resolve(year, isHomemadeMixtape: false);
        Assert.Equal(EraAnalogMedium.CompactDisc, style.Medium);
        Assert.Equal(AnalogLook.Cd, style.Look);
        Assert.False(style.IsHomemadeMixtape);
    }

    [Fact]
    public void Resolve_HomemadeMixtape_MapsToCassetteOrBurnedCdR()
    {
        var classicTape = EraAnalog.Resolve(null, isHomemadeMixtape: true);
        Assert.Equal(EraAnalogMedium.Cassette, classicTape.Medium);
        Assert.Equal(AnalogLook.Cassette, classicTape.Look);
        Assert.True(classicTape.IsHomemadeMixtape);

        var eightiesTape = EraAnalog.Resolve(1988, isHomemadeMixtape: true);
        Assert.Equal(EraAnalogMedium.Cassette, eightiesTape.Medium);
        Assert.Equal(AnalogLook.Cassette, eightiesTape.Look);

        var burnedCd = EraAnalog.Resolve(2003, isHomemadeMixtape: true);
        Assert.Equal(EraAnalogMedium.BurnedCdR, burnedCd.Medium);
        Assert.Equal(AnalogLook.Cd, burnedCd.Look);
        Assert.True(burnedCd.IsBurnedCdR);
        Assert.True(burnedCd.IsHomemadeMixtape);
    }

    [Fact]
    public void TonearmAngle_TracksOuterToInnerGroove_LiftsOnPause_RestsOnStop()
    {
        var startPlaying = EraAnalog.TonearmAngle(0.0, isPlaying: true, isStopped: false);
        var midPlaying = EraAnalog.TonearmAngle(0.5, isPlaying: true, isStopped: false);
        var endPlaying = EraAnalog.TonearmAngle(1.0, isPlaying: true, isStopped: false);

        Assert.Equal(AnalogDecks.NeedleAngle(0.0), startPlaying, 6);
        Assert.Equal(AnalogDecks.NeedleAngle(1.0), endPlaying, 6);
        Assert.True(endPlaying > midPlaying && midPlaying > startPlaying);

        var paused = EraAnalog.TonearmAngle(0.4, isPlaying: false, isStopped: false);
        Assert.Equal(AnalogDecks.NeedleAngle(0.4) + EraAnalog.TonearmPauseLiftAngle, paused, 6);

        var stopped = EraAnalog.TonearmAngle(0.4, isPlaying: false, isStopped: true);
        Assert.Equal(EraAnalog.TonearmRestAngle, stopped, 6);
    }

    [Fact]
    public void ReelTransfer_TransfersDiameterProportionallyAndConservesArea()
    {
        var (lScale0, rScale0, lDiam0, rDiam0) = EraAnalog.ReelTransfer(0.0);
        Assert.Equal(1.0, lScale0, 6);
        Assert.Equal(AnalogDecks.FullReel * 2, lDiam0, 6);
        Assert.Equal(AnalogDecks.EmptyReel * 2, rDiam0, 6);
        Assert.True(lScale0 > rScale0);

        var (lScale1, rScale1, lDiam1, rDiam1) = EraAnalog.ReelTransfer(1.0);
        Assert.Equal(1.0, rScale1, 6);
        Assert.Equal(AnalogDecks.EmptyReel * 2, lDiam1, 6);
        Assert.Equal(AnalogDecks.FullReel * 2, rDiam1, 6);
        Assert.True(rScale1 > lScale1);

        var expectedArea = lDiam0 * lDiam0 + rDiam0 * rDiam0;
        var prevLeft = lDiam0;
        var prevRight = rDiam0;
        foreach (var p in new[] { 0.25, 0.5, 0.75, 1.0 })
        {
            var (_, _, ld, rd) = EraAnalog.ReelTransfer(p);
            Assert.True(ld < prevLeft);
            Assert.True(rd > prevRight);
            Assert.Equal(expectedArea, ld * ld + rd * rd, 5);
            prevLeft = ld;
            prevRight = rd;
        }
    }

    [Fact]
    public void AppSettings_EraDependentAnalog_DefaultsFalse_AndPersists()
    {
        var defaults = new AppSettings();
        Assert.False(defaults.EraDependentAnalog);

        defaults.EraDependentAnalog = true;
        var json = JsonSerializer.Serialize(defaults);
        var loaded = JsonSerializer.Deserialize<AppSettings>(json);
        Assert.NotNull(loaded);
        Assert.True(loaded!.EraDependentAnalog);
    }
}
