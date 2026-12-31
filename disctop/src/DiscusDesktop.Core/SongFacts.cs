namespace DiscusDesktop.Core;

/// <summary>What full screen says about the song, leaving out whatever isn't known.</summary>
public static class SongFacts
{
    /// <summary>"Album · 2019 · Rock".</summary>
    public static string Album(Track t) => Join(t.Album, t.Year > 0 ? t.Year.ToString() : null, t.Genre);

    /// <summary>"FLAC 16/44.1 · Server · ★★★★☆".</summary>
    public static string Quality(Track t, string? badge) => Join(badge, t.SourceLabel, t.Starred ? "Starred" : null,
        t.Rating is >= 1 and <= 5 ? new string('★', t.Rating) + new string('☆', 5 - t.Rating) : null);

    /// <summary>"12 of 568"; empty for a queue of one.</summary>
    public static string Place(int index, int count) => index < 0 || count < 2 ? "" : $"{index + 1} of {count}";

    /// <summary>The time played, and the time left with a minus sign; nothing is left of a song whose length isn't known.</summary>
    public static (string Played, string Left) Times(TimeSpan position, TimeSpan duration)
    {
        if (position < TimeSpan.Zero)
            position = TimeSpan.Zero;
        if (duration <= TimeSpan.Zero)
            return (Clock(position), "");
        if (position > duration)
            position = duration;
        // both from whole seconds, so that they change together
        var played = TimeSpan.FromSeconds(Math.Floor(position.TotalSeconds));
        return (Clock(played), "\u2212" + Clock(TimeSpan.FromSeconds(Math.Floor(duration.TotalSeconds)) - played));
    }

    private static string Clock(TimeSpan t) => t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";

    private static string Join(params string?[] parts) => string.Join(" · ", parts.Where(p => !string.IsNullOrWhiteSpace(p)));
}
