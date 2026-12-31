using DiscusDesktop.Core;
using DiscusDesktop.Core.Local;
using DiscusDesktop.Core.Subsonic;
using NAudio.Wave;

namespace DiscusDesktop.Tests;

/// <summary>Needs the mock server on :5216 (it serves a real WAV per song and a PNG cover).</summary>
[Collection("RealAudio")] // one at a time: they share the output device
public class DecodingTests : IDisposable
{
    private static readonly HttpClient Http = new();
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "discus-tests-" + Guid.NewGuid().ToString("N"));

    private static SubsonicClient Client() => new(Http,
        new SubsonicCredentials { ServerUrl = "http://localhost:5216", Username = "test", Password = "test" });

    public void Dispose()
    {
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, true);
    }

    [Fact]
    public async Task ServerStream_IsDecodableAudio_WithStatedLength()
    {
        var client = Client();
        var tracks = await client.GetAlbumTracksAsync("al-1");

        using var reader = new MediaFoundationReader(tracks[0].PlaybackUri);
        var buffer = new byte[reader.WaveFormat.AverageBytesPerSecond * 10];
        long total = 0, nonZero = 0;
        int n;
        while ((n = reader.Read(buffer, 0, buffer.Length)) > 0)
        {
            total += n;
            nonZero += buffer.Take(n).Count(b => b != 0);
        }

        Assert.InRange(reader.TotalTime.TotalSeconds, 3.9, 4.1);
        Assert.True(total > 0 && nonZero > total / 10, "decoded PCM should contain a real signal, not silence");
    }

    [Fact]
    public async Task ServerStream_SupportsRangeRequests_ForSeeking()
    {
        var url = (await Client().GetAlbumTracksAsync("al-1"))[0].PlaybackUri;
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(100, 199);
        using var res = await Http.SendAsync(req);
        Assert.Equal(System.Net.HttpStatusCode.PartialContent, res.StatusCode);
        Assert.Equal(100, (await res.Content.ReadAsByteArrayAsync()).Length);
    }

    [SpeakerFact]
    public async Task RealPlayer_PlaysSeeksAndSetsVolume_WhenAnAudioDeviceExists()
    {
        var uri = (await Client().GetAlbumTracksAsync("al-1"))[0].PlaybackUri;
        using var player = new DiscusDesktop.App.NAudioPlayer();
        try
        {
            await player.PlayAsync(uri);
        }
        catch (NAudio.MmException)
        {
            return; // no output device on this machine
        }

        Assert.InRange(player.Duration.TotalSeconds, 3.9, 4.1);
        player.Volume = 0.5f;
        player.Seek(TimeSpan.FromSeconds(2));
        Assert.True(player.Position >= TimeSpan.FromSeconds(1.9));
        player.Pause();
        await Task.Delay(300); // the reader may still fill the output buffers once
        var paused = player.Position;
        await Task.Delay(300);
        Assert.Equal(paused, player.Position);
        await player.PlayAsync(uri); // new play while paused replaces it
        Assert.True(player.Position < TimeSpan.FromSeconds(1));
    }

    [SpeakerFact]
    public async Task PlayerEnded_FiresWhenTrackFinishes_AndDrivesAutoAdvance()
    {
        var tracks = await Client().GetAlbumTracksAsync("al-2");
        using var player = new DiscusDesktop.App.NAudioPlayer();
        var ended = new TaskCompletionSource();
        player.Ended += () => ended.TrySetResult();
        try
        {
            await player.PlayAsync(tracks[0].PlaybackUri); // 3 s
        }
        catch (NAudio.MmException)
        {
            return;
        }
        player.Seek(TimeSpan.FromSeconds(2.5));
        Assert.Same(ended.Task, await Task.WhenAny(ended.Task, Task.Delay(5000)));
    }

    [Fact]
    public async Task ServerCover_IsServed_AndLocalCover_PrefersEmbeddedThenFolderArt()
    {
        var client = Client();
        var tracks = await client.GetAlbumTracksAsync("al-1");
        var cover = await Http.GetByteArrayAsync(client.BuildCoverArtUrl(tracks[0].CoverArtId!, 64));
        Assert.Equal(0x89, cover[0]); // PNG signature

        Directory.CreateDirectory(_dir);
        var wav = Path.Combine(_dir, "song.wav");
        File.WriteAllBytes(wav, await Http.GetByteArrayAsync(tracks[0].PlaybackUri));
        Assert.Null(LocalCover.Read(wav));

        File.WriteAllBytes(Path.Combine(_dir, "Folder.JPG"), [1, 2, 3]);
        Assert.Equal([1, 2, 3], LocalCover.Read(wav));

        var scanned = new LocalLibraryScanner().Scan(_dir).Single();
        Assert.Equal(TrackSource.Local, scanned.Source);
        Assert.Equal("l:" + wav, scanned.CoverKey);
    }
}

