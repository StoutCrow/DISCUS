using DiscusDesktop.Core;
using DiscusDesktop.Core.Metadata;
using Xunit;

namespace DiscusDesktop.Tests;

public sealed class AcoustIdAndExportTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("acoustid-export-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void ParsesAcoustIdLookupResponseWithBestScore()
    {
        const string json = """
        {
          "status": "ok",
          "results": [
            {
              "id": "res-low",
              "score": 0.72,
              "recordings": [
                {
                  "id": "mbid-low",
                  "title": "Wrong Song",
                  "artists": [{ "name": "Other Artist" }],
                  "releasegroups": [{ "id": "rg-low", "title": "Other Album", "type": "Album" }]
                }
              ]
            },
            {
              "id": "res-high",
              "score": 0.96,
              "recordings": [
                {
                  "id": "mbid-1234",
                  "title": "Teardrop",
                  "artists": [
                    { "name": "Massive Attack", "joinphrase": " feat. " },
                    { "name": "Elizabeth Fraser" }
                  ],
                  "releasegroups": [
                    { "id": "rg-single", "title": "Teardrop", "type": "Single", "first-release-date": "1998-04-27" },
                    { "id": "rg-album", "title": "Mezzanine", "type": "Album", "first-release-date": "1998-04-20" }
                  ]
                }
              ]
            }
          ]
        }
        """;

        var match = AcoustIdClient.ParseLookupResponse(json);
        Assert.NotNull(match);
        Assert.Equal("Teardrop", match.Title);
        Assert.Equal("Massive Attack feat. Elizabeth Fraser", match.Artist);
        Assert.Equal("Mezzanine", match.Album);
        Assert.Equal(1998, match.Year);
        Assert.Equal("mbid-1234", match.RecordingId);
        Assert.Equal(0.96, match.Score, 2);
    }

    [Fact]
    public void ParsesAcoustIdErrorAndEmptyResponses()
    {
        var err = AcoustIdClient.ParseLookupResult("""{"status":"error","error":{"message":"invalid API key"}}""");
        Assert.Null(err.Match);
        Assert.Equal("invalid API key", err.Error);

        var empty = AcoustIdClient.ParseLookupResult("""{"status":"ok","results":[]}""");
        Assert.Null(empty.Match);
        Assert.Null(empty.Error);
    }

    [Fact]
    public void ShelfExportQuotesRfc4180CommasQuotesAndNewlines()
    {
        Assert.Equal("plain", ShelfExport.CsvCell("plain"));
        Assert.Equal("\"a, b\"", ShelfExport.CsvCell("a, b"));
        Assert.Equal("\"say \"\"hi\"\"\"", ShelfExport.CsvCell("say \"hi\""));
        Assert.Equal("\"line1\nline2\"", ShelfExport.CsvCell("line1\nline2"));
        Assert.Equal("\"line1\r\nline2\"", ShelfExport.CsvCell("line1\r\nline2"));

        var disc = new OwnedDisc("record", "Crosby, Stills & Nash", "Déjà Vu", Year: 1970);
        var details = new DiscDetails(_dir);
        details.Set(disc, disc, new DiscDetail(
            "record",
            disc.Artist,
            disc.Album,
            Catalog: "SD 7200",
            Condition: "VG+",
            Place: "Shelf A, Row 2",
            Note: "First \"press\"\nGatefold"));

        var title = new OwnedTitle(
            OwnedTitle.Movie,
            "bluray",
            "Blade Runner, Final Cut",
            Year: 1982,
            Barcode: "012345678905",
            By: "Ridley Scott",
            Condition: "Mint",
            Place: "Cabinet 1",
            Note: "2-disc set");

        var csv = ShelfExport.ToCsv([disc], [title], details);
        var lines = csv.Split("\r\n");

        Assert.Equal(ShelfExport.CsvHeader, lines[0]);
        Assert.Equal(
            "SD 7200,\"Crosby, Stills & Nash\",Déjà Vu,Vinyl,1970,,\"Shelf A, Row 2\",VG+,\"First \"\"press\"\"\nGatefold\",Music",
            lines[1]);
        Assert.Equal(
            "012345678905,Ridley Scott,\"Blade Runner, Final Cut\",Blu-ray,1982,,Cabinet 1,Mint,2-disc set,Movie",
            lines[2]);
    }
}
