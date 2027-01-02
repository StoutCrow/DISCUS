using System.IO.Compression;
using System.Net;
using DiscusDesktop.Core;

namespace DiscusDesktop.Tests;

public sealed class MediaTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("discus-media").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string Zip(string name, params (string Path, string Text)[] files)
    {
        var path = Path.Combine(_dir, name);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (inner, text) in files)
        {
            using var writer = new StreamWriter(zip.CreateEntry(inner).Open());
            writer.Write(text);
        }
        return path;
    }

    [Fact]
    public void Comic_pages_are_in_reading_order()
    {
        using var zip = ZipFile.OpenRead(Zip("c.cbz", ("p10.jpg", "x"), ("p2.jpg", "x"), ("notes.txt", "x")));
        Assert.Equal(["p2.jpg", "p10.jpg"], BookFile.ComicPages(zip));
    }

    [Fact]
    public void An_epub_gives_its_chapters_in_spine_order_and_cannot_point_outside()
    {
        const string container = "<container><rootfiles><rootfile full-path='O/p.opf'/></rootfiles></container>";
        var epub = Zip("b.epub", ("META-INF/container.xml", container),
            ("O/p.opf", "<package><manifest><item id='a' href='a.xhtml'/><item id='b' href='b.xhtml'/></manifest><spine><itemref idref='b'/><itemref idref='a'/></spine></package>"),
            ("O/a.xhtml", "a"), ("O/b.xhtml", "b"));
        Assert.Equal(["O/b.xhtml", "O/a.xhtml"], BookFile.Unpack(epub, Path.Combine(_dir, "out")));

        var up = string.Concat(Enumerable.Repeat("../", 2));
        var bad = Zip("bad.epub", ("META-INF/container.xml", container),
            ("O/p.opf", $"<package><manifest><item id='a' href='{up}b.epub'/></manifest><spine><itemref idref='a'/></spine></package>"));
        Assert.Throws<InvalidDataException>(() => BookFile.Unpack(bad, Path.Combine(_dir, "out2")));
    }

    [Fact]
    public async Task A_cast_file_goes_only_to_the_right_name_and_in_the_ranges_asked_for()
    {
        var file = Path.Combine(_dir, "v.mp4");
        File.WriteAllText(file, "0123456789");
        using var server = new CastServer(file, IPAddress.Loopback, IPAddress.Loopback);
        using var http = new HttpClient();
        Assert.Equal("0123456789", await http.GetStringAsync(server.Address));
        using var ask = new HttpRequestMessage(HttpMethod.Get, server.Address);
        ask.Headers.Range = new(2, 4);
        using var part = await http.SendAsync(ask);
        Assert.Equal(HttpStatusCode.PartialContent, part.StatusCode);
        Assert.Equal("234", await part.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync(new Uri(server.Address, "/other.mp4"))).StatusCode);

        using var wrong = new CastServer(file, IPAddress.Parse("192.0.2.1"), IPAddress.Loopback);
        await Assert.ThrowsAsync<HttpRequestException>(() => http.GetStringAsync(wrong.Address));
    }

    [Fact]
    public void A_device_can_only_name_itself()
    {
        var from = IPAddress.Parse("192.168.1.9");
        Assert.NotNull(Dlna.Location("HTTP/1.1 200 OK\r\nLOCATION: http://192.168.1.9:80/d.xml\r\n", from));
        Assert.Null(Dlna.Location("HTTP/1.1 200 OK\r\nLOCATION: http://192.168.1.1/admin\r\n", from));
        var at = new Uri("http://192.168.1.9:80/d.xml");
        const string xml = "<root><device><friendlyName>TV</friendlyName><service><serviceType>urn:schemas-upnp-org:service:AVTransport:1</serviceType><controlURL>CONTROL</controlURL></service></device></root>";
        Assert.Equal("http://192.168.1.9/c", Dlna.Describe(xml.Replace("CONTROL", "/c"), at)!.Control.ToString());
        Assert.Null(Dlna.Describe(xml.Replace("CONTROL", "http://example.com/c"), at));
    }

    private sealed class Fake(Func<HttpRequestMessage, string, HttpResponseMessage> answer) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            answer(request, request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct));
    }

    [Fact]
    public async Task Immich_is_asked_with_the_key_and_its_answer_is_read()
    {
        const string id = "3fa85f64-5717-4562-b3fc-2c963f66afa6";
        var asked = "";
        using var immich = new ImmichClient(ImmichClient.Address("nas:2283/photos")!, "k", new Fake((request, body) =>
        {
            Assert.Equal("k", request.Headers.GetValues("x-api-key").Single());
            asked = $"{request.RequestUri} {body}";
            return new(HttpStatusCode.OK)
            {
                Content = new StringContent($"{{\"assets\":{{\"items\":[{{\"id\":\"{id}\",\"type\":\"VIDEO\",\"originalFileName\":\"a.mp4\",\"fileCreatedAt\":\"2026-05-01T20:00:00Z\"}}],\"nextCursor\":\"c2\"}}}}"),
            };
        }));
        var (items, next) = await immich.Search(null, id);
        Assert.True(next == "c2" && items.Single() is { Video: true, Name: "a.mp4", Taken.Year: 2026 });
        Assert.StartsWith("http://nas:2283/api/search/metadata ", asked);
        Assert.Contains($"\"filter\":{{\"albumIds\":{{\"any\":[\"{id}\"]}}}}", asked);
        await Assert.ThrowsAsync<InvalidDataException>(() => immich.Picture("../users", false));
        Assert.Null(ImmichClient.Address("file:///c:/x"));
    }

    [Fact]
    public void Links_are_kept_and_a_concert_runs_into_the_night()
    {
        var song = MediaLinks.SongKey(" Song ", "Band");
        var links = new MediaLinks(_dir);
        var link = new MediaLink("immich:1", false, "a", MediaLink.Song, song, "Song");
        links.Add(link);
        links.Add(link);
        Assert.Single(new MediaLinks(_dir).For(MediaLink.Song, MediaLinks.SongKey("song", "band")));
        links.Remove(link);
        Assert.Empty(new MediaLinks(_dir).All);

        var (from, to) = MediaLinks.Days("2026-05-01", null)!.Value;
        Assert.Equal(TimeSpan.FromHours(30), to.DateTime - from.DateTime);
        Assert.Null(MediaLinks.Days("sometime", null));
    }

    [Fact]
    public void Only_real_presets_are_installed()
    {
        var good = Path.Combine(_dir, "a.json");
        File.WriteAllText(good, "{\"baseVals\":{}}");
        var other = Path.Combine(_dir, "b.js");
        File.WriteAllText(other, "alert(1)");
        var settings = Path.Combine(_dir, "settings");
        Assert.Equal(1, MilkDropPresets.Install([good, other], settings));
        Assert.Single(MilkDropPresets.Installed(settings));
    }
}
