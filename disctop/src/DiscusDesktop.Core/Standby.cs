namespace DiscusDesktop.Core;

/// <summary>When the player goes full screen by itself.</summary>
public static class Standby
{
    /// <param name="minutes">The person's choice; 0 is never.</param>
    /// <param name="busy">The person is in another window, a page, a menu or a dialog.</param>
    public static bool ShouldStart(int minutes, TimeSpan idle, bool playing, bool busy) =>
        minutes > 0 && playing && !busy && idle >= TimeSpan.FromMinutes(minutes);
}
