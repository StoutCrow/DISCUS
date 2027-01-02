using System.Text.Json;

namespace DiscusDesktop.Core;

/// <summary>MilkDrop presets the person brings: Disctop ships none, as most have no stated licence. A Butterchurn pack (.js) or a
/// converted preset (.json) dropped on the window is copied into one folder. Raw .milk files need converting first.</summary>
public static class MilkDropPresets
{
    public const string PackPage = "https://github.com/jberg/butterchurn-presets";
    public const string PackFile = "https://cdn.jsdelivr.net/npm/butterchurn-presets@2.4.7/lib/butterchurnPresets.min.js";
    private const long Largest = 20 * 1024 * 1024;

    public static string Folder(string settings) => Path.Combine(settings, "milkdrop-presets");

    public static IReadOnlyList<string> Installed(string settings) =>
        Directory.Exists(Folder(settings)) ? [.. Directory.EnumerateFiles(Folder(settings)).Where(IsPreset).Order(StringComparer.OrdinalIgnoreCase)] : [];

    /// <summary>Whether a file is a pack or a preset, by what is in it and not only its name.</summary>
    public static bool IsPreset(string path)
    {
        var kind = Path.GetExtension(path).ToLowerInvariant();
        if (kind is not (".js" or ".json"))
            return false;
        try
        {
            if (new FileInfo(path) is not { Exists: true, Length: > 0 and <= Largest })
                return false;
            var text = File.ReadAllText(path);
            if (kind == ".js")
                return text.Contains("butterchurnPresets", StringComparison.Ordinal) && text.Contains("getPresets", StringComparison.Ordinal);
            using var json = JsonDocument.Parse(text);
            return json.RootElement.ValueKind == JsonValueKind.Object && json.RootElement.TryGetProperty("baseVals", out _);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return false;
        }
    }

    /// <summary>Copies those that are presets; how many.</summary>
    public static int Install(IEnumerable<string> files, string settings)
    {
        var count = 0;
        foreach (var file in files.Where(IsPreset))
        {
            Directory.CreateDirectory(Folder(settings));
            File.Copy(file, Path.Combine(Folder(settings), Path.GetFileName(file)), overwrite: true);
            count++;
        }
        return count;
    }
}