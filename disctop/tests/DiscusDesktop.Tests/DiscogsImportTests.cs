using DiscusDesktop.Core;

namespace DiscusDesktop.Tests;

public class DiscogsImportTests
{
    private const string Discogs = "Catalog#,Artist,Title,Label,Format,Rating,Released,release_id,CollectionFolder,Date Added,Collection Media Condition,Collection Notes\r\n"
        + "ABC-1,Nirvana (2),\"Salt, \"\"Rooms\"\"\",Small,\"LP, Album, RE\",,1994-03-01,1,Uncategorized,2026-01-01,Near Mint (NM or M-),\"two\nlines\"\r\n"
        + "ABC-2,Mara Quill*,Blue Door,Small,\"CD, Album\",,0,2,,,,\r\n"
        + "ABC-3,Night Ferry,Side by Side,,\"Cass, Album\",,2001,3,,,,\r\n"
        + "ABC-4,Night Ferry,A Film,,DVD,,2001,4,,,,\r\n"
        + "ABC-5,Mara Quill,Blue Door,Other,\"CD, Reissue\",,2003,5,,,,\r\n";

    [Fact]
    public void Reads_a_Discogs_export()
    {
        var result = DiscogsImport.Read(Discogs);

        Assert.Equal(["record", "cd", "tape"], result.Rows.Select(r => r.Disc.Format));
        Assert.Equal(1, result.Others);
        var first = result.Rows[0];
        Assert.Equal(("Nirvana", "Salt, \"Rooms\"", 1994), (first.Disc.Artist, first.Disc.Album, first.Disc.Year!.Value));
        Assert.Equal(("two\nlines", "Near Mint (NM or M-)", "ABC-1"), (first.Details.Note, first.Details.Condition, first.Details.Catalog));
        Assert.Equal("Mara Quill", result.Rows[1].Disc.Artist);
        Assert.Null(result.Rows[1].Disc.Year);
    }

    [Fact]
    public void Reads_what_Disctop_exported()
    {
        var csv = ShelfExport.ToCsv([new OwnedDisc("record", "Ines Vale", "Salt Rooms", 2019), new OwnedDisc("tape", "A", "B")], []);

        var result = DiscogsImport.Read(csv);

        Assert.Equal([("record", "Salt Rooms", (int?)2019), ("tape", "B", null)],
            result.Rows.Select(r => (r.Disc.Format, r.Disc.Album, r.Disc.Year)));
    }

    [Fact]
    public void Says_when_a_file_is_something_else() =>
        Assert.Throws<FormatException>(() => DiscogsImport.Read("a,b\n1,2\n"));
}