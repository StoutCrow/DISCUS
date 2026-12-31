using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using DiscusDesktop.Core;
using DiscusDesktop.Core.Flick;

namespace DiscusDesktop.Tests;

public sealed class ManifestSyncTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("discus-manifest-").FullName;
    private readonly List<string> _keys = [];
    private readonly List<IDisposable> _open = [];

    public void Dispose()
    {
        foreach (var d in _open)
            d.Dispose();
        foreach (var key in _keys)
            FlickStore.DeleteKey(key);
        Directory.Delete(_dir, recursive: true);
    }

    private FlickStore Store(string name = "pc")
    {
        var store = new FlickStore(Path.Combine(_dir, name));
        _keys.Add(store.KeyName);
        return store;
    }

    [Fact]
    public void Bundle_round_trips_mixtapes_diary_events_and_music_videos()
    {
        var bundle = new ManifestBundle(
            Version: 1,
            ExportedAt: 1735000000000,
            Mixtapes:
            [
                new Mixtape
                {
                    Id = "tape-1",
                    Name = "Late Night",
                    Minutes = 60,
                    Look = TapeCover.Songs,
                    ChangedAt = 1000,
                    SideA = [QueueStore.Entry.From(new Track { Id = "tr-1", Title = "Track 1", Artist = "Artist A", Album = "Album A", Duration = TimeSpan.FromSeconds(180), Source = TrackSource.Local, PlaybackUri = @"C:\music\track1.mp3" })],
                },
            ],
            DiaryEvents:
            [
                new DiaryEvent(
                    new DiaryLine(DiaryLine.EventLine, "ev-1", Kind: "concert", Title: "Tour", Artist: "Band", Date: "2026-05-01", ChangedAt: 2000),
                    [new DiarySong("Opener", "Band", Encore: false)],
                    [new DiaryLine(DiaryLine.PictureLine, "ev-1", Picture: "00000000-0000-0000-0000-000000000001.jpg", Role: DiaryLine.Ticket, ChangedAt: 2100)]),
            ],
            MusicVideos:
            [
                new JsonObject { ["id"] = "mv-1", ["title"] = "Live Clip", ["changedAt"] = 3000 },
            ]);

        var json = ManifestSync.Serialize(bundle);
        var restored = ManifestSync.Deserialize(json);

        Assert.NotNull(restored);
        Assert.Equal(bundle.Version, restored.Version);
        Assert.Equal(bundle.ExportedAt, restored.ExportedAt);
        Assert.Single(restored.Mixtapes!);
        Assert.Equal("Late Night", restored.Mixtapes![0].Name);
        Assert.Single(restored.Mixtapes[0].SideA);
        Assert.Single(restored.DiaryEvents!);
        Assert.Equal("ev-1", restored.DiaryEvents![0].Id);
        Assert.Single(restored.DiaryEvents[0].Songs);
        Assert.Single(restored.DiaryEvents[0].Pictures);
        Assert.Single(restored.MusicVideos!);
        Assert.Equal("mv-1", restored.MusicVideos![0]["id"]!.GetValue<string>());
    }

    [Fact]
    public void Merge_deduplicates_by_id_and_keeps_newer_entries()
    {
        var current = new ManifestBundle(
            Mixtapes:
            [
                new Mixtape { Id = "t1", Name = "Old Name", ChangedAt = 100 },
                new Mixtape { Id = "t2", Name = "Current Newer", ChangedAt = 500 },
            ],
            DiaryEvents:
            [
                new DiaryEvent(
                    new DiaryLine(DiaryLine.EventLine, "e1", Title: "Old Show", Date: "2026-01-01", ChangedAt: 100),
                    [new DiarySong("Old Song")],
                    [new DiaryLine(DiaryLine.PictureLine, "e1", Picture: "00000000-0000-0000-0000-000000000001.jpg", Caption: "Old", ChangedAt: 100)]),
            ],
            MusicVideos:
            [
                new JsonObject { ["id"] = "v1", ["title"] = "Old Video", ["changedAt"] = 100 },
            ]);

        var incoming = new ManifestBundle(
            Mixtapes:
            [
                new Mixtape { Id = "t1", Name = "New Name", ChangedAt = 200 },
                new Mixtape { Id = "t2", Name = "Incoming Stale", ChangedAt = 400 },
                new Mixtape { Id = "t3", Name = "Added From Phone", ChangedAt = 300 },
            ],
            DiaryEvents:
            [
                new DiaryEvent(
                    new DiaryLine(DiaryLine.EventLine, "e1", Title: "Updated Show", Date: "2026-01-01", ChangedAt: 250),
                    [new DiarySong("New Song")],
                    [
                        new DiaryLine(DiaryLine.PictureLine, "e1", Picture: "00000000-0000-0000-0000-000000000001.jpg", Caption: "Updated", ChangedAt: 260),
                        new DiaryLine(DiaryLine.PictureLine, "e1", Picture: "00000000-0000-0000-0000-000000000002.jpg", Caption: "Ticket", ChangedAt: 270),
                    ]),
                new DiaryEvent(
                    new DiaryLine(DiaryLine.EventLine, "e2", Title: "Second Show", Date: "2026-02-02", ChangedAt: 300),
                    [],
                    []),
            ],
            MusicVideos:
            [
                new JsonObject { ["id"] = "v1", ["title"] = "New Video", ["changedAt"] = 200 },
                new JsonObject { ["id"] = "v2", ["title"] = "Extra Video", ["changedAt"] = 150 },
            ]);

        var merged = ManifestSync.Merge(current, incoming, nowMs: 999);

        Assert.Equal(999, merged.ExportedAt);
        Assert.Equal(3, merged.Mixtapes!.Count);
        Assert.Equal("New Name", merged.Mixtapes.Single(t => t.Id == "t1").Name);
        Assert.Equal("Current Newer", merged.Mixtapes.Single(t => t.Id == "t2").Name);
        Assert.Equal("Added From Phone", merged.Mixtapes.Single(t => t.Id == "t3").Name);

        Assert.Equal(2, merged.DiaryEvents!.Count);
        var e1 = merged.DiaryEvents.Single(e => e.Id == "e1");
        Assert.Equal("Updated Show", e1.Info.Title);
        Assert.Equal("New Song", e1.Songs.Single().Title);
        Assert.Equal(2, e1.Pictures.Count);
        Assert.Equal("Updated", e1.Pictures.Single(p => p.Picture!.EndsWith("1.jpg")).Caption);

        Assert.Equal(2, merged.MusicVideos!.Count);
        Assert.Equal("New Video", merged.MusicVideos.Single(v => v["id"]!.GetValue<string>() == "v1")["title"]!.GetValue<string>());
    }

    [Fact]
    public void Merge_preserves_null_music_videos_when_neither_bundle_has_them()
    {
        var a = new ManifestBundle(Mixtapes: [new Mixtape { Id = "t1", Name = "A", ChangedAt = 1 }]);
        var b = new ManifestBundle(Mixtapes: [new Mixtape { Id = "t2", Name = "B", ChangedAt = 2 }]);

        var merged = ManifestSync.Merge(a, b);

        Assert.Null(merged.MusicVideos);
        Assert.Equal(2, merged.Mixtapes!.Count);
    }

    [Fact]
    public async Task FlickServer_sync_manifests_requires_auth_and_serves_get_and_post()
    {
        var store = Store();
        store.Pair("phone-1", "Pixel", "secret-token");
        var current = new ManifestBundle(
            ExportedAt: 100,
            Mixtapes: [new Mixtape { Id = "t1", Name = "Desktop Mix", ChangedAt = 100 }]);

        var server = new FlickServer(store, "Test PC", IPAddress.Loopback)
        {
            ConfirmPair = _ => Task.FromResult(true),
            Received = (_, _, _) => Task.FromResult(new FlickResult(true)),
            GetManifests = (_, _) => Task.FromResult(current),
            MergeManifests = (_, incoming, _) =>
            {
                current = ManifestSync.Merge(current, incoming, nowMs: 500);
                return Task.FromResult(current);
            },
        };
        server.Start();
        _open.Add(server);

        using var handler = new HttpClientHandler
        {
            ServerCertificateCustomValidationCallback = (_, cert, _, _) =>
                cert is not null && FlickStore.Base64Url(SHA256.HashData(cert.GetRawCertData())) == store.Fingerprint,
        };
        using var http = new HttpClient(handler) { BaseAddress = new Uri($"https://127.0.0.1:{server.Port}") };

        // Unauthenticated request is rejected
        var unauth = await http.GetAsync(ManifestSync.Endpoint);
        Assert.Equal(HttpStatusCode.Unauthorized, unauth.StatusCode);

        // Authenticated GET returns current bundle
        using var getReq = new HttpRequestMessage(HttpMethod.Get, ManifestSync.Endpoint);
        getReq.Headers.Add("X-Discus-Device", "phone-1");
        getReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "secret-token");
        var getRes = await http.SendAsync(getReq);
        Assert.Equal(HttpStatusCode.OK, getRes.StatusCode);
        var fetched = ManifestSync.Deserialize(await getRes.Content.ReadAsStringAsync());
        Assert.NotNull(fetched);
        Assert.Single(fetched.Mixtapes!);
        Assert.Equal("Desktop Mix", fetched.Mixtapes![0].Name);

        // Authenticated POST merges incoming bundle
        var incoming = new ManifestBundle(
            Mixtapes: [new Mixtape { Id = "t2", Name = "Phone Mix", ChangedAt = 250 }]);
        using var postReq = new HttpRequestMessage(HttpMethod.Post, ManifestSync.Endpoint)
        {
            Content = new StringContent(ManifestSync.Serialize(incoming), Encoding.UTF8, "application/json"),
        };
        postReq.Headers.Add("X-Discus-Device", "phone-1");
        postReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "secret-token");
        var postRes = await http.SendAsync(postReq);
        Assert.Equal(HttpStatusCode.OK, postRes.StatusCode);
        var merged = ManifestSync.Deserialize(await postRes.Content.ReadAsStringAsync());
        Assert.NotNull(merged);
        Assert.Equal(2, merged.Mixtapes!.Count);
        Assert.Contains(merged.Mixtapes, t => t.Id == "t1");
        Assert.Contains(merged.Mixtapes, t => t.Id == "t2");
    }
}
