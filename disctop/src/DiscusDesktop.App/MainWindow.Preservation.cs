using System.IO;
using System.Windows;
using DiscusDesktop.Core;
using Track = DiscusDesktop.Core.Track;

namespace DiscusDesktop.App;

public partial class MainWindow
{
    internal async void ShowCreditsGraph(string personOrStudio)
    {
        if (string.IsNullOrWhiteSpace(personOrStudio))
            return;
        try
        {
            var albumsResult = await _service.AlbumsAsync();
            var win = new CreditsGraphWindow(this, personOrStudio, albumsResult.Groups);
            win.Show();
            win.Activate();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Could not open Credits Graph:\n{ex.Message}", "Credits Graph", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    internal async Task<string?> ExportPreservationBundleAsync(
        string format,
        string artist,
        string album,
        int? year,
        string? genre,
        string? barcode,
        string? releaseId,
        DiscDetail? detail,
        IReadOnlyList<Track>? knownTracks = null,
        string? coverPictureUrl = null,
        Window? owner = null)
    {
        var safeAlbum = string.IsNullOrWhiteSpace(album) ? "Album" : album.Trim();
        var safeArtist = string.IsNullOrWhiteSpace(artist) ? "Unknown Artist" : artist.Trim();
        var suggestedName = SanitizeBundleName($"{safeArtist} - {safeAlbum} [Preservation].zip");

        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Export preservation bundle",
            FileName = suggestedName,
            Filter = "Preservation Bundle (*.zip)|*.zip|All files|*.*",
            DefaultExt = ".zip",
        };
        if (dialog.ShowDialog(owner ?? this) != true)
            return null;

        IReadOnlyList<Track> tracks = knownTracks is { Count: > 0 } ? knownTracks : [];
        if (tracks.Count == 0 && !string.IsNullOrWhiteSpace(album))
        {
            try
            {
                var groups = await _service.AlbumsAsync();
                var match = groups.Groups.FirstOrDefault(g =>
                    string.Equals(OwnedDisc.KeyOf(g.Artist, g.Name), OwnedDisc.KeyOf(artist, album), StringComparison.OrdinalIgnoreCase));
                if (match is not null)
                {
                    var list = await _service.GroupTracksAsync(match);
                    tracks = list.Tracks;
                    year ??= match.Year > 0 ? match.Year : null;
                    genre ??= match.Genre;
                }
            }
            catch (Exception)
            {
                // fall back to DiscDetail.Tracks
            }
        }

        var resolvedAudio = tracks.Count > 0 ? ResolveLocalPaths(tracks) : [];
        var videoStore = new MusicVideosStore(App.SettingsDir);
        var trackInputs = new List<PreservationTrackInput>(resolvedAudio.Count);
        foreach (var item in resolvedAudio)
        {
            var lrc = ResolveLrcContent(item.Track);
            var cuts = videoStore.GetCuts(item.Track);
            trackInputs.Add(new PreservationTrackInput(item.Track, item.LocalPath, lrc, cuts));
        }

        var coverPath = ResolveCoverFilePath(coverPictureUrl, resolvedAudio.FirstOrDefault(a => a.LocalPath is not null)?.LocalPath);
        var discPhotoPath = Photos.PathOf(detail?.Photo);
        var bookletPaths = (detail?.BookletPages ?? [])
            .Select(p => Photos.PathOf(p))
            .OfType<string>()
            .Where(File.Exists)
            .ToList();

        var request = new PreservationBundleRequest(
            Format: format,
            Artist: safeArtist,
            Album: safeAlbum,
            Year: year,
            Genre: genre,
            Barcode: barcode,
            ReleaseId: releaseId,
            Detail: detail,
            Tracks: trackInputs,
            CoverImagePath: coverPath,
            DiscPhotoPath: discPhotoPath,
            RunoutPhotoPath: Photos.PathOf(detail?.RunoutPhoto),
            BookletScanPaths: bookletPaths,
            AppVersion: typeof(MainWindow).Assembly.GetName().Version?.ToString());

        var target = dialog.FileName;
        var result = await Task.Run(() =>
            target.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)
                ? PreservationBundle.ExportToZip(request, target)
                : PreservationBundle.ExportToFolder(request, target));

        return $"Exported preservation bundle ({result.FileCount} files: {result.AudioFilesCopied} audio, {result.ScanFilesCopied} scans, {result.LyricsFilesWritten} lyrics, {result.VideoFilesCopied} videos) to {Path.GetFileName(result.OutputPath)}.";
    }

    private string? ResolveLrcContent(Track track)
    {
        var timedDir = Path.Combine(App.SettingsDir, "lyrics-timed");
        var onlineDir = Path.Combine(App.SettingsDir, "lyrics");
        var seconds = (int)track.Duration.TotalSeconds;
        foreach (var dir in new[] { timedDir, onlineDir })
        {
            if (!Directory.Exists(dir))
                continue;
            foreach (var s in new[] { seconds, seconds - 1, seconds + 1 })
            {
                var file = Path.Combine(dir, OnlineLyrics.NameOf(track, s));
                if (File.Exists(file))
                {
                    try { return File.ReadAllText(file); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            }
        }
        return null;
    }

    private static string? ResolveCoverFilePath(string? pictureUrl, string? firstAudioPath)
    {
        if (!string.IsNullOrWhiteSpace(pictureUrl) && File.Exists(pictureUrl))
            return pictureUrl;
        if (!string.IsNullOrWhiteSpace(firstAudioPath) && Path.GetDirectoryName(firstAudioPath) is { } dir && Directory.Exists(dir))
        {
            foreach (var name in new[] { "cover.jpg", "cover.png", "folder.jpg", "folder.png", "front.jpg", "front.png" })
            {
                var candidate = Path.Combine(dir, name);
                if (File.Exists(candidate))
                    return candidate;
            }
        }
        return null;
    }

    private static string SanitizeBundleName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        return new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray());
    }
}
