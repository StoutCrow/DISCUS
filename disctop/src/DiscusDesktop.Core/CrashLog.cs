using System.Text.RegularExpressions;

namespace DiscusDesktop.Core;

/// <summary>crash.log in the settings folder: what went wrong and where, for a fault that only happens on someone's own PC.</summary>
public static partial class CrashLog
{
    private const long Most = 256 * 1024;

    public static string PathIn(string settingsDir) => Path.Combine(settingsDir, "crash.log");

    public static void Write(string settingsDir, Exception error)
    {
        try
        {
            Directory.CreateDirectory(settingsDir);
            var path = PathIn(settingsDir);
            if (File.Exists(path) && new FileInfo(path).Length > Most)
                File.Move(path, path + ".old", overwrite: true);
            File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}\n{Clean(error.ToString())}\n\n");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // nowhere to write it: the fault itself still gets handled
        }
    }

    /// <summary>A server address carries the sign-in after its "?": none of that is kept.</summary>
    public static string Clean(string text) => Query().Replace(text, "$1?...");

    [GeneratedRegex(@"(https?://[^\s?'""]+)\?[^\s'""]*")]
    private static partial Regex Query();
}
