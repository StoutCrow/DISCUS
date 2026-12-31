using System.ComponentModel;
using System.Diagnostics;
using System.Net.Http;
using System.Text.Json;

namespace DiscusDesktop.Core.Metadata;

/// <summary>Best recording match returned by AcoustID.</summary>
public sealed record AcoustIdMatch(string Title, string Artist, string? Album, int? Year, string RecordingId, double Score);

/// <summary>Outcome of an AcoustID audio-fingerprint lookup.</summary>
public sealed record AcoustIdResult(AcoustIdMatch? Match, string? Error);

/// <summary>Identifies local audio files by acoustic fingerprint via <c>fpcalc</c> and the AcoustID v2 API.</summary>
public sealed class AcoustIdClient(HttpClient http, string? apiKey = null)
{
    private const string LookupUrl = "https://api.acoustid.org/v2/lookup";
    private const string DefaultApiKey = "cSpUJKpD"; // public AcoustID sample client key; callers may supply their own

    private readonly string _apiKey = string.IsNullOrWhiteSpace(apiKey) ? DefaultApiKey : apiKey;

    /// <summary>Fingerprints <paramref name="audioPath"/> with <c>fpcalc</c> and queries AcoustID for the best match.</summary>
    public async Task<AcoustIdResult> IdentifyAsync(string audioPath, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(audioPath) || !File.Exists(audioPath))
            return new AcoustIdResult(null, "Audio file not found.");

        var (duration, fingerprint, fpError) = await RunFpcalcAsync(audioPath, ct).ConfigureAwait(false);
        if (fpError is not null || fingerprint is null || duration <= 0)
            return new AcoustIdResult(null, fpError ?? "Could not compute audio fingerprint.");

        using var body = new FormUrlEncodedContent(
        [
            new KeyValuePair<string, string>("client", _apiKey),
            new KeyValuePair<string, string>("duration", duration.ToString()),
            new KeyValuePair<string, string>("fingerprint", fingerprint),
            new KeyValuePair<string, string>("meta", "recordings releasegroups compress"),
        ]);

        try
        {
            using var response = await http.PostAsync(LookupUrl, body, ct).ConfigureAwait(false);
            var json = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                return new AcoustIdResult(null, $"AcoustID returned {(int)response.StatusCode}.");

            return ParseLookupResult(json);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return new AcoustIdResult(null, $"AcoustID lookup failed: {ex.Message}");
        }
    }

    /// <summary>Parses an AcoustID <c>/v2/lookup</c> JSON payload and returns the best match, if any.</summary>
    public static AcoustIdMatch? ParseLookupResponse(string json) => ParseLookupResult(json).Match;

    /// <summary>Parses an AcoustID <c>/v2/lookup</c> JSON payload into a match or error.</summary>
    public static AcoustIdResult ParseLookupResult(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return new AcoustIdResult(null, "Empty response from AcoustID.");

        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.TryGetProperty("status", out var statusEl) && statusEl.GetString() == "error")
            {
                var msg = root.TryGetProperty("error", out var errEl) && errEl.TryGetProperty("message", out var mEl)
                    ? mEl.GetString()
                    : "AcoustID returned an error.";
                return new AcoustIdResult(null, msg ?? "AcoustID returned an error.");
            }

            if (!root.TryGetProperty("results", out var results) || results.ValueKind != JsonValueKind.Array)
                return new AcoustIdResult(null, null);

            AcoustIdMatch? best = null;
            foreach (var result in results.EnumerateArray())
            {
                var score = result.TryGetProperty("score", out var sEl) && sEl.TryGetDouble(out var s) ? s : 0.0;
                if (!result.TryGetProperty("recordings", out var recs) || recs.ValueKind != JsonValueKind.Array)
                    continue;

                foreach (var rec in recs.EnumerateArray())
                {
                    var recId = Str(rec, "id");
                    var title = Str(rec, "title");
                    if (string.IsNullOrWhiteSpace(recId) || string.IsNullOrWhiteSpace(title))
                        continue;

                    var artist = JoinArtists(rec);
                    var (album, year) = PickReleaseGroup(rec);
                    var candidate = new AcoustIdMatch(title, artist, album, year, recId, score);

                    if (best is null || IsBetter(candidate, best))
                        best = candidate;
                }
            }

            return new AcoustIdResult(best, null);
        }
        catch (JsonException ex)
        {
            return new AcoustIdResult(null, $"Invalid AcoustID response: {ex.Message}");
        }
    }

    private static bool IsBetter(AcoustIdMatch candidate, AcoustIdMatch current)
    {
        if (Math.Abs(candidate.Score - current.Score) > 0.01)
            return candidate.Score > current.Score;

        static int Richness(AcoustIdMatch m) =>
            (string.IsNullOrWhiteSpace(m.Artist) ? 0 : 1)
            + (string.IsNullOrWhiteSpace(m.Album) ? 0 : 1)
            + (m.Year is null ? 0 : 1);

        return Richness(candidate) > Richness(current);
    }

    private static string JoinArtists(JsonElement rec)
    {
        if (!rec.TryGetProperty("artists", out var artists) || artists.ValueKind != JsonValueKind.Array)
            return "";

        var parts = new List<string>();
        foreach (var a in artists.EnumerateArray())
        {
            var name = Str(a, "name");
            if (string.IsNullOrWhiteSpace(name))
                continue;
            parts.Add(name);
            var join = Str(a, "joinphrase");
            if (!string.IsNullOrEmpty(join))
                parts.Add(join);
        }

        return string.Concat(parts).Trim();
    }

    private static (string? Album, int? Year) PickReleaseGroup(JsonElement rec)
    {
        if (!rec.TryGetProperty("releasegroups", out var groups) || groups.ValueKind != JsonValueKind.Array)
            return (null, null);

        string? fallbackTitle = null;
        int? fallbackYear = null;

        foreach (var rg in groups.EnumerateArray())
        {
            var title = Str(rg, "title");
            if (string.IsNullOrWhiteSpace(title))
                continue;

            var year = ExtractYear(rg);
            var type = Str(rg, "type");
            if (string.Equals(type, "Album", StringComparison.OrdinalIgnoreCase))
                return (title, year);

            fallbackTitle ??= title;
            fallbackYear ??= year;
        }

        return (fallbackTitle, fallbackYear);
    }

    private static int? ExtractYear(JsonElement rg)
    {
        foreach (var prop in new[] { "year", "first-release-date", "date" })
        {
            if (!rg.TryGetProperty(prop, out var el))
                continue;
            if (el.ValueKind == JsonValueKind.Number && el.TryGetInt32(out var y) && y is >= 1000 and <= 9999)
                return y;
            if (el.ValueKind == JsonValueKind.String && el.GetString() is { Length: >= 4 } str
                && int.TryParse(str[..4], out var parsed) && parsed is >= 1000 and <= 9999)
                return parsed;
        }
        return null;
    }

    private static string? Str(JsonElement el, string prop) =>
        el.TryGetProperty(prop, out var val) && val.ValueKind == JsonValueKind.String ? val.GetString() : null;

    /// <summary>Locates <c>fpcalc</c> in <see cref="AppContext.BaseDirectory"/> or <c>PATH</c> and extracts duration and fingerprint.</summary>
    public static async Task<(int DurationSec, string? Fingerprint, string? Error)> RunFpcalcAsync(string audioPath, CancellationToken ct = default)
    {
        var exe = ResolveFpcalcPath();
        var psi = new ProcessStartInfo(exe)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        psi.ArgumentList.Add("-json");
        psi.ArgumentList.Add(audioPath);

        try
        {
            using var proc = Process.Start(psi);
            if (proc is null)
                return (0, null, "fpcalc.exe is not installed yet. Place fpcalc.exe in the app folder or add it to PATH.");

            var stdoutTask = proc.StandardOutput.ReadToEndAsync(ct);
            var stderrTask = proc.StandardError.ReadToEndAsync(ct);
            await proc.WaitForExitAsync(ct).ConfigureAwait(false);
            var stdout = await stdoutTask.ConfigureAwait(false);
            var stderr = await stderrTask.ConfigureAwait(false);

            if (proc.ExitCode != 0)
            {
                var detail = string.IsNullOrWhiteSpace(stderr) ? $"exit code {proc.ExitCode}" : stderr.Trim();
                return (0, null, $"fpcalc failed: {detail}");
            }

            return ParseFpcalcOutput(stdout);
        }
        catch (Exception ex) when (ex is Win32Exception or FileNotFoundException)
        {
            return (0, null, "fpcalc.exe is not installed yet. Place fpcalc.exe in the app folder or add it to PATH.");
        }
    }

    internal static (int DurationSec, string? Fingerprint, string? Error) ParseFpcalcOutput(string output)
    {
        if (string.IsNullOrWhiteSpace(output))
            return (0, null, "fpcalc produced no output.");

        var trimmed = output.Trim();
        if (trimmed.StartsWith('{'))
        {
            try
            {
                using var doc = JsonDocument.Parse(trimmed);
                var root = doc.RootElement;
                var dur = root.TryGetProperty("duration", out var dEl) && dEl.TryGetDouble(out var d) ? (int)Math.Round(d) : 0;
                var fp = Str(root, "fingerprint");
                if (dur > 0 && !string.IsNullOrWhiteSpace(fp))
                    return (dur, fp, null);
            }
            catch (JsonException)
            {
                // fall through to key=value parsing
            }
        }

        int kvDur = 0;
        string? kvFp = null;
        foreach (var line in trimmed.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (line.StartsWith("DURATION=", StringComparison.OrdinalIgnoreCase)
                && double.TryParse(line["DURATION=".Length..], System.Globalization.CultureInfo.InvariantCulture, out var d))
                kvDur = (int)Math.Round(d);
            else if (line.StartsWith("FINGERPRINT=", StringComparison.OrdinalIgnoreCase))
                kvFp = line["FINGERPRINT=".Length..].Trim();
        }

        return kvDur > 0 && !string.IsNullOrWhiteSpace(kvFp)
            ? (kvDur, kvFp, null)
            : (0, null, "Could not parse fpcalc output.");
    }

    private static string ResolveFpcalcPath()
    {
        var baseDir = AppContext.BaseDirectory;
        foreach (var name in new[] { "fpcalc.exe", "fpcalc" })
        {
            var candidate = Path.Combine(baseDir, name);
            if (File.Exists(candidate))
                return candidate;
        }
        return OperatingSystem.IsWindows() ? "fpcalc.exe" : "fpcalc";
    }
}
