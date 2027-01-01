namespace DiscusDesktop.Core;

public enum ShelfSort { Name, Year, Genre, Rating, Played, Series, Place, Color } // rating and play time are for shelves other than music only

/// <summary>The formats of one album the user really owns.</summary>
[Flags]
public enum OwnedFormats { None = 0, Record = 1, Cd = 2, Tape = 4 }

/// <summary>One plank of the disc collection; <see cref="Heading"/> is set on the first plank of a decade or genre.</summary>
public sealed record Shelf(string? Heading, IReadOnlyList<LibraryGroup> Albums);

public static class DiscShelves
{
    /// <summary>Where a cover without colour stands, and one not there at all: after the rainbow.</summary>
    public const double Grey = 400, NoCover = 500;

    /// <summary>The place of a colour in the rainbow, 0 (red) to 360; <see cref="Grey"/> when it has hardly any.</summary>
    public static double Hue(byte r, byte g, byte b)
    {
        int max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
        double d = max - min;
        if (d < 30)
            return Grey;
        var h = max == r ? (g - b) / d : max == g ? (b - r) / d + 2 : (r - g) / d + 4;
        h = (h * 60 + 360) % 360;
        return h > 345 ? h - 360 : h; // the reds stay together at the front
    }

    /// <summary>Puts albums in order and cuts them into planks. By year or genre, each decade or genre starts a new plank;
    /// albums without one come last.</summary>
    public static List<Shelf> Arrange(IEnumerable<LibraryGroup> albums, ShelfSort sort, int perShelf, Func<LibraryGroup, string?>? place = null,
        Func<LibraryGroup, double>? hue = null)
    {
        var named = albums.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(a => a.Artist, StringComparer.CurrentCultureIgnoreCase);
        IEnumerable<(string? Heading, IEnumerable<LibraryGroup> Albums)> sections = sort switch
        {
            ShelfSort.Year => named.GroupBy(a => a.Year > 0 ? a.Year / 10 * 10 : int.MaxValue).OrderBy(g => g.Key)
                .Select(g => ((string?)(g.Key == int.MaxValue ? "Year unknown" : $"{g.Key}s"),
                    (IEnumerable<LibraryGroup>)g.OrderBy(a => a.Year))), // stable: names stay in order within a year
            ShelfSort.Genre => named.GroupBy(a => UnifiedLibrary.Normalize(a.Genre))
                .Select(g => (Key: g.Key, Name: g.Key.Length == 0 ? "No genre" : g.First().Genre!.Trim(), Albums: g))
                .OrderBy(g => g.Key.Length == 0).ThenBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase)
                .Select(g => ((string?)g.Name, (IEnumerable<LibraryGroup>)g.Albums)),
            ShelfSort.Place => named.GroupBy(a => place?.Invoke(a)?.Trim() ?? "", StringComparer.CurrentCultureIgnoreCase)
                .OrderBy(g => g.Key.Length == 0).ThenBy(g => int.TryParse(g.Key, out var n) ? n : int.MaxValue).ThenBy(g => g.Key, StringComparer.CurrentCultureIgnoreCase)
                .Select(g => ((string?)(g.Key.Length == 0 ? "Place not given" : $"Kept in {g.Key}"), (IEnumerable<LibraryGroup>)g)),
            ShelfSort.Color => [(null, (IEnumerable<LibraryGroup>)named.OrderBy(a => hue?.Invoke(a) ?? NoCover))],
            _ => [(null, named)],
        };
        return sections.SelectMany(s => s.Albums.Chunk(Math.Max(1, perShelf)).Select((plank, i) => new Shelf(i == 0 ? s.Heading : null, plank)))
            .ToList();
    }
}
