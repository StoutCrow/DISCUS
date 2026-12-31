using System.Text.Json;

namespace DiscusDesktop.Core;

/// <summary>Stars on local tracks: kept in the settings folder only, never sent to a server.</summary>
public sealed class LocalStars
{
    private readonly string _path;
    private readonly HashSet<string> _ids;

    public static string DefaultPath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DiscusDesktop", "local-stars.json");

    public LocalStars(string path)
    {
        _path = path;
        try
        {
            _ids = JsonSerializer.Deserialize<HashSet<string>>(File.ReadAllText(path)) ?? [];
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            _ids = [];
        }
    }

    public bool Contains(string trackId) => _ids.Contains(trackId);

    /// <summary>Takes the star off, if there is one.</summary>
    public void Clear(string trackId)
    {
        if (_ids.Remove(trackId))
            File.WriteAllText(_path, JsonSerializer.Serialize(_ids));
    }

    /// <summary>Flips the star on a local track and saves; returns the new state.</summary>
    public bool Toggle(Track track)
    {
        var on = _ids.Add(track.Id) || !_ids.Remove(track.Id);
        track.Starred = on;
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        File.WriteAllText(_path, JsonSerializer.Serialize(_ids));
        return on;
    }
}
