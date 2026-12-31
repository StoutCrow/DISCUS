using System.Globalization;
using System.Text;

namespace DiscusDesktop.Core;

/// <summary>Exports owned music discs and shelf titles to RFC-4180 CSV with Discogs-compatible columns.</summary>
public static class ShelfExport
{
    public const string CsvHeader = "Catalog#,Artist,Title,Format,Year,Rating,Location,Condition,Notes,Kind";

    /// <summary>Exports <paramref name="discs"/> and <paramref name="titles"/> to RFC-4180 CSV.</summary>
    public static string ToCsv(
        IEnumerable<OwnedDisc> discs,
        IEnumerable<OwnedTitle> titles,
        DiscDetails? details = null,
        TitleBook? book = null) =>
        ToCsv(discs, titles, details?.Lookup(), book);

    /// <summary>Exports <paramref name="discs"/> and <paramref name="titles"/> to RFC-4180 CSV using an optional detail lookup.</summary>
    public static string ToCsv(
        IEnumerable<OwnedDisc> discs,
        IEnumerable<OwnedTitle> titles,
        Func<string, string?, string, DiscDetail?>? detailLookup,
        TitleBook? book = null)
    {
        var sb = new StringBuilder();
        sb.Append(CsvHeader).Append("\r\n");

        foreach (var disc in discs)
        {
            var detail = detailLookup?.Invoke(disc.Format, disc.Artist, disc.Album);
            AppendRow(sb,
                catalog: detail?.Catalog ?? "",
                artist: disc.Artist,
                title: disc.Album,
                format: FormatDisc(disc.Format),
                year: disc.Year?.ToString(CultureInfo.InvariantCulture) ?? "",
                rating: "",
                location: detail?.Place ?? "",
                condition: detail?.Condition ?? "",
                notes: detail?.Note ?? "",
                kind: "Music");
        }

        foreach (var item in titles)
        {
            var rating = book is not null && ShelfKind.HasRating(item.Kind) && book.Of(item).Rating is > 0 and var r
                ? (r / 2.0).ToString("0.#", CultureInfo.InvariantCulture)
                : "";
            AppendRow(sb,
                catalog: item.Barcode ?? "",
                artist: item.By ?? "",
                title: item.Title,
                format: item.FormatName,
                year: item.Year?.ToString(CultureInfo.InvariantCulture) ?? "",
                rating: rating,
                location: item.Place ?? "",
                condition: item.Condition ?? "",
                notes: item.Note ?? "",
                kind: item.KindName);
        }

        return sb.ToString();
    }

    /// <summary>Quotes a single CSV cell according to RFC-4180.</summary>
    public static string CsvCell(string? value)
    {
        if (string.IsNullOrEmpty(value))
            return "";
        if (value.IndexOfAny([',', '"', '\r', '\n']) < 0)
            return value;
        return $"\"{value.Replace("\"", "\"\"")}\"";
    }

    private static void AppendRow(
        StringBuilder sb,
        string catalog,
        string artist,
        string title,
        string format,
        string year,
        string rating,
        string location,
        string condition,
        string notes,
        string kind)
    {
        sb.Append(CsvCell(catalog)).Append(',')
          .Append(CsvCell(artist)).Append(',')
          .Append(CsvCell(title)).Append(',')
          .Append(CsvCell(format)).Append(',')
          .Append(CsvCell(year)).Append(',')
          .Append(CsvCell(rating)).Append(',')
          .Append(CsvCell(location)).Append(',')
          .Append(CsvCell(condition)).Append(',')
          .Append(CsvCell(notes)).Append(',')
          .Append(CsvCell(kind)).Append("\r\n");
    }

    private static string FormatDisc(string format) => format switch
    {
        "record" => "Vinyl",
        "cd" => "CD",
        "tape" => "Cassette",
        _ => format,
    };
}
