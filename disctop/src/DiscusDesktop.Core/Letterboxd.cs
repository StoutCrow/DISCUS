using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace DiscusDesktop.Core;

/// <summary>A film from a Letterboxd export. <paramref name="Rating"/> is 0 when not rated.</summary>
public sealed record Film(string Title, string Year, double Rating);

/// <summary>Reads the account export Letterboxd offers (a ZIP of CSV files) and finds soundtrack albums for its films.
/// Nothing is sent anywhere.</summary>
public static partial class Letterboxd
{
    private const long MaxCsv = 20 * 1024 * 1024;

    /// <summary>Watched and rated films from the export ZIP, or from one of its CSV files. Throws
    /// <see cref="InvalidDataException"/> with words for the person when it is something else.</summary>
    public static IReadOnlyList<Film> Read(string path)
    {
        var files = new List<string>();
        if (path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            using var zip = ZipFile.OpenRead(path);
            // the ones at the top: deleted/ and orphaned/ hold files of the same names
            foreach (var name in new[] { "watched.csv", "ratings.csv" })
                if (zip.GetEntry(name) is { } entry)
                    files.Add(entry.Length <= MaxCsv ? ReadText(entry.Open()) : throw new InvalidDataException($"{name} is too large."));
            if (files.Count == 0)
                throw new InvalidDataException("That ZIP has no watched.csv or ratings.csv. Choose the file Letterboxd's export gave you.");
        }
        else
        {
            if (new FileInfo(path).Length > MaxCsv)
                throw new InvalidDataException("That file is too large.");
            files.Add(ReadText(File.OpenRead(path)));
        }
        var films = new Dictionary<(string, string), Film>();
        foreach (var text in files)
            foreach (var film in Films(text))
            {
                var key = (film.Title.ToLowerInvariant(), film.Year);
                if (!films.TryGetValue(key, out var had) || film.Rating > had.Rating)
                    films[key] = film;
            }
        return films.Values.ToList();
    }

    private static string ReadText(Stream stream)
    {
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }

    private static IEnumerable<Film> Films(string csv)
    {
        var rows = Csv(csv);
        var head = rows.FirstOrDefault() ?? [];
        int At(string column) => head.FindIndex(h => h.Trim().Equals(column, StringComparison.OrdinalIgnoreCase));
        var (name, year, rating) = (At("Name"), At("Year"), At("Rating"));
        if (name < 0)
            throw new InvalidDataException("That file has no Name column, so it is not a Letterboxd export.");
        foreach (var row in rows.Skip(1))
        {
            string Cell(int i) => i >= 0 && i < row.Count ? row[i].Trim() : "";
            if (Cell(name) is { Length: > 0 } title)
                yield return new Film(title, Cell(year),
                    double.TryParse(Cell(rating), NumberStyles.Float, CultureInfo.InvariantCulture, out var r) ? r : 0);
        }
    }

    /// <summary>Comma-separated values with quoted cells, doubled quotes and line breaks inside them.</summary>
    private static List<List<string>> Csv(string text)
    {
        var rows = new List<List<string>>();
        var row = new List<string>();
        var cell = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quoted)
            {
                if (c != '"')
                    cell.Append(c);
                else if (i + 1 < text.Length && text[i + 1] == '"')
                    cell.Append(text[++i]);
                else
                    quoted = false;
            }
            else if (c == '"')
                quoted = true;
            else if (c is ',' or '\n')
            {
                row.Add(cell.ToString().TrimEnd('\r'));
                cell.Clear();
                if (c == '\n')
                {
                    rows.Add(row);
                    row = [];
                }
            }
            else
                cell.Append(c);
        }
        if (cell.Length > 0 || row.Count > 0)
        {
            row.Add(cell.ToString().TrimEnd('\r'));
            rows.Add(row);
        }
        return rows;
    }

    /// <summary>The film title an album is the soundtrack of, as <see cref="Key"/> gives it, or null when the album's name
    /// does not say it is a soundtrack. An album merely named like a film ("Heroes") does not count.</summary>
    public static string? SoundtrackOf(string album)
    {
        if (!Marker().IsMatch(album))
            return null;
        // "(Original Motion Picture Soundtrack)", ": Music from the Netflix Film", " - Original Score"
        var name = Wording().Replace(album, " ");
        var key = Key(name);
        return key.Length > 0 ? key : null;
    }

    /// <summary>A soundtrack by many artists shows up here as the server's album and again as this PC's copies of it:
    /// each song is kept once, the server's where there is one.</summary>
    public static IReadOnlyList<Track> EachOnce(IEnumerable<Track> tracks) =>
        tracks.OrderBy(t => t.Source != TrackSource.Server).DistinctBy(UnifiedLibrary.DedupeKey).ToList();

    /// <summary>Letters and digits of a title, without accents or case, "&amp;" read as "and".</summary>
    public static string Key(string title) => string.Concat(title.Replace("&", "and").Normalize(NormalizationForm.FormD)
        .Where(char.IsLetterOrDigit)).ToLowerInvariant();

    [GeneratedRegex(@"\b(soundtrack|motion picture|original score|film score|movie score|music from|ost)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Marker();

    [GeneratedRegex(@"^\s*(music|songs)\s+(from|of|inspired by)\s+(and inspired by )?(the )?((original|netflix|amazon)\s+)?((motion picture|movie|film|series)\s+)?" +
        @"|\s*[\(\[][^\)\]]*\b(soundtrack|motion picture|score|music|ost|edition|version|deluxe|expanded|remaster(ed)?)\b[^\)\]]*[\)\]]" +
        @"|(\s*[:\-\u2013\u2014])?\s*\b((the )?(original|official)\s+)?((the )?(music|songs)\s+(from|of|inspired by)|(motion picture|movie|film)\s+(soundtrack|score)|soundtrack|score|ost)\b.*$",
        RegexOptions.IgnoreCase)]
    private static partial Regex Wording();
}
