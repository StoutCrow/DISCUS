namespace DiscusDesktop.Core;

/// <summary>The light on the big player by the time of day: daylight from a window in the morning, none in the middle of the
/// day, a warm lamp in the evening and at night.</summary>
public static class RoomLight
{
    /// <returns>The colour of the light and how strong it is, 0 to 255; strength 0 is no light.</returns>
    public static (byte R, byte G, byte B, byte Strength) At(int hour) => hour switch
    {
        >= 6 and < 11 => (0xCF, 0xE3, 0xFF, 0x2E),
        >= 11 and < 17 => (0, 0, 0, 0),
        >= 17 and < 20 => (0xFF, 0xB4, 0x5E, 0x24),
        _ => (0xFF, 0x9E, 0x44, 0x38),
    };
}