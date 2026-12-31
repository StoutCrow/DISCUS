using System.Windows;
using DiscusDesktop.Core;
using Track = DiscusDesktop.Core.Track;

namespace DiscusDesktop.App;

// The Get music add-on's button, and what the add-on uses of the library.
public partial class MainWindow
{
    private void GetMusicButton_Click(object sender, RoutedEventArgs e) => AddOns.GetMusic?.Open();

    private static bool IsGetMusic(Window? w) => w is not null && w == AddOns.GetMusic?.Page;

    internal IReadOnlyList<Track> LocalSongs => _service.LocalTracks;

    /// <summary>Songs on this PC, plus what the server answers for these words.</summary>
    internal async Task<IReadOnlyList<Track>> OwnedSongsAsync(string query, CancellationToken ct)
    {
        var found = await _service.SearchAsync(query.Replace(" - ", " "), ct: ct);
        return [.. _service.LocalTracks, .. found.Tracks];
    }

    /// <summary>Opens the album a song is on, on the same page the library uses. A song with no album is played instead.</summary>
    internal void OpenAlbumOf(Track track)
    {
        if (track.Album is not { } album || string.IsNullOrWhiteSpace(album))
            PlaySongs([track]);
        else
            RunAsync(async () =>
            {
                if (!await ShowAlbum(track.AlbumBy ?? "", album))
                    GoTo(Section.Albums, new LibraryGroup(GroupKind.Album, // the server does not answer: the page still shows what is known
                        $"{UnifiedLibrary.Normalize(track.AlbumBy)}|{UnifiedLibrary.Normalize(album)}", album, 0, track.AlbumId, track.AlbumBy));
            });
    }
}
