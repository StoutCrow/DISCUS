using System.Windows;
using DiscusDesktop.Core;
using DiscusDesktop.Core.Metadata;

namespace DiscusDesktop.App;

/// <summary>The song editor's way in, and what the rest of the app does after a save.</summary>
public partial class MainWindow
{
    private MetadataWindow? _metadata;

    internal Track? LocalCopy(Track track) => _service.LocalCopy(track);

    /// <summary>Opens the editor with these songs, server or local, one or many. This is the one way in for every menu.</summary>
    internal void ShowMetadata(IReadOnlyList<Track> tracks)
    {
        var editor = Metadata();
        ShowPage(editor);
        _ = editor.OpenAsync(tracks);
    }

    private MetadataWindow Metadata()
    {
        if (_metadata is null)
        {
            _metadata = new MetadataWindow(this);
            _metadata.Closed += (_, _) => _metadata = null;
        }
        return _metadata;
    }

    private void MetadataButton_Click(object sender, RoutedEventArgs e)
    {
        var fresh = _metadata is null;
        var editor = Metadata();
        ShowPage(editor);
        if (fresh)
            editor.ShowAdd();
    }

    internal void ShowMissingLyrics() => ShowLyricsPass();

    /// <summary>Sets a favorite ("1" or "") or a rating ("1" to "5", or ""); returns what went wrong, or null.</summary>
    internal async Task<string?> SetMarkAsync(Track track, string key, string value)
    {
        try
        {
            if (key == TagFields.Favorite)
            {
                if (track.Starred == (value == "1"))
                    return null;
                var error = await _service.ToggleStarAsync(track);
                UpdateStarButton();
                UpdateBarStar();
                return error;
            }
            var stars = value.Length == 0 ? 0 : int.Parse(value);
            if (track.Source == TrackSource.Local ? _service.Ratings is null : _client is null)
                return track.Source == TrackSource.Local ? "Ratings are not available." : "Your server is not connected.";
            await _service.RateAsync(track, stars);
            return null;
        }
        catch (Exception ex) when (ex is System.Net.Http.HttpRequestException or DiscusDesktop.Core.Subsonic.SubsonicException or TaskCanceledException or InvalidOperationException
            or System.IO.IOException or UnauthorizedAccessException)
        {
            return $"Could not save it: {ex.Message}";
        }
    }

    internal async Task<bool> ServerHasWordTimesAsync(Track track) =>
        _service.ServerCopy(track) is { } there && await _service.LyricsAsync(there) is { HasWords: true };

    /// <summary>After a save or an undo: hand-timed lyrics follow a renamed song, and the lists, covers and lyrics are read again, once.</summary>
    internal async Task MetadataSavedAsync(IReadOnlyList<(Track Before, Track After)> songs)
    {
        foreach (var (before, after) in songs)
        {
            CoverCache.Forget(after);
            try
            {
                if (Hand.Load(after) is null && Hand.Load(before) is { } timed)
                    Hand.Save(after, timed); // they are kept by the song's name
            }
            catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
            {
                // the timing is still there under the old name
            }
        }
        _localSignature = 0; // same files with new tags: make the scan replace the list
        await RescanLocalAsync();
        TrackList.Items.Refresh();
        QueueList.Items.Refresh();
        ReloadShownLyrics();
        await LoadCoverAsync(_playback.Current);
    }
}
