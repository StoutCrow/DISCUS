using System.IO;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DiscusDesktop.Core;
using Track = DiscusDesktop.Core.Track;

namespace DiscusDesktop.App;

// What the Stream Deck plugin can see and do. State carries the song's words and cover only: never a file path,
// a server address or a user name.
public partial class MainWindow
{
    private ControlServer? _control;
    private bool _publishPending;
    private ImageSource? _keyCoverOf;
    private string? _keyCover;

    private void InitControl()
    {
        VolumeSlider.ValueChanged += (_, _) => PublishState();
        Closed += (_, _) => _control?.Dispose();
        Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
        {
            try
            {
                _control = new ControlServer(Path.Combine(App.SettingsDir, "control.json"),
                    request => Dispatcher.InvokeAsync(() => ControlAsync(request)).Task.Unwrap());
                PublishState();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SocketException)
            {
                _control = null; // no Stream Deck link; the player is unaffected
            }
        });
    }

    /// <summary>Several changes in one go (a new song raises many) are sent as one.</summary>
    private void PublishState()
    {
        if (_control is null || _publishPending)
            return;
        _publishPending = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            _publishPending = false;
            var t = _playback.Current;
            _control?.Publish(new JsonObject
            {
                ["title"] = t?.Title,
                ["artist"] = t?.Artist,
                ["playing"] = _playback.State == PlaybackState.Playing,
                ["shuffle"] = _playback.Shuffle,
                ["repeat"] = _playback.Repeat.ToString().ToLowerInvariant(),
                ["starred"] = t?.Starred == true,
                ["volume"] = (int)Math.Round(VolumeSlider.Value * 100),
                ["cover"] = t is null ? null : KeyCover(),
            });
        });
    }

    private string? KeyCover()
    {
        if (!ReferenceEquals(_keyCoverOf, CoverImage.Source))
        {
            _keyCoverOf = CoverImage.Source;
            _keyCover = Png(CoverImage.Source, 144) is { } png ? "data:image/png;base64," + Convert.ToBase64String(png) : null;
        }
        return _keyCover;
    }

    /// <summary>The cover as a square PNG no wider than <paramref name="size"/>, for the Stream Deck and the Windows overlay.</summary>
    private static byte[]? Png(ImageSource? image, int size)
    {
        if (image is not BitmapSource bitmap || bitmap.PixelWidth == 0 || bitmap.PixelHeight == 0)
            return null;
        var scale = Math.Min(1.0, (double)size / Math.Max(bitmap.PixelWidth, bitmap.PixelHeight));
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(new TransformedBitmap(bitmap, new ScaleTransform(scale, scale))));
        using var bytes = new MemoryStream();
        encoder.Save(bytes);
        return bytes.ToArray();
    }

    private async Task<JsonObject> ControlAsync(ControlRequest request)
    {
        static JsonObject Result(bool ok) => new() { ["ok"] = ok };
        switch (request.Cmd)
        {
            case "playPause":
                if (!AirActive && _playback.Current is null && _playback.Queue.Count == 0 && _shown.Count == 0)
                    return Result(false);
                TogglePlayPause();
                return Result(true);
            case "next":
                if (_playback.Queue.Count == 0)
                    return Result(false);
                RunAsync(_playback.NextAsync);
                return Result(true);
            case "previous":
                if (_playback.Current is null)
                    return Result(false);
                RunAsync(PreviousAsync);
                return Result(true);
            case "volume":
                VolumeSlider.Value = Math.Clamp(VolumeSlider.Value + request.Delta / 100.0, 0, 1);
                return Result(true);
            case "shuffle":
                ShuffleModeButton_Click(this, new RoutedEventArgs());
                return Result(true);
            case "repeat":
                RepeatButton_Click(this, new RoutedEventArgs());
                return Result(true);
            case "star":
                return Result(await ToggleCurrentStarAsync());
            case "lists":
                return new JsonObject
                {
                    ["ok"] = true,
                    ["lists"] = new JsonArray([.. (await ControlListsAsync())
                        .Select(l => new JsonObject { ["id"] = l.Id, ["name"] = l.Name, ["mix"] = l.Mix })]),
                };
            case "play" when request.List == "mix:current":
                if (_playback.Current is null && TrackList.SelectedItem is not Track)
                    return Result(false);
                RunAsync(() => StartMixAsync());
                return Result(true);
            case "play":
                var chosen = (await ControlListsAsync()).FirstOrDefault(l => l.Id == request.List);
                if (chosen.Songs is null)
                    return Result(false);
                var songs = await chosen.Songs();
                if (songs.Count == 0)
                    return Result(false);
                PlayList(songs, shuffle: false);
                return Result(true);
            default:
                return Result(false);
        }
    }

    /// <summary>The mixes and playlists a key can start. A playlist's key can hold a file path, so clients get a hash of it.</summary>
    private async Task<List<(string Id, string Name, bool Mix, Func<Task<IReadOnlyList<Track>>>? Songs)>> ControlListsAsync()
    {
        Func<Task<IReadOnlyList<Track>>> Mix(Func<Task<IReadOnlyList<Track>>> mix) => () =>
        {
            _history.Refresh();
            return mix();
        };
        List<(string, string, bool, Func<Task<IReadOnlyList<Track>>>?)> lists =
        [
            ("mix:most-played", "Most played this month", true, Mix(MostPlayedMixAsync)),
            ("mix:rested-stars", "Favorite songs you have not heard lately", true, Mix(RestedStarsAsync)),
            ("mix:unplayed", "Songs you have not played", true, Mix(UnplayedAsync)),
            ("mix:current", "Start a mix from this song", true, null), // no songs: StartMixAsync plays by itself
        ];
        foreach (var group in (await _service.PlaylistsAsync()).Groups)
        {
            var id = "playlist:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(group.Key)))[..16];
            lists.Add((id, group.Name, false, async () => (await _service.PlaylistTracksAsync(group)).Tracks));
        }
        return lists;
    }
}
