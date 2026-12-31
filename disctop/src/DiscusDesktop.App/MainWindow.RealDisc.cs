using System.Windows;
using DiscusDesktop.Core;
using Track = DiscusDesktop.Core.Track;

namespace DiscusDesktop.App;

// Playing a real disc (RealDiscWindow, docs/real-discs.md): what the page needs from the player, the history and the menus.
public partial class MainWindow
{
    private RealDiscWindow? _realDisc;

    private static readonly (OwnedFormats Flag, string Format, string Word)[] RealDiscs =
        [(OwnedFormats.Record, "record", "record"), (OwnedFormats.Cd, "cd", "CD"), (OwnedFormats.Tape, "tape", "tape")];

    /// <summary>The page that follows a disc on the user's own player. Another disc takes the place of the one before.</summary>
    internal void PlayRealDisc(string format, LibraryGroup album, bool missing)
    {
        var disc = Discs.Find(format, album.Artist, album.Name) ?? new OwnedDisc(format, album.Artist ?? "", album.Name, album.Year > 0 ? album.Year : null);
        if (_realDisc is { } open)
        {
            if ((open.Disc.Format, open.Disc.Key) == (disc.Format, disc.Key))
            {
                ShowPage(open);
                return;
            }
            open.Close();
        }
        var page = _realDisc = new RealDiscWindow(this, disc, album, missing ? null : _service);
        page.Closed += (_, _) =>
        {
            if (_realDisc == page)
                _realDisc = null;
        };
        ShowPage(page);
    }

    /// <summary>"Play my own record" for each format of the album the user owns.</summary>
    private void AddRealDiscs(List<(string Text, Action Run)> items, LibraryGroup album)
    {
        if (album.Kind != GroupKind.Album)
            return;
        foreach (var (_, format, word) in RealDiscs.Where(d => Discs.Of(album).HasFlag(d.Flag)))
            items.Add(($"Play my own {word}", () => PlayRealDisc(format, album, missing: false)));
    }


    /// <summary>The button on the page of an album that is only owned as a disc.</summary>
    private void ShowRealDiscButton(LibraryGroup album)
    {
        var owned = RealDiscs.Where(d => Discs.Of(album).HasFlag(d.Flag)).ToList();
        RealDiscButton.Visibility = owned.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (owned.Count == 0)
            return;
        // taken off the shelf of one format: that one
        var look = _discLook switch { AnalogLook.Cd => "cd", AnalogLook.Cassette => "tape", _ => "record" };
        var (_, format, word) = owned.Find(d => d.Format == look) is { Format: not null } same ? same : owned[0];
        RealDiscButton.Content = $"Play my own {word}";
        RealDiscButton.Tag = format;
    }

    private void RealDiscButton_Click(object sender, RoutedEventArgs e)
    {
        if (_askedFor is { } album && RealDiscButton.Tag is string format)
            PlayRealDisc(format, album, missing: true);
    }

    /// <summary>One listener: Disctop's own sound stops when the disc starts.</summary>
    internal void HushForDisc()
    {
        AirHold();
        HushMusic();
    }

    internal void DiscCounted(ScrobbleTracker play)
    {
        play.HistoryStart = _history.Add(play.Track, App.Settings.ServerUrl, play.StartedAt, play.Played);
        ReloadHome();
        _ = _scrobbler.SubmitAsync(play.Track, play.StartedAt);
    }

    internal void DiscRested(ScrobbleTracker play)
    {
        if (play.HistoryStart is { } start)
            _history.Update(start, play.Played);
    }

    /// <summary>With no sound playing Windows would sleep in the middle of a side.</summary>
    internal void KeepAwakeForDisc() => KeepDisplayOn((_screen || _visualsOpen || Practising) && _playback.State == PlaybackState.Playing);

    internal async Task<Lyrics?> DiscLyricsAsync(Track track) =>
        DiscSongs.InLibrary(track) ? Hand.Load(track) ?? await OriginalLyricsAsync(track)
        : Hand.Load(track) ?? Online.Kept(track) ?? (App.Settings.OnlineLyrics ? await TryFindAsync(Online, track) : null);
}
