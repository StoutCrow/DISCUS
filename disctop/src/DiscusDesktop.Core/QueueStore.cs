using System.Text.Json;

namespace DiscusDesktop.Core;

/// <summary>The queue and the place in it, kept for the next start. A server song's address carries the login, so it is
/// never written: it comes back empty and is built again when the song is played.</summary>
public static class QueueStore
{
    public sealed record Saved(IReadOnlyList<Track> Tracks, int Index, TimeSpan Position);

    /// <summary>A song as it is written to disk (the queue and the play history): everything but a server address.</summary>
    public sealed record Entry(string Id, string Title, string? Artist, string? Album, string? Genre, double Seconds, bool Local,
        string? CoverArtId, string? ArtistId, string? AlbumId, ReplayGainInfo? Gain, string? Format,
        bool Starred = false, int Rating = 0, string? Mbid = null, string? AlbumArtist = null)
    {
        public static Entry From(Track t) => new(t.Id, t.Title, t.Artist, t.Album, t.Genre, t.Duration.TotalSeconds,
            t.Source == TrackSource.Local, t.CoverArtId, t.ArtistId, t.AlbumId, t.Gain, t.Format, t.Starred, t.Rating, t.Mbid, t.AlbumArtist);

        public Track ToTrack() => new()
        {
            Id = Id, Title = Title, Artist = Artist, Album = Album, Genre = Genre,
            Duration = TimeSpan.FromSeconds(Seconds), Source = Local ? TrackSource.Local : TrackSource.Server,
            PlaybackUri = Local ? Id : "", CoverArtId = CoverArtId, ArtistId = ArtistId, AlbumId = AlbumId,
            Gain = Gain, Format = Format, Starred = Starred, Rating = Rating, Mbid = Mbid, AlbumArtist = AlbumArtist,
        };
    }

    private sealed record Contents(string? Server, int Index, double Seconds, List<Entry> Tracks);

    public static void Save(string path, string? server, IReadOnlyList<Track> tracks, int index, TimeSpan position)
    {
        try
        {
            var entries = tracks.Select(Entry.From).ToList();
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(new Contents(server, index, position.TotalSeconds, entries)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>Null when there is nothing to bring back. Server songs saved for another server are left out.</summary>
    public static Saved? Load(string path, string? server)
    {
        try
        {
            var c = JsonSerializer.Deserialize<Contents>(File.ReadAllText(path));
            if (c?.Tracks is not { Count: > 0 })
                return null;
            var tracks = new List<Track>();
            var index = -1;
            var position = TimeSpan.Zero;
            for (var i = 0; i < c.Tracks.Count; i++)
            {
                var e = c.Tracks[i];
                if (!e.Local && (server is null || server != c.Server))
                    continue;
                if (i == c.Index)
                {
                    index = tracks.Count;
                    position = TimeSpan.FromSeconds(c.Seconds);
                }
                tracks.Add(e.ToTrack());
            }
            return tracks.Count == 0 ? null : new Saved(tracks, Math.Max(0, index), position);
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}