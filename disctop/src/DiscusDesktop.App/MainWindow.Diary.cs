using System.Windows;
using DiscusDesktop.Core;
using Track = DiscusDesktop.Core.Track;

namespace DiscusDesktop.App;

// Concerts and other events (docs/diary.md): DiaryWindow is the page.
public partial class MainWindow
{
    private Diary? _diary;

    internal Diary Diary => _diary ??= new Diary(App.SettingsDir, App.Settings.HistoryFolder);

    private void DiaryButton_Click(object sender, RoutedEventArgs e) =>
        ShowPage(_pages.Find(p => p.Source is DiaryWindow)?.Source ?? new DiaryWindow(this));

    /// <summary>The song of the library that was played. All of this PC's songs are looked at, and the server is asked by
    /// name, then by artist and name, as a common title fills more than one page of its answers.</summary>
    internal async Task<Track?> DiaryMatchAsync(DiarySong song, string? eventArtist)
    {
        var candidates = (await DiarySongsAsync(song.Title, song.TrackId)).ToList();
        var local = _service.LocalTracks;
        var found = await Task.Run(() => Diary.Match(song, eventArtist, [.. candidates, .. local]));
        if (found is null && (song.Artist ?? eventArtist) is { Length: > 0 } artist)
            found = Diary.Match(song, eventArtist, await DiarySongsAsync($"{artist} {song.Title}", null));
        return found;
    }

    /// <summary>Songs of the library with this in them, and the server's song of that id if there is one.</summary>
    internal async Task<IReadOnlyList<Track>> DiarySongsAsync(string query, string? trackId)
    {
        var songs = (await _service.SearchAsync(query)).Tracks.ToList();
        if (trackId is null || songs.Any(t => t.Id == trackId))
            return songs;
        try
        {
            if (await _service.ServerSongAsync(trackId) is { } song)
                songs.Add(song);
        }
        catch (Exception ex) when (IsServerProblem(ex))
        {
            // away: the songs found by name still count
        }
        return songs;
    }
}
