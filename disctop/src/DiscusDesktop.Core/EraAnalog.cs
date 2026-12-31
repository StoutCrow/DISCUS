namespace DiscusDesktop.Core;

public enum EraAnalogMedium
{
    Vinyl,
    Cassette,
    CompactDisc,
    BurnedCdR,
}

/// <summary>Resolved analog deck style for a song's release era or mixtape origin.</summary>
public sealed record EraAnalogStyle(
    EraAnalogMedium Medium,
    AnalogLook Look,
    string Label,
    bool IsHomemadeMixtape)
{
    public bool IsBurnedCdR => Medium == EraAnalogMedium.BurnedCdR;
}

/// <summary>Maps release years and homemade mixtapes to era-authentic analog decks, plus pure tonearm/reel math.</summary>
public static class EraAnalog
{
    public const int VinylCutoffYear = 1982;
    public const int CassetteEndYear = 1992;
    public const int BurnedCdRCutoffYear = 1998;

    /// <summary>Rest angle (degrees) when the turntable tonearm is parked off the record.</summary>
    public const double TonearmRestAngle = -28.0;

    /// <summary>Slight lift angle offset (degrees) when the turntable is paused on a groove.</summary>
    public const double TonearmPauseLiftAngle = 2.2;

    /// <summary>Resolves the era-appropriate analog style:
    /// pre-1982 -> Vinyl, 1982-1992 -> Cassette, 1993+ or unknown -> Compact Disc,
    /// and homemade mixtapes -> Cassette (or Burned CD-R for 1998+).</summary>
    public static EraAnalogStyle Resolve(int? releaseYear, bool isHomemadeMixtape = false)
    {
        if (isHomemadeMixtape)
        {
            if (releaseYear is >= BurnedCdRCutoffYear)
                return new EraAnalogStyle(EraAnalogMedium.BurnedCdR, AnalogLook.Cd, "Burned CD-R", true);
            return new EraAnalogStyle(EraAnalogMedium.Cassette, AnalogLook.Cassette, "Mixtape Cassette", true);
        }

        if (releaseYear is > 0 and < VinylCutoffYear)
            return new EraAnalogStyle(EraAnalogMedium.Vinyl, AnalogLook.Vinyl, "Vinyl Turntable", false);

        if (releaseYear is >= VinylCutoffYear and <= CassetteEndYear)
            return new EraAnalogStyle(EraAnalogMedium.Cassette, AnalogLook.Cassette, "Cassette Tape", false);

        return new EraAnalogStyle(EraAnalogMedium.CompactDisc, AnalogLook.Cd, "Compact Disc", false);
    }

    /// <summary>Target tonearm angle in degrees: rests off-record when stopped, lifts slightly when paused,
    /// and tracks from outer groove (0.0) to inner run-out groove (1.0) while playing.</summary>
    public static double TonearmAngle(double progress, bool isPlaying, bool isStopped = false)
    {
        if (isStopped)
            return TonearmRestAngle;
        var grooveAngle = AnalogDecks.NeedleAngle(progress);
        return isPlaying ? grooveAngle : grooveAngle + TonearmPauseLiftAngle;
    }

    /// <summary>Proportional left/right cassette reel tape diameters and normalized scales (relative to FullReel) for playback progress.</summary>
    public static (double LeftScale, double RightScale, double LeftDiameter, double RightDiameter) ReelTransfer(double progress)
    {
        var (leftRadius, rightRadius) = AnalogDecks.Reels(progress);
        return (
            leftRadius / AnalogDecks.FullReel,
            rightRadius / AnalogDecks.FullReel,
            leftRadius * 2,
            rightRadius * 2);
    }
}
