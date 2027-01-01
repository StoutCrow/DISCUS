using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DiscusDesktop.Core;

public sealed record PreservationTrackInput(
    Track Track,
    string? LocalAudioPath = null,
    string? LyricsLrcContent = null,
    IReadOnlyList<MusicVideoCut>? VideoCuts = null);

public sealed record PreservationBundleRequest(
    string Format,
    string Artist,
    string Album,
    int? Year = null,
    string? Genre = null,
    string? Barcode = null,
    string? ReleaseId = null,
    DiscDetail? Detail = null,
    IReadOnlyList<PreservationTrackInput>? Tracks = null,
    string? CoverImagePath = null,
    string? DiscPhotoPath = null,
    IReadOnlyList<string>? BookletScanPaths = null,
    string? AppVersion = null,
    string? RunoutPhotoPath = null);

public sealed record PreservationBundleResult(
    string OutputPath,
    bool IsZip,
    int FileCount,
    int AudioFilesCopied,
    int ScanFilesCopied,
    int LyricsFilesWritten,
    int VideoFilesCopied,
    string CueSheet,
    IReadOnlyList<(string RelativePath, string Sha256)> Checksums);

/// <summary>Creates a self-contained preservation bundle (.zip or folder) with lossless audio copies, .cue sheet, SHA-256 checksums,
/// full-res cover/disc/booklet scans, .lrc lyrics, linked music video cuts, and credits.json provenance.</summary>
public static class PreservationBundle
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static PreservationBundleResult ExportToZip(PreservationBundleRequest request, string zipFilePath)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(zipFilePath);

        var stagingDir = Path.Combine(Path.GetTempPath(), "disctop-bundle-" + Guid.NewGuid().ToString("N")[..10]);
        try
        {
            var folderResult = ExportToFolder(request, stagingDir);
            var parent = Path.GetDirectoryName(zipFilePath);
            if (!string.IsNullOrWhiteSpace(parent))
                Directory.CreateDirectory(parent);
            if (File.Exists(zipFilePath))
                File.Delete(zipFilePath);

            ZipFile.CreateFromDirectory(stagingDir, zipFilePath, CompressionLevel.Optimal, includeBaseDirectory: false);
            return folderResult with { OutputPath = zipFilePath, IsZip = true };
        }
        finally
        {
            try
            {
                if (Directory.Exists(stagingDir))
                    Directory.Delete(stagingDir, recursive: true);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    public static PreservationBundleResult ExportToFolder(PreservationBundleRequest request, string outputFolder)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputFolder);

        Directory.CreateDirectory(outputFolder);

        var tracks = BuildTrackList(request);
        var audioCopied = 0;
        var lyricsWritten = 0;
        var scansCopied = 0;
        var videosCopied = 0;

        var trackEntries = new List<object>();
        var cueTracks = new List<(int Number, string Title, string Artist, TimeSpan Duration, string? AudioRelPath)>();
        var videoManifest = new List<object>();
        var usedRelPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (var i = 0; i < tracks.Count; i++)
        {
            var item = tracks[i];
            var num = i + 1;
            var safeTitle = SanitizeFileName(item.Track.Title, $"Track {num:00}");

            string? audioRel = null;
            if (!string.IsNullOrWhiteSpace(item.LocalAudioPath) && File.Exists(item.LocalAudioPath))
            {
                var ext = Path.GetExtension(item.LocalAudioPath);
                if (string.IsNullOrWhiteSpace(ext))
                    ext = ".flac";
                audioRel = UniqueRelPath($"audio/{num:00} - {safeTitle}{ext}", usedRelPaths);
                var dest = Path.Combine(outputFolder, audioRel.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                File.Copy(item.LocalAudioPath, dest, overwrite: true);
                audioCopied++;
            }

            string? lyricsRel = null;
            if (!string.IsNullOrWhiteSpace(item.LyricsLrcContent))
            {
                lyricsRel = UniqueRelPath($"lyrics/{num:00} - {safeTitle}.lrc", usedRelPaths);
                var dest = Path.Combine(outputFolder, lyricsRel.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                File.WriteAllText(dest, item.LyricsLrcContent, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                lyricsWritten++;
            }

            if (item.VideoCuts is { Count: > 0 } cuts)
            {
                foreach (var cut in cuts)
                {
                    string? videoRel = null;
                    if (!string.IsNullOrWhiteSpace(cut.LocalPath) && File.Exists(cut.LocalPath))
                    {
                        var ext = Path.GetExtension(cut.LocalPath);
                        if (string.IsNullOrWhiteSpace(ext))
                            ext = ".mp4";
                        var safeCut = SanitizeFileName(cut.Name, "cut");
                        videoRel = UniqueRelPath($"videos/{num:00} - {safeTitle} - {safeCut}{ext}", usedRelPaths);
                        var dest = Path.Combine(outputFolder, videoRel.Replace('/', Path.DirectorySeparatorChar));
                        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                        File.Copy(cut.LocalPath, dest, overwrite: true);
                        videosCopied++;
                    }
                    videoManifest.Add(new
                    {
                        trackNumber = num,
                        trackTitle = item.Track.Title,
                        cutId = cut.Id,
                        cutName = cut.Name,
                        mode = cut.Mode.ToString(),
                        localFile = videoRel,
                        serverUrl = cut.ServerUrl,
                    });
                }
            }

            cueTracks.Add((num, item.Track.Title, string.IsNullOrWhiteSpace(item.Track.Artist) ? request.Artist : item.Track.Artist, item.Track.Duration, audioRel));
            trackEntries.Add(new
            {
                number = num,
                title = item.Track.Title,
                artist = string.IsNullOrWhiteSpace(item.Track.Artist) ? request.Artist : item.Track.Artist,
                durationSeconds = item.Track.Duration > TimeSpan.Zero ? Math.Round(item.Track.Duration.TotalSeconds, 3) : (double?)null,
                audioFile = audioRel,
                lyricsFile = lyricsRel,
            });
        }

        // Scans: cover, disc photo, and booklet/gatefold pages
        var scanManifest = new List<string>();
        void CopyScan(string? src, string baseName)
        {
            if (string.IsNullOrWhiteSpace(src) || !File.Exists(src))
                return;
            var ext = Path.GetExtension(src);
            if (string.IsNullOrWhiteSpace(ext))
                ext = ".jpg";
            var rel = UniqueRelPath($"scans/{baseName}{ext}", usedRelPaths);
            var dest = Path.Combine(outputFolder, rel.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            File.Copy(src, dest, overwrite: true);
            scanManifest.Add(rel);
            scansCopied++;
        }

        CopyScan(request.CoverImagePath, "cover");
        CopyScan(request.DiscPhotoPath, "disc-photo");
        CopyScan(request.RunoutPhotoPath, "runout");
        if (request.BookletScanPaths is { Count: > 0 } pages)
        {
            for (var i = 0; i < pages.Count; i++)
                CopyScan(pages[i], $"booklet-{i + 1:00}");
        }

        // CUE sheet
        var cueSheet = BuildCueSheet(request, cueTracks);
        var cueFileName = $"{SanitizeFileName(request.Album, "disc")}.cue";
        File.WriteAllText(Path.Combine(outputFolder, cueFileName), cueSheet, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        // credits.json
        var detail = request.Detail;
        var creditsPayload = new
        {
            schema = "disctop-preservation-bundle/v1",
            exportedAtUtc = DateTimeOffset.UtcNow.ToString("O"),
            provenance = new
            {
                app = "Disctop",
                version = request.AppVersion,
                format = request.Format,
                barcode = request.Barcode,
                releaseId = request.ReleaseId,
                label = detail?.Label,
                catalog = detail?.Catalog,
                edition = detail?.Edition,
                pressingPlant = detail?.PressingPlant,
                matrixRunout = detail?.MatrixRunout,
            },
            album = new
            {
                artist = request.Artist,
                title = request.Album,
                year = request.Year,
                genre = detail?.Genre ?? request.Genre,
                condition = detail?.Condition,
                place = detail?.Place,
                count = detail?.Count,
            },
            credits = new
            {
                producer = detail?.Producer,
                masteringEngineer = detail?.MasteringEngineer,
                mixingEngineer = detail?.MixingEngineer,
                coverArtist = detail?.CoverArtist,
                photographer = detail?.Photographer,
                studio = detail?.Studio,
                releaseNotes = detail?.ReleaseNotes,
                note = detail?.Note,
                extracted = ExtendedCredits.Extract(detail).Select(c => new { role = c.Role, name = c.Name }).ToList(),
            },
            tracks = trackEntries,
            scans = scanManifest,
            musicVideos = videoManifest,
        };
        var creditsJson = JsonSerializer.Serialize(creditsPayload, Json);
        File.WriteAllText(Path.Combine(outputFolder, "credits.json"), creditsJson, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        // checksums.sha256 over every file in the bundle
        var checksums = new List<(string RelativePath, string Sha256)>();
        foreach (var file in Directory.GetFiles(outputFolder, "*", SearchOption.AllDirectories)
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
        {
            var rel = Path.GetRelativePath(outputFolder, file).Replace('\\', '/');
            if (string.Equals(rel, "checksums.sha256", StringComparison.OrdinalIgnoreCase))
                continue;
            checksums.Add((rel, ComputeSha256(file)));
        }

        checksums = checksums.OrderBy(c => c.RelativePath, StringComparer.Ordinal).ToList();
        var shaLines = string.Join("\n", checksums.Select(c => $"{c.Sha256}  {c.RelativePath}")) + (checksums.Count > 0 ? "\n" : "");
        File.WriteAllText(Path.Combine(outputFolder, "checksums.sha256"), shaLines, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        return new PreservationBundleResult(
            outputFolder,
            IsZip: false,
            FileCount: checksums.Count + 1,
            AudioFilesCopied: audioCopied,
            ScanFilesCopied: scansCopied,
            LyricsFilesWritten: lyricsWritten,
            VideoFilesCopied: videosCopied,
            CueSheet: cueSheet,
            Checksums: checksums);
    }

    public static string ComputeSha256(string filePath)
    {
        using var stream = File.OpenRead(filePath);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }

    public static string BuildCueSheet(
        PreservationBundleRequest request,
        IReadOnlyList<(int Number, string Title, string Artist, TimeSpan Duration, string? AudioRelPath)> tracks)
    {
        var sb = new StringBuilder();
        var genre = request.Detail?.Genre ?? request.Genre;
        if (!string.IsNullOrWhiteSpace(genre))
            sb.AppendLine($"REM GENRE \"{EscapeCue(genre)}\"");
        if (request.Year is > 0)
            sb.AppendLine($"REM DATE {request.Year}");
        if (!string.IsNullOrWhiteSpace(request.Detail?.Catalog))
            sb.AppendLine($"REM CATALOG \"{EscapeCue(request.Detail.Catalog)}\"");
        sb.AppendLine("REM COMMENT \"Disctop Preservation Bundle\"");
        sb.AppendLine($"PERFORMER \"{EscapeCue(request.Artist)}\"");
        sb.AppendLine($"TITLE \"{EscapeCue(request.Album)}\"");

        var hasPerTrackFiles = tracks.Any(t => !string.IsNullOrWhiteSpace(t.AudioRelPath));
        if (!hasPerTrackFiles)
        {
            var fallbackImage = $"{SanitizeFileName(request.Album, "disc")}.wav";
            sb.AppendLine($"FILE \"{EscapeCue(fallbackImage)}\" WAVE");
            var offset = TimeSpan.Zero;
            foreach (var t in tracks)
            {
                sb.AppendLine($"  TRACK {t.Number:00} AUDIO");
                sb.AppendLine($"    TITLE \"{EscapeCue(t.Title)}\"");
                sb.AppendLine($"    PERFORMER \"{EscapeCue(t.Artist)}\"");
                sb.AppendLine($"    INDEX 01 {FormatCueTime(offset)}");
                offset += t.Duration > TimeSpan.Zero ? t.Duration : TimeSpan.FromMinutes(3.5);
            }
            return sb.ToString();
        }

        string? currentFile = null;
        var currentOffset = TimeSpan.Zero;
        foreach (var t in tracks)
        {
            if (!string.IsNullOrWhiteSpace(t.AudioRelPath))
            {
                currentFile = t.AudioRelPath;
                currentOffset = TimeSpan.Zero;
                sb.AppendLine($"FILE \"{EscapeCue(currentFile)}\" {CueFileType(currentFile)}");
            }
            else if (currentFile is null)
            {
                currentFile = $"{SanitizeFileName(request.Album, "disc")}.wav";
                sb.AppendLine($"FILE \"{EscapeCue(currentFile)}\" WAVE");
            }

            sb.AppendLine($"  TRACK {t.Number:00} AUDIO");
            sb.AppendLine($"    TITLE \"{EscapeCue(t.Title)}\"");
            sb.AppendLine($"    PERFORMER \"{EscapeCue(t.Artist)}\"");
            sb.AppendLine($"    INDEX 01 {FormatCueTime(currentOffset)}");
            currentOffset += t.Duration > TimeSpan.Zero ? t.Duration : TimeSpan.FromMinutes(3.5);
        }
        return sb.ToString();
    }

    private static IReadOnlyList<PreservationTrackInput> BuildTrackList(PreservationBundleRequest request)
    {
        if (request.Tracks is { Count: > 0 } provided)
            return provided;
        if (request.Detail?.Tracks is { Count: > 0 } detailTracks)
        {
            return detailTracks.Select((t, i) => new PreservationTrackInput(
                new Track
                {
                    Id = $"disc-{i + 1}",
                    Title = t,
                    Artist = request.Artist,
                    Album = request.Album,
                    Duration = TimeSpan.Zero,
                    Source = TrackSource.Local,
                    PlaybackUri = "",
                })).ToList();
        }
        return [];
    }

    private static string CueFileType(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".mp3" => "MP3",
        ".aif" or ".aiff" => "AIFF",
        _ => "WAVE",
    };

    private static string FormatCueTime(TimeSpan span)
    {
        var totalFrames = (long)Math.Round(Math.Max(0, span.TotalSeconds) * 75.0);
        var frames = totalFrames % 75;
        var totalSeconds = totalFrames / 75;
        var seconds = totalSeconds % 60;
        var minutes = totalSeconds / 60;
        return $"{minutes:00}:{seconds:00}:{frames:00}";
    }

    private static string EscapeCue(string? text) => (text ?? "").Replace("\"", "'").Replace("\r", " ").Replace("\n", " ").Trim();

    private static string SanitizeFileName(string? text, string fallback)
    {
        var raw = string.IsNullOrWhiteSpace(text) ? fallback : text.Trim();
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(raw.Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim();
        return cleaned.Length > 0 ? cleaned : fallback;
    }

    private static string UniqueRelPath(string desired, HashSet<string> used)
    {
        if (used.Add(desired))
            return desired;
        var dir = Path.GetDirectoryName(desired)?.Replace('\\', '/');
        var stem = Path.GetFileNameWithoutExtension(desired);
        var ext = Path.GetExtension(desired);
        var n = 2;
        while (true)
        {
            var candidate = string.IsNullOrEmpty(dir) ? $"{stem} ({n}){ext}" : $"{dir}/{stem} ({n}){ext}";
            if (used.Add(candidate))
                return candidate;
            n++;
        }
    }
}
