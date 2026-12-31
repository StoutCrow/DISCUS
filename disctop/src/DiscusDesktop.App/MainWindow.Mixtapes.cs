using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DiscusDesktop.Core;
using Track = DiscusDesktop.Core.Track;

namespace DiscusDesktop.App;

// Mixtapes: MixtapeWindow makes them; here they are kept, shared with the phone and played.
public partial class MainWindow
{
    private Mixtapes? _tapes;
    private TapeOn? _tapeOn;

    internal Mixtapes Tapes
    {
        get
        {
            if (_tapes is null)
            {
                _tapes = new Mixtapes(App.SettingsDir);
                _tapes.Saved += ShareMade;
            }
            return _tapes;
        }
    }

    private MixtapeWindow? TapePage => _pages.Select(p => p.Source).OfType<MixtapeWindow>().FirstOrDefault();

    private void MixtapesButton_Click(object sender, RoutedEventArgs e) => ShowPage(TapePage ?? new MixtapeWindow(this));

    // ---- playing ----

    /// <summary>The side that is on and how far it has wound, while the queue is still the tape.</summary>
    private (bool SideB, double Progress)? TapeAt(TimeSpan position) => _tapeOn?.At(_playback.Queue, _playback.Index, position);

    /// <summary>What the cassette deck shows for a tape in place of the song.</summary>
    private (Color Shell, string Name, string Side)? TapeLabel() =>
        Look == AnalogLook.Cassette && _tapeOn is { } on && TapeAt(default) is { } at
            ? (TapeArt.ColourOf(on.Color), on.Name, at.SideB ? "Side B" : "Side A") : null;

    /// <summary>The songs of a side as they can be played now; null for one that is not there.</summary>
    internal async Task<IReadOnlyList<Track?>> FindForTapeAsync(IReadOnlyList<QueueStore.Entry> side)
    {
        var songs = side.Select(e => e.ToTrack()).ToList();
        var onServer = songs.Select(t => t.Source == TrackSource.Server && _playback.ResolveUri!(t).Length > 0).ToList();
        var library = _service.LocalTracks;
        return await Task.Run(() =>
        {
            Func<QueueStore.Entry, Track?>? match = null;
            return songs.Select((t, i) => onServer[i] || t.Source == TrackSource.Local && File.Exists(t.PlaybackUri) ? t
                : (match ??= Mixtape.Matcher(library))(side[i]) is { } other && File.Exists(other.PlaybackUri) ? other : null).ToList();
        });
    }

    /// <summary>Puts the tape in the deck and plays it from song <paramref name="at"/> of a side.</summary>
    /// <returns>How many songs could not be found; null when none could, and nothing plays.</returns>
    internal async Task<int?> PlayTapeAsync(Mixtape tape, bool sideB, int at)
    {
        var (a, b) = (await FindForTapeAsync(tape.SideA), await FindForTapeAsync(tape.SideB));
        var on = new TapeOn(tape, [.. a.OfType<Track>()], [.. b.OfType<Track>()]);
        if (on.Songs.Count == 0)
            return null;
        var start = (sideB ? a.Count(t => t is not null) : 0) + (sideB ? b : a).Take(at).Count(t => t is not null);
        StopDj();
        _mixRun++; // a mix still being made must not land on top of this
        _tapeOn = on;
        if (_playback.Repeat != RepeatMode.Off)
            _playback.Repeat = App.Settings.Repeat = RepeatMode.Off;
        await PlayDiscAsync(on.Songs, AnalogLook.Cassette, Math.Min(start, on.Songs.Count - 1));
        return a.Count + b.Count - on.Songs.Count;
    }

    // ---- keeping ----

    /// <summary>Saves the tape with its card. <paramref name="card"/> is null when it could not be drawn whole: the old one stays.</summary>
    internal bool SaveTape(Mixtape tape, BitmapSource? card)
    {
        try
        {
            if (card is not null)
                tape = tape with { Cover = TapeArt.Save(card, tape.Id, Tapes.Pictures) };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // the songs matter more than the card
        }
        return Tapes.Put(tape);
    }

    internal Mixtape NewTape()
    {
        var number = 1;
        while (Tapes.All.Any(t => t.Name == $"Mixtape {number}"))
            number++;
        return new Mixtape
        {
            Id = Guid.NewGuid().ToString("N"), Name = $"Mixtape {number}", Color = Customise.Accents[(number - 1) % Customise.Accents.Length].Hex,
        };
    }

    // ---- from the menus of songs, albums and playlists ----

    private void AddTapeItem(List<(string Text, Action Run)> items, FrameworkElement anchor, Func<Task<IReadOnlyList<Track>>> songs)
    {
        items.Add(("Add to mixtape  \u25B8", () =>
        {
            TapePage?.Flush();
            var tapes = Tapes.All.Select(t => (t.Name, (Action)(() => RunAsync(async () => await AddToTapeAsync(t, await songs()))))).ToList();
            tapes.Add(("New mixtape", () => RunAsync(async () => await AddToTapeAsync(null, await songs()))));
            ShowMenu(anchor, tapes);
        }));
    }

    private async Task AddToTapeAsync(Mixtape? tape, IReadOnlyList<Track> songs)
    {
        var (made, added, noRoom, already) = (tape is null ? NewTape() : Tapes.Find(tape.Id) ?? tape).Add(songs);
        var says = TapeSays(made, songs, added, noRoom, already);
        if (added > 0)
        {
            var (card, whole) = await TapeArt.DrawAsync(made, Tapes.Pictures, CancellationToken.None);
            if (!SaveTape(made, whole || made.Cover is null ? card : null))
                says = "The mixtape could not be saved, so the change will be gone after a restart.";
        }
        SayInList(says);
        if (tape is null && added > 0)
            ShowPage(new MixtapeWindow(this, made.Id));
    }

    internal static string TapeSays(Mixtape tape, IReadOnlyList<Track> songs, int added, int noRoom, int already)
    {
        var parts = new List<string>();
        if (added > 0)
            parts.Add($"Added {(added == 1 && songs.Count == 1 ? songs[0].Title : added == 1 ? "1 song" : $"{added} songs")} to {tape.Name}.");
        if (noRoom > 0)
            parts.Add($"{(noRoom == 1 && songs.Count == 1 ? $"{songs[0].Title} does" : noRoom == 1 ? "1 song does" : $"{noRoom} songs do")} not fit: "
                + $"side A has {TapeTime(Math.Max(0, tape.Left(false)))} left, side B {TapeTime(Math.Max(0, tape.Left(true)))}.");
        if (already > 0)
            parts.Add($"{(already == 1 && songs.Count == 1 ? $"{songs[0].Title} is" : already == 1 ? "1 song is" : $"{already} songs are")} on it already.");
        return parts.Count > 0 ? string.Join(" ", parts) : "There were no songs to add.";
    }

    internal static string TapeTime(double seconds) => $"{(int)Math.Abs(seconds) / 60}:{(int)Math.Abs(seconds) % 60:00}";

    // ---- for the page ----

    internal void ShowTapeMenu(FrameworkElement anchor, List<(string Text, Action Run)> items) => ShowMenu(anchor, items);

    internal IReadOnlyList<Track> QueuedSongs => [.. _playback.Queue];

    internal async Task<IReadOnlyList<Track>> FavoriteSongsAsync() => (await _service.StarredAsync()).Tracks;

    internal Task<IReadOnlyList<Track>> AnySongsAsync() => _service.ShuffleAllAsync();

    internal async Task<IReadOnlyList<LibraryGroup>> AllPlaylistsAsync() => (await _service.PlaylistsAsync()).Groups;

    internal async Task<IReadOnlyList<Track>> SongsOfAsync(LibraryGroup group) => (await GroupSongsAsync(group)).Tracks;

    internal async Task<IReadOnlyList<Track>> SearchSongsAsync(string query, CancellationToken stop) => (await _service.SearchAsync(query, ct: stop)).Tracks;
}
