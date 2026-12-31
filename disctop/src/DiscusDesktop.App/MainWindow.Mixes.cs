using System.IO;
using System.Windows;
using System.Windows.Input;
using DiscusDesktop.Core;

namespace DiscusDesktop.App;

// Editing a server playlist (move, remove, undo) and the mixes made from what has been played on this PC.
public partial class MainWindow
{
    private PlayHistory _history = null!;
    private PlaylistEditor? _editor;

    private PlaylistEditor Editor => _editor ??= new PlaylistEditor(_service);

    // ---- playlist editing ----

    private void AddPlaylistEdits(List<(string Text, Action Run)> items, LibraryGroup playlist, int index)
    {
        if (index > 0)
            items.Add(("Move up in this playlist", () => RunAsync(() => MoveInPlaylistAsync(playlist, index, -1))));
        if (index < TrackList.Items.Count - 1)
            items.Add(("Move down in this playlist", () => RunAsync(() => MoveInPlaylistAsync(playlist, index, 1))));
    }

    private void AddPlaylistUndo(List<(string Text, Action Run)> items, LibraryGroup? playlist)
    {
        if (playlist is not null && Editor.CanUndo(playlist))
            items.Add(("Undo playlist change", () => RunAsync(() => UndoPlaylistAsync(playlist))));
    }

    /// <summary>Alt+Up and Alt+Down move, Delete removes, Ctrl+Z takes it back. True when the key was one of these.</summary>
    private bool PlaylistKey(KeyEventArgs e)
    {
        if (SelectedPlaylist is not { ServerId: not null } playlist)
            return false;
        var index = TrackList.SelectedIndex;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var modifiers = Keyboard.Modifiers;
        if (modifiers == ModifierKeys.Control && key == Key.Z)
            RunAsync(() => UndoPlaylistAsync(playlist));
        else if (index >= 0 && modifiers == ModifierKeys.Alt && key is Key.Up or Key.Down)
            RunAsync(() => MoveInPlaylistAsync(playlist, index, key == Key.Up ? -1 : 1));
        else if (index >= 0 && modifiers == ModifierKeys.None && key == Key.Delete)
            RunAsync(() => RemoveFromPlaylistAsync(playlist, Picked(TrackList).Rows));
        else
            return false;
        return true;
    }

    private bool _editingPlaylist; // one change at a time: a held key must not send a second one on the old list

    private async Task MoveInPlaylistAsync(LibraryGroup playlist, int index, int by)
    {
        if (index + by < 0 || index + by >= TrackList.Items.Count)
            return; // already at the end it is being pushed to
        await EditPlaylistAsync(playlist, index + by, "Moved. Ctrl+Z takes it back.",
            () => Editor.MoveAsync(playlist, TrackList.Items.OfType<Track>().ToList(), index, by));
    }

    private async Task RemoveFromPlaylistAsync(LibraryGroup playlist, IReadOnlyList<int> rows) =>
        await EditPlaylistAsync(playlist, rows.Min(), rows.Count == 1 ? "Removed the song from the playlist. Ctrl+Z puts it back."
                : $"Removed {rows.Count} songs from the playlist. Ctrl+Z puts them back.",
            () => rows.Count == 1 ? Editor.RemoveAsync(playlist, TrackList.Items.OfType<Track>().ToList(), rows[0])
                : Editor.RemoveAsync(playlist, TrackList.Items.OfType<Track>().ToList(), rows));

    private async Task UndoPlaylistAsync(LibraryGroup playlist) =>
        await EditPlaylistAsync(playlist, TrackList.SelectedIndex, "Put the playlist back as it was.", () => Editor.UndoAsync(playlist));

    private async Task EditPlaylistAsync(LibraryGroup playlist, int select, string done, Func<Task<string?>> change)
    {
        if (_editingPlaylist)
            return;
        _editingPlaylist = true;
        try
        {
            var error = await change();
            if (SelectedPlaylist?.Key == playlist.Key)
                await RefreshPlaylistsAsync(playlist.Key); // also after a failure: show what the server holds now
            if (SelectedPlaylist?.Key != playlist.Key)
            {
                if (error is not null)
                    SayInList(error); // the person has moved on: no row of another list is picked for them
                return;
            }
            if (TrackList.Items.Count > 0 && select >= 0)
            {
                TrackList.SelectedIndex = Math.Min(select, TrackList.Items.Count - 1);
                TrackList.ScrollIntoView(TrackList.SelectedItem);
                TrackList.UpdateLayout();
                (TrackList.ItemContainerGenerator.ContainerFromIndex(TrackList.SelectedIndex) as System.Windows.Controls.ListBoxItem)?.Focus();
            }
            SayInList(error ?? done);
        }
        finally
        {
            _editingPlaylist = false;
        }
    }

    // ---- mixes of songs like the ones picked ----

    private List<Track> _mixSeeds = [], _mixDisliked = [];
    private int _mixRun; // a newer request wins over one still being built
    private SoundCache? _sounds;
    private CancellationTokenSource? _listening;

    private SoundCache Sounds => _sounds ??= new SoundCache(Path.Combine(App.SettingsDir, "sounds.json"));

    /// <summary>Measures, in the background, any of these songs that have not been yet.</summary>
    private void ListenTo(IReadOnlyList<Track> local)
    {
        _listening?.Cancel();
        _listening = new CancellationTokenSource();
        SoundAnalysis.Start(local, Sounds, _listening.Token);
    }

    /// <summary>Plays a mix of songs like <paramref name="seed"/>, or like the current song, or else the selected one.
    /// This is the one call other code (keys, buttons, a controller) needs. Call it on the UI thread.</summary>
    public Task StartMixAsync(Track? seed = null)
    {
        seed ??= _playback.Current ?? TrackList.SelectedItem as Track;
        if (seed is not null)
            return NewMixAsync([seed], seed, seed.Title);
        SayInList("Play or select a song first, then start a mix from it.");
        return Task.CompletedTask;
    }

    private async Task StartGroupMixAsync(LibraryGroup group)
    {
        var result = await GroupSongsAsync(group);
        if (result.Tracks.Count == 0)
            SayInList(result.Message ?? $"{group.Name} has no songs.");
        else
        {
            var first = result.Tracks[Random.Shared.Next(result.Tracks.Count)];
            // an album or playlist is mixed into other songs, not replayed; an artist or genre keeps its own
            await NewMixAsync([first, .. result.Tracks.Where(t => t != first)], first, group.Name,
                skipSeeds: group.Kind is GroupKind.Album or GroupKind.Playlist or GroupKind.Smart);
        }
    }

    private async Task NewMixAsync(IReadOnlyList<Track> seeds, Track first, string name, bool skipSeeds = false)
    {
        StopDj();
        var run = ++_mixRun;
        var queue = _playback.QueueVersion;
        SayInList($"Making a mix from {name}...");
        var exclude = (skipSeeds ? seeds : [first]).Select(SongMix.SongKey).ToHashSet();
        _mixesBuilding++; // "Keep playing" must not change the queue under this one
        IReadOnlyList<MixPick> picks;
        try
        {
            picks = await PickAsync(seeds, [], exclude, SongMix.Size - 1);
        }
        finally
        {
            _mixesBuilding--;
        }
        if (run != _mixRun || queue != _playback.QueueVersion)
        {
            Unsay("Making a mix");
            return; // something else was played or queued meanwhile: leave it alone
        }
        if (picks.Count == 0)
        {
            SayInList($"Nothing in your library is close enough to {name}. Songs with a genre tag mix best.");
            return;
        }
        _mixSeeds = [.. seeds];
        _mixDisliked = [];
        var songs = picks.Select(p => p.Track).ToList();
        if (_playback.Current is { } current && PlaybackController.Same(current, first) && _playback.State != PlaybackState.Stopped)
            _playback.ReplaceUpcoming(_ => true, songs); // the song that is on keeps playing
        else
            PlayList([first, .. songs], shuffle: false);
        Explain(picks);
        SayInList(picks.Count < 10
            ? $"Mix from {name}: only {picks.Count} songs in your library are close to it."
            : $"Playing a mix from {name}. Right-click a song in the queue for more or less like it.");
    }

    private async Task<IReadOnlyList<MixPick>> PickAsync(IReadOnlyList<Track> seeds, IReadOnlyList<Track> disliked, IReadOnlySet<string> exclude, int count)
    {
        _history.Refresh(); // the phone may have written since
        return await _service.MixAsync(new MixRequest(seeds)
        {
            Disliked = disliked,
            Exclude = exclude,
            Count = count,
            PlayedWith = _history.PlayedWith(seeds),
            Sound = t => Sounds.Get(t.PlaybackUri),
            HeardToday = _history.HeardSince(DateTime.Now.AddHours(-12)),
            HeardThisWeek = _history.HeardSince(DateTime.Now.AddDays(-7)),
        });
    }

    private void Unsay(string start)
    {
        if (ListStatus.Text.StartsWith(start, StringComparison.Ordinal))
            ListStatus.Visibility = Visibility.Collapsed;
    }

    private static void Explain(IReadOnlyList<MixPick> picks)
    {
        foreach (var p in picks)
            p.Track.Why = p.Why; // after the queue has taken them: a new queue starts with no reasons
    }

    private void AddMixItems(List<(string Text, Action Run)> items, Track song)
    {
        if (!_playback.Queue.Any(t => t.Why.Length > 0))
            return;
        items.Add(("More like this", () => RunAsync(() => AdjustMixAsync(song, more: true))));
        items.Add(("Less like this", () => RunAsync(() => AdjustMixAsync(song, more: false))));
    }

    /// <summary>Picks the rest of the mix again with this song counted for or against. Songs queued by hand stay.</summary>
    private async Task AdjustMixAsync(Track song, bool more)
    {
        var run = ++_mixRun;
        (more ? _mixSeeds : _mixDisliked).Add(song);
        bool Dropped(Track t) => t.Why.Length > 0;
        var upcoming = _playback.Queue.Skip(_playback.Index + 1).ToList();
        var exclude = _playback.Queue.Take(_playback.Index + 1).Concat(upcoming.Where(t => !Dropped(t))).Select(SongMix.SongKey).ToHashSet();
        var count = Math.Max(10, upcoming.Count(Dropped));
        // "more" counts the picked song alone as well, so it pulls harder than one seed among many
        var seeds = more ? [song, .. _mixSeeds] : (IReadOnlyList<Track>)_mixSeeds;
        var queue = _playback.QueueVersion;
        var picks = await PickAsync(seeds, _mixDisliked, exclude, count);
        if (run != _mixRun || queue != _playback.QueueVersion)
            return;
        // the queue may have moved on while picking: nothing already played is queued again
        var played = _playback.Queue.Take(_playback.Index + 1).Select(SongMix.SongKey).ToHashSet();
        picks = picks.Where(p => !played.Contains(SongMix.SongKey(p.Track))).ToList();
        _playback.ReplaceUpcoming(t => Dropped(t) || (!more && ReferenceEquals(t, song)), picks.Select(p => p.Track).ToList());
        Explain(picks);
        SayInList(more ? $"Picked the rest of the mix again, closer to {song.Title}." : $"Picked the rest of the mix again, away from {song.Title}.");
        if (!more && ReferenceEquals(_playback.Current, song))
            await _playback.NextAsync();
    }

    // ---- mixes from what has been played ----

    private const int MixSize = 50;

    private void ShowMixes(FrameworkElement anchor) => ShowMenu(anchor,
    [
        ("Most played this month", () => RunAsync(() => PlayMixAsync("your most played", MostPlayedMixAsync, "Nothing has been played in the last 30 days."))),
        ("Favorite songs you have not heard lately", () => RunAsync(() => PlayMixAsync("favorite songs you have not heard lately", RestedStarsAsync, "Every favorite has been played in the last 30 days, or you have none yet."))),
        ("Songs you have not played", () => RunAsync(() => PlayMixAsync("songs you have not played", UnplayedAsync, "No unplayed songs turned up. Try again for another draw."))),
    ]);

    private async Task PlayMixAsync(string name, Func<Task<IReadOnlyList<Track>>> mix, string nothing)
    {
        _history.Refresh(); // the phone may have written since
        var marks = _service.RefreshMarksAsync();
        var found = await mix();
        await marks;
        var weight = _service.Weights();
        var songs = found.Where(t => weight(t) != LibraryService.Never).ToList();
        if (songs.Count == 0)
            SayInList(nothing);
        else
        {
            PlayList(songs, shuffle: false);
            SayInList($"Playing {name}: {songs.Count} {(songs.Count == 1 ? "song" : "songs")}.");
        }
    }

    private async Task<IReadOnlyList<Track>> MostPlayedMixAsync()
    {
        var songs = await _history.MostPlayedAsync(DateTime.Now.AddDays(-30), _client is null ? null : App.Settings.ServerUrl,
            _service.LocalTracks, _service.ServerSongAsync, MixSize);
        var starred = await _service.StarredAsync(); // the history holds the star as it was when the song played
        if (starred.Message is null)
        {
            var keys = starred.Tracks.Select(PlayHistory.Key).ToHashSet();
            foreach (var t in songs)
                t.Starred = keys.Contains(PlayHistory.Key(t));
        }
        return songs;
    }

    private async Task<IReadOnlyList<Track>> RestedStarsAsync()
    {
        var heard = _history.HeardSince(DateTime.Now.AddDays(-30));
        return Draw((await _service.StarredAsync()).Tracks.Where(t => !heard(t)));
    }

    private async Task<IReadOnlyList<Track>> UnplayedAsync()
    {
        var heard = _history.HeardSince(DateTime.MinValue);
        return Draw((await _service.RandomAsync(200)).Tracks.Where(t => !heard(t)));
    }

    private static IReadOnlyList<Track> Draw(IEnumerable<Track> songs) => songs.OrderBy(_ => Random.Shared.Next()).Take(MixSize).ToList();
}