using System.Net;
using DiscusDesktop.Core;
using Xunit;

namespace DiscusDesktop.Tests;

public sealed class ExternalGamesTests : IDisposable
{
    private const string ApiKey = "openxbl-secret-test-key-12345";
    private readonly string _dir = Directory.CreateTempSubdirectory("external-games-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private sealed class MockXboxHandler(HttpStatusCode code, string body) : HttpMessageHandler
    {
        public List<(string Address, string? Auth)> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var auth = request.Headers.TryGetValues("X-Authorization", out var values) ? values.SingleOrDefault() : null;
            Requests.Add((request.RequestUri!.ToString(), auth));
            return Task.FromResult(new HttpResponseMessage(code) { Content = new StringContent(body) });
        }
    }

    [Fact]
    public void EpicScanParsesItemManifestsAndSkipsNonApplications()
    {
        var manifests = Path.Combine(_dir, "Manifests");
        Directory.CreateDirectory(manifests);

        File.WriteAllText(Path.Combine(manifests, "alan.item"), """
            {
              "DisplayName": "Alan Wake 2",
              "AppName": "AlanWake2",
              "CatalogNamespace": "ns1",
              "CatalogItemId": "item1",
              "InstallLocation": "C:\\Games\\AlanWake2",
              "bIsApplication": true
            }
            """);
        File.WriteAllText(Path.Combine(manifests, "hades.item"), """
            {
              "DisplayName": "Hades",
              "AppName": "HadesApp",
              "bIsApplication": true,
              "MinutesPlayed": 145
            }
            """);
        File.WriteAllText(Path.Combine(manifests, "dlc.item"), """
            {
              "DisplayName": "Some DLC",
              "AppName": "SomeDlc",
              "bIsApplication": false
            }
            """);
        File.WriteAllText(Path.Combine(manifests, "broken.item"), "{ not valid json");

        var games = EpicGames.Scan(manifests);
        Assert.Equal(2, games.Count);
        Assert.Equal("Alan Wake 2", games[0].Title);
        Assert.Equal("AlanWake2", games[0].AppName);
        Assert.Equal("ns1", games[0].CatalogNamespace);
        Assert.Equal("item1", games[0].CatalogItemId);
        Assert.Equal(@"C:\Games\AlanWake2", games[0].InstallLocation);
        Assert.Null(games[0].Minutes);

        Assert.Equal("Hades", games[1].Title);
        Assert.Equal(145, games[1].Minutes);
    }

    [Fact]
    public void EpicScanReturnsEmptyWhenDirectoryMissing()
    {
        Assert.Empty(EpicGames.Scan(Path.Combine(_dir, "does-not-exist")));
    }

    [Fact]
    public void EpicSyncMergesWithoutDuplicatingExistingPcGames()
    {
        var settingsDir = Path.Combine(_dir, "settings");
        Directory.CreateDirectory(settingsDir);
        var titles = new OwnedTitles(settingsDir);
        var notes = new TitleNotes(settingsDir);

        titles.Add(new OwnedTitle(OwnedTitle.Game, "PC", "Hades", Year: 2020));

        var scanned = new[]
        {
            new EpicGame("HadesApp", "Hades", Minutes: 90),
            new EpicGame("ControlApp", "Control"),
        };

        var first = EpicGames.Sync(scanned, titles, notes);
        Assert.Equal((1, 2), first);

        var second = EpicGames.Sync(scanned, titles, notes);
        Assert.Equal((0, 2), second);

        var all = titles.All();
        Assert.Equal(2, all.Count);
        Assert.Contains(all, t => t.Title == "Control" && t.Format == "PC" && t.Kind == OwnedTitle.Game);

        var book = new TitleBook(all, [], notes);
        Assert.Equal(90, book.Of(all.First(t => t.Title == "Hades")).Minutes);
    }

    [Fact]
    public async Task XboxClientParsesTitleHistoryDevicesAndMinutes()
    {
        const string json = """
            {
              "titles": [
                {
                  "titleId": "1794566092",
                  "modernTitleId": "1794566092",
                  "name": "Halo Infinite",
                  "devices": ["XboxSeries", "XboxOne", "PC"],
                  "titleHistory": { "lastTimePlayed": "2025-02-10T18:30:00Z" },
                  "stats": { "MinutesPlayed": 420 }
                },
                {
                  "titleId": "2001",
                  "name": "Forza Horizon 4",
                  "devices": ["XboxOne"],
                  "stats": [ { "name": "MinutesPlayed", "value": "185" } ]
                },
                {
                  "titleId": "2002",
                  "name": "Gears of War",
                  "devices": ["Xbox360"]
                },
                {
                  "titleId": "2003",
                  "name": "Age of Empires IV",
                  "devices": ["PC"],
                  "minutesPlayed": 60
                }
              ]
            }
            """;

        var handler = new MockXboxHandler(HttpStatusCode.OK, json);
        var client = new XboxClient(new HttpClient(handler), ApiKey);
        var games = await client.TitleHistoryAsync();

        var req = Assert.Single(handler.Requests);
        Assert.Equal("https://xbl.io/api/v2/player/titleHistory", req.Address);
        Assert.Equal(ApiKey, req.Auth);

        Assert.Equal(4, games.Count);
        Assert.Equal("Age of Empires IV", games[0].Title);
        Assert.Equal("PC", games[0].Device);
        Assert.Equal(60, games[0].Minutes);

        Assert.Equal("Forza Horizon 4", games[1].Title);
        Assert.Equal("Xbox One", games[1].Device);
        Assert.Equal(185, games[1].Minutes);

        Assert.Equal("Gears of War", games[2].Title);
        Assert.Equal("Xbox 360", games[2].Device);
        Assert.Null(games[2].Minutes);

        Assert.Equal("Halo Infinite", games[3].Title);
        Assert.Equal("Xbox Series X", games[3].Device);
        Assert.Equal(420, games[3].Minutes);
        Assert.Equal(DateTimeOffset.Parse("2025-02-10T18:30:00Z"), games[3].LastTimePlayed);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, "did not accept the API key")]
    [InlineData(HttpStatusCode.Forbidden, "did not accept the API key")]
    [InlineData(HttpStatusCode.TooManyRequests, "too many requests")]
    [InlineData(HttpStatusCode.BadGateway, "could not answer")]
    public async Task XboxClientErrorsNeverLeakApiKey(HttpStatusCode code, string expectedText)
    {
        var handler = new MockXboxHandler(code, "{}");
        var client = new XboxClient(new HttpClient(handler), ApiKey);
        var ex = await Assert.ThrowsAsync<XboxException>(() => client.TitleHistoryAsync());
        Assert.Contains(expectedText, ex.Message);
        Assert.DoesNotContain(ApiKey, ex.ToString());
    }

    [Fact]
    public void XboxSyncSavesOwnedTitlesAndTitleNoteTime()
    {
        var settingsDir = Path.Combine(_dir, "xbox-settings");
        Directory.CreateDirectory(settingsDir);
        var titles = new OwnedTitles(settingsDir);
        var notes = new TitleNotes(settingsDir);

        var games = new[]
        {
            new XboxGame("1", "1", "Halo Infinite", "Xbox Series X", Minutes: 420),
            new XboxGame("2", null, "Gears of War", "Xbox 360", Minutes: null),
        };

        var first = XboxSync.Sync(games, titles, notes);
        Assert.Equal((2, 1, 2), first);

        // Re-syncing identical data should not duplicate titles or rewrite unchanged play times.
        var second = XboxSync.Sync(games, titles, notes);
        Assert.Equal((0, 0, 2), second);

        var all = titles.All();
        Assert.Equal(2, all.Count);
        var halo = Assert.Single(all, t => t.Title == "Halo Infinite");
        Assert.Equal("Xbox Series X", halo.Format);

        var book = new TitleBook(all, [], notes);
        var work = book.Of(halo);
        Assert.Equal(420, work.Minutes);
        var source = Assert.Single(work.Times);
        Assert.Equal("Xbox", source.Name);
        Assert.Equal(420, source.Minutes);

        var shelf = CollectionStats.Shelf(all, [], book);
        var top = Assert.Single(CollectionStats.MostPlayed(shelf));
        Assert.Equal("Halo Infinite", top.Name);
    }
}
