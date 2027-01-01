using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace DiscusDesktop.Core;

/// <summary>Reads a Discogs collection export, or Disctop's own CSV export, into owned discs. Columns are found by their
/// names, so their order and any others do not matter.</summary>
public static partial class DiscogsImport
{
    public sealed record Row(OwnedDisc Disc, DiscDetail Details);

    /// <param name="Others">Rows that are not a record, CD or tape, or have no title.</param>
    public sealed record Result(IReadOnlyList<Row> Rows, int Others);

    /// <summary>Throws <see cref="FormatException"/> when there is no Artist, Title and Format column.</summary>
    public static Result Read(string csv)
    {
        var table = Parse(csv.TrimStart('\uFEFF'));
        var head = table.Count > 0 ? table[0].Select(h => h.Trim()).ToList() : [];
        int At(params string[] names) => head.FindIndex(h => names.Contains(h, StringComparer.OrdinalIgnoreCase));
        int artist = At("Artist"), title = At("Title"), format = At("Format");
        if (artist < 0 || title < 0 || format < 0)
            throw new FormatException("This file has no Artist, Title and Format columns.");
        int year = At("Released", "Year"), catalog = At("Catalog#"), label = At("Label"), release = At("release_id"),
            condition = At("Collection Media Condition", "Condition"), note = At("Collection Notes", "Notes"), kind = At("Kind");

        var rows = new List<Row>();
        var seen = new HashSet<(string, string)>();
        var others = 0;
        foreach (var cells in table.Skip(1))
        {
            string? Cell(int i) => i >= 0 && i < cells.Count && cells[i].Trim() is { Length: > 0 } s ? s : null;
            var album = Cell(title);
            var word = WordOf(Cell(format) ?? "");
            if (album is null || word is null || Cell(kind) is { } k && k != "Music")
            {
                others++;
                continue;
            }
            var by = Suffix().Replace(Cell(artist) ?? "", "").Trim();
            if (!seen.Add((word, OwnedDisc.KeyOf(by, album))))
                continue; // a second pressing of the same album is the same disc here
            var made = Cell(year) is { Length: >= 4 } y && int.TryParse(y[..4], NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n > 0
                ? n : (int?)null;
            rows.Add(new Row(
                new OwnedDisc(word, by, album, made, ReleaseId: null),
                new DiscDetail(word, by, album, Label: Cell(label), Catalog: Cell(catalog), Condition: Cell(condition), Note: Cell(note))));
        }
        return new Result(rows, others);
    }

    private static string? WordOf(string format)
    {
        if (format.Contains("DVD", StringComparison.OrdinalIgnoreCase) || format.Contains("Blu-ray", StringComparison.OrdinalIgnoreCase))
            return null;
        if (CdFormat().IsMatch(format))
            return "cd";
        if (TapeFormat().IsMatch(format))
            return "tape";
        return RecordFormat().IsMatch(format) ? "record" : null;
    }

    [GeneratedRegex(@"\bCDr?\b", RegexOptions.IgnoreCase)]
    private static partial Regex CdFormat();

    [GeneratedRegex(@"\b(Cass(ette)?|Tape)\b", RegexOptions.IgnoreCase)]
    private static partial Regex TapeFormat();

    [GeneratedRegex("LP\\b|\\bVinyl\\b|\\b(7|10|12)\"|\\bShellac\\b", RegexOptions.IgnoreCase)]
    private static partial Regex RecordFormat();

    /// <summary>Discogs tells artists of one name apart with " (2)", and marks a name as printed with "*".</summary>
    [GeneratedRegex(@"(\s\(\d+\))|\*")]
    private static partial Regex Suffix();

    /// <summary>RFC 4180: quoted cells may hold commas, quotes and line breaks.</summary>
    private static List<List<string>> Parse(string text)
    {
        var table = new List<List<string>>();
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
            else if (c == '"' && cell.Length == 0)
                quoted = true;
            else if (c == ',')
            {
                row.Add(cell.ToString());
                cell.Clear();
            }
            else if (c == '\n')
            {
                row.Add(cell.ToString());
                cell.Clear();
                table.Add(row);
                row = [];
            }
            else if (c != '\r')
                cell.Append(c);
        }
        if (cell.Length > 0 || row.Count > 0)
        {
            row.Add(cell.ToString());
            table.Add(row);
        }
        return table;
    }
}