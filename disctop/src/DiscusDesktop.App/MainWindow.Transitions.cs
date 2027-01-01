using System.IO;
using DiscusDesktop.Core;
using Track = DiscusDesktop.Core.Track;

namespace DiscusDesktop.App;

// Custom transitions between two songs (TransitionWindow makes them, PlaybackController uses them).
public partial class MainWindow
{
    private TransitionStore _transitions = null!;

    private void InitTransitions()
    {
        _transitions = new TransitionStore(Path.Combine(App.SettingsDir, "transitions.json"))
        {
            // shuffle only adds a follower that can be played now
            Resolve = e => (e.Local ? File.Exists(e.Id) : _client is not null) ? e.ToTrack() : null,
        };
        _playback.Transitions = _transitions;
        _transitions.Saved += ShareMade;
        ShareMade(); // what was made before the folder was shared, or while it was away
    }

    private void EditTransition(Track from, Track to)
    {
        var (a, b) = (_playback.ResolveUri!(from), _playback.ResolveUri!(to));
        if (a.Length == 0 || b.Length == 0)
        {
            SayInList("Connect to the server to work on this transition.");
            return;
        }
        if (PlaybackController.Same(from, to))
        {
            SayInList("Choose two different songs to make a transition.");
            return;
        }
        if (from.Duration <= TimeSpan.Zero || to.Duration <= TimeSpan.Zero)
        {
            SayInList("The length of one of these songs is not known, so a transition cannot be placed in it.");
            return;
        }
        var wasPlaying = _playback.State == PlaybackState.Playing;
        _playback.Pause(); // the preview is heard alone
        AirHold();
        var editor = new TransitionWindow(this, _transitions, from, to, a, b, _playback.Volume);
        editor.Closed += (_, _) =>
        {
            if (editor.Saved)
            {
                _playback.TransitionsChanged();
                var note = _playback.Plain
                    ? " (transitions are off while playing plainly)"
                    : _playback.Repeat == RepeatMode.One
                        ? " (transitions are off while Repeat One is on)"
                        : "";
                SayInList(_transitions.Find(from, to) is null
                    ? "Removed the transition."
                    : $"Saved the transition from {from.Title} to {to.Title}{note}.");
            }
            if (wasPlaying && _playback.State == PlaybackState.Paused)
                _playback.Resume();
        };
        ShowPage(editor);
    }

    private StudioWindow? _studio;

    /// <summary>What the studio's own box offers: with nothing typed, the song picked in the library, the playing one, the queue and
    /// what was played lately; else what the search finds.</summary>
    private async Task<IReadOnlyList<Track>> StudioSongsAsync(string typed)
    {
        if (typed.Length > 0)
        {
            var fit = Finder.Best(_findSongs, typed, 30);
            return (fit.Count > 0 ? fit : Finder.Closest(_findSongs, typed, 10)).Select(e => (Track)e.Target).ToList();
        }
        ReadSongsForFind();
        var near = new[] { TrackList.SelectedItem as Track, _playback.Current }.OfType<Track>().Concat(_playback.Queue).ToList();
        if (near.Count < 10)
            near.AddRange(await RecentSongsAsync(10));
        return near.DistinctBy(UnifiedLibrary.DedupeKey).Take(20).ToList();
    }

    private void PhotoEditor_Click(object sender, System.Windows.RoutedEventArgs e) => new PhotoEditWindow(null) { Owner = this.Shown() }.Show();

    /// <summary>Opens the remix studio, or brings it forward, and adds <paramref name="add"/> to it.</summary>
    private void ShowStudio(params IReadOnlyList<Track> add)
    {
        if (_studio is null)
        {
            _studio = new StudioWindow(StudioSongsAsync, t => _playback.ResolveUri!(t),
                () => { AirHold(); _playback.Pause(); }, () => _playback.Volume, Path.Combine(App.SettingsDir, "remixes"), App.Settings.MusicFolder, () => _made);
            _studio.Closed += (_, _) => _studio = null;
            ShowPage(_studio);
        }
        else
            ShowPage(_studio);
        if (add.Count > 0)
            _studio.Add(add);
    }

    /// <summary>The studio closes first: it may hold unsaved work, and saying No there keeps Discus open. This runs before
    /// the Closing handlers, so nothing else has shut down yet.</summary>
    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        // these two were dialogs, which the app could not be closed under: unsaved, so ask (before the studio discards anything)
        if (_pages.Find(p => p.Source is SmartWindow or TransitionWindow) is { } editor
            && !PromptWindow.Confirm(this, "Not saved", $"The {editor.Source.Title} page is not saved. Close Disctop anyway?", "Close anyway"))
        {
            ShowPage(editor.Source);
            e.Cancel = true;
            return;
        }
        _studio?.Close();
        // a sync in the middle of writing refuses to close, and so does the app until it is done
        var syncs = _pages.Select(p => p.Source).Where(w => w is SyncWindow or RestoreWindow).ToList();
        syncs.ForEach(s => s.Close());
        if (_pages.Select(p => p.Source).FirstOrDefault(w => w == _studio || w is SyncWindow or RestoreWindow) is { } refused)
        {
            ShowPage(refused);
            e.Cancel = true;
        }
        else if (_studio is not null)
            e.Cancel = true;
        else
            base.OnClosing(e);
    }

    private void ShowTransitions(System.Windows.FrameworkElement anchor) =>
        ShowMenu(anchor, _transitions.Items.Select(t => (
            $"{t.From.Title}  into  {t.To.Title}{(t.Always ? "" : "  (sometimes)")}",
            (Action)(() => EditTransition(t.From.ToTrack(), t.To.ToTrack())))).ToList());
}
