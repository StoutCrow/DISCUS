namespace DiscusDesktop.Core.Local;

/// <summary>Scans a local folder for audio files and reads tags into <see cref="Track"/>s.</summary>
public sealed class LocalLibraryScanner
{
    private static readonly string[] SupportedExtensions = [".mp3", ".flac", ".m4a", ".ogg", ".opus", ".wav", ".wma"];

    private static ReplayGainInfo? ReadGain(TagLib.Tag tag)
    {
        static double? Ok(double v) => double.IsFinite(v) ? v : null;
        var g = new ReplayGainInfo(Ok(tag.ReplayGainTrackGain), Ok(tag.ReplayGainAlbumGain), Ok(tag.ReplayGainTrackPeak), Ok(tag.ReplayGainAlbumPeak));
        return g.TrackGain is null && g.AlbumGain is null ? null : g;
    }

    /// <summary>The ITUNESADVISORY tag stores write: 1 or 4 is explicit, 2 is the clean edit.</summary>
    private static string? ReadAdvisory(TagLib.File file)
    {
        var value = file.GetTag(TagLib.TagTypes.Id3v2) is TagLib.Id3v2.Tag id3
            ? TagLib.Id3v2.UserTextInformationFrame.Get(id3, "ITUNESADVISORY", false)?.Text.FirstOrDefault()
            : file.GetTag(TagLib.TagTypes.Xiph) is TagLib.Ogg.XiphComment xiph ? xiph.GetFirstField("ITUNESADVISORY") : null;
        return value?.Trim() switch { "1" or "4" => "explicit", "2" => "clean", _ => null };
    }

    /// <summary>What Syncthing leaves beside the music: old versions (.stversions), half-received temporary files and the
    /// second copy it keeps after a conflict. None of them is a song or playlist of the library.</summary>
    public static bool IsSyncLeftover(string rootFolder, string path)
    {
        var parts = Path.GetRelativePath(rootFolder, path).Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var name = parts[^1];
        return parts[..^1].Contains(".stversions", StringComparer.OrdinalIgnoreCase)
            || name.StartsWith(".syncthing.", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("~syncthing~", StringComparison.OrdinalIgnoreCase)
            || name.Contains(".sync-conflict-", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>M3U / M3U8 files under the folder, as read-only local playlists.</summary>
    public IReadOnlyList<PlaylistInfo> ScanPlaylists(string rootFolder)
    {
        if (!Directory.Exists(rootFolder))
            return [];
        return Directory.EnumerateFiles(rootFolder, "*.*", SearchOption.AllDirectories)
            .Where(f => Path.GetExtension(f).ToLowerInvariant() is ".m3u" or ".m3u8" && !IsSyncLeftover(rootFolder, f))
            .Select(f => new PlaylistInfo(f, Path.GetFileNameWithoutExtension(f), M3u.Read(f).Count, TrackSource.Local, f))
            .ToList();
    }

    /// <param name="progress">How many files are read, of how many; called from the reading threads.</param>
    public IReadOnlyList<Track> Scan(string rootFolder, Action<int, int>? progress = null)
    {
        if (!Directory.Exists(rootFolder))
            return [];

        var files = Directory.EnumerateFiles(rootFolder, "*.*", SearchOption.AllDirectories)
            .Where(f => SupportedExtensions.Contains(Path.GetExtension(f).ToLowerInvariant()) && !IsSyncLeftover(rootFolder, f));

        // tags are read four files at a time; the result keeps the folder order
        var all = files.ToList();
        var read = 0;
        return all.AsParallel().AsOrdered().WithDegreeOfParallelism(4)
            .Select(f =>
            {
                var track = TryReadTrack(f);
                progress?.Invoke(Interlocked.Increment(ref read), all.Count);
                return track;
            }).Where(t => t is not null).Select(t => t!).ToList();
    }

    /// <summary>The artist as the tag has it. TagLib cuts an ID3v2.3 name at every slash, which would list AC/DC as "AC".</summary>
    public static string? Credit(TagLib.File file, string[] names) =>
        names.Length > 1 && file.GetTag(TagLib.TagTypes.Id3v2) is TagLib.Id3v2.Tag { Version: < 4 } ? string.Join("/", names) : names.FirstOrDefault();

    public static Track? ReadTrack(string filePath) => TryReadTrack(filePath);

    /// <summary>The release type a tagger wrote (MusicBrainz Picard and beets do): "album", "single", "album; live". Null when there is none.</summary>
    private static string? ReadReleaseType(TagLib.File file)
    {
        var type = file.Tag.MusicBrainzReleaseType;
        if (string.IsNullOrWhiteSpace(type) && file.GetTag(TagLib.TagTypes.Xiph) is TagLib.Ogg.XiphComment vorbis)
            type = string.Join(", ", vorbis.GetField("RELEASETYPE") is { Length: > 0 } own ? own : vorbis.GetField("MUSICBRAINZ_ALBUMTYPE"));
        if (string.IsNullOrWhiteSpace(type) && file.GetTag(TagLib.TagTypes.Id3v2) is TagLib.Id3v2.Tag id3)
            type = string.Join(", ", id3.GetFrames<TagLib.Id3v2.UserTextInformationFrame>()
                .FirstOrDefault(f => string.Equals(f.Description, "RELEASETYPE", StringComparison.OrdinalIgnoreCase))?.Text ?? []);
        return string.IsNullOrWhiteSpace(type) ? null : type.Trim();
    }

    private static Track? TryReadTrack(string filePath)
    {
        try
        {
            using var file = TagLib.File.Create(filePath);
            var tag = file.Tag;
            var title = string.IsNullOrWhiteSpace(tag.Title) ? Path.GetFileNameWithoutExtension(filePath) : tag.Title;

            return new Track
            {
                Id = filePath,
                Title = title,
                Artist = Credit(file, tag.Performers),
                Album = tag.Album,
                AlbumArtist = Credit(file, tag.AlbumArtists),
                Genre = tag.FirstGenre,
                Year = (int)tag.Year,
                Duration = file.Properties?.Duration ?? TimeSpan.Zero,
                Source = TrackSource.Local,
                Mbid = string.IsNullOrWhiteSpace(tag.MusicBrainzTrackId) ? null : tag.MusicBrainzTrackId,
                PlaybackUri = filePath,
                Size = new FileInfo(filePath).Length,
                Advisory = ReadAdvisory(file),
                ReleaseType = ReadReleaseType(file),
                AlbumTotal = (int)Math.Min(9999, tag.TrackCount * Math.Max(1, tag.DiscCount)),
                Gain = ReadGain(tag),
                Format = TrackFormat.Badge(Path.GetExtension(filePath), file.Properties?.BitsPerSample ?? 0, file.Properties?.AudioSampleRate ?? 0, file.Properties?.AudioBitrate ?? 0),
            };
        }
        catch (Exception)
        {
            // Unreadable/corrupt file: skip it rather than aborting the whole scan.
            return null;
        }
    }
}


