using System.Text.Json;

namespace DiscusDesktop.Core;

/// <summary>A game discovered from a local Epic Games Launcher manifest (<c>*.item</c>).</summary>
public sealed record EpicGame(
    string AppName,
    string Title,
    string? CatalogNamespace = null,
    string? CatalogItemId = null,
    string? InstallLocation = null,
    int? Minutes = null);

/// <summary>Scans local Epic Games Launcher manifests and merges discovered games into <see cref="OwnedTitles"/>.</summary>
public static class EpicGames
{
    public static string DefaultManifestsDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        "Epic", "EpicGamesLauncher", "Data", "Manifests");

    /// <summary>Scans <paramref name="manifestsDir"/> (or <see cref="DefaultManifestsDir"/>) for <c>*.item</c> JSON manifests.</summary>
    public static IReadOnlyList<EpicGame> Scan(string? manifestsDir = null)
    {
        var dir = string.IsNullOrWhiteSpace(manifestsDir) ? DefaultManifestsDir : manifestsDir;
        if (!Directory.Exists(dir))
            return [];

        var games = new Dictionary<string, EpicGame>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in Directory.EnumerateFiles(dir, "*.item"))
        {
            try
            {
                using var stream = File.OpenRead(file);
                using var doc = JsonDocument.Parse(stream);
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                    continue;

                if (root.TryGetProperty("bIsApplication", out var isApp) && isApp.ValueKind == JsonValueKind.False)
                    continue;

                var title = StringProp(root, "DisplayName");
                if (string.IsNullOrWhiteSpace(title))
                    continue;

                var appName = StringProp(root, "AppName") ?? Path.GetFileNameWithoutExtension(file);
                var ns = StringProp(root, "CatalogNamespace");
                var itemId = StringProp(root, "CatalogItemId");
                var installLocation = StringProp(root, "InstallLocation");
                var minutes = IntProp(root, "MinutesPlayed")
                    ?? (IntProp(root, "PlayTimeSeconds") is { } secs && secs > 0 ? Math.Max(1, secs / 60) : null);

                games.TryAdd(appName, new EpicGame(appName, title, ns, itemId, installLocation, minutes is > 0 ? minutes : null));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                // Skip unreadable or malformed manifest files.
            }
        }

        return games.Values
            .OrderBy(g => g.Title, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    /// <summary>Merges discovered Epic Games into <paramref name="titles"/> (<c>Game</c>, <c>PC</c>) and optional play times into
    /// <paramref name="notes"/> without duplicating existing entries.</summary>
    public static (int Added, int Total) Sync(IReadOnlyList<EpicGame> games, OwnedTitles titles, TitleNotes notes)
    {
        var existing = titles.All()
            .Where(t => t.Kind == OwnedTitle.Game && OwnedTitle.Plain(t.Format) == "pc")
            .Select(t => OwnedTitle.Plain(t.Title))
            .ToHashSet(StringComparer.Ordinal);

        var added = 0;
        foreach (var game in games)
        {
            var plain = OwnedTitle.Plain(game.Title);
            if (existing.Add(plain))
            {
                titles.Add(new OwnedTitle(OwnedTitle.Game, "PC", game.Title));
                added++;
            }
        }

        if (games.Any(g => g.Minutes is > 0))
        {
            var book = new TitleBook(titles.All(), [], notes);
            foreach (var game in games.Where(g => g.Minutes is > 0))
            {
                var work = book.Of(new OwnedTitle(OwnedTitle.Game, "PC", game.Title));
                var current = work.Times.FirstOrDefault(t => OwnedTitle.Plain(t.Name) == "epic games")?.Minutes;
                if (current != game.Minutes)
                    notes.Set(work, [TitleNote.Time("Epic Games", game.Minutes!.Value)]);
            }
        }

        return (added, games.Count);
    }

    private static string? StringProp(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String
            ? prop.GetString()?.Trim() is { Length: > 0 } s ? s : null
            : null;

    private static int? IntProp(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.Number && prop.TryGetInt32(out var n)
            ? n
            : null;
}
