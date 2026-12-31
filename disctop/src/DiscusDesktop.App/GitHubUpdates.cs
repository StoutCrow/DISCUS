using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using DiscusDesktop.Core;

namespace DiscusDesktop.App;

/// <summary>Looks at the latest release of DISCUS on GitHub. A release carries the build as <c>Disctop-&lt;commit&gt;.zip</c>, the same
/// files package.ps1 puts in the update folder. A newer one is downloaded, checked against its build.json and put there, and from then
/// on "Update ready" treats it like any other build. Only a request for the public release list goes out.</summary>
internal static partial class GitHubUpdates
{
    public const string Repo = "StoutCrow/DISCUS";
    private static readonly HttpClient Http = MakeClient();

    private static HttpClient MakeClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Disctop-updater (+https://github.com/StoutCrow/DISCUS)");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }

    [GeneratedRegex(@"^Disctop-([0-9a-f]{7,40})\.zip$", RegexOptions.IgnoreCase)]
    private static partial Regex AssetName();

    private static bool Same(string a, string b) =>
        a.StartsWith(b, StringComparison.OrdinalIgnoreCase) || b.StartsWith(a, StringComparison.OrdinalIgnoreCase);

    /// <summary>Downloads a newer build when there is one. The message says what happened, in plain words.</summary>
    public static async Task<(bool Downloaded, string Message)> CheckAsync(BuildInfo current, CancellationToken ct = default)
    {
        var staging = Updater.UpdateAppFolder + ".github";
        var zip = Path.Combine(Path.GetTempPath(), "discus-github-build.zip");
        try
        {
            using var response = await Http.GetAsync($"https://api.github.com/repos/{Repo}/releases/latest", ct);
            if (response.StatusCode == HttpStatusCode.NotFound)
                return (false, "No release is published on GitHub yet.");
            if (!response.IsSuccessStatusCode)
                return (false, $"GitHub answered with an error ({(int)response.StatusCode}).");
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            string? url = null, commit = null;
            if (doc.RootElement.TryGetProperty("assets", out var assets))
                foreach (var asset in assets.EnumerateArray())
                    if (asset.TryGetProperty("name", out var name) && AssetName().Match(name.GetString() ?? "") is { Success: true } hit
                        && asset.TryGetProperty("browser_download_url", out var link))
                        (url, commit) = (link.GetString(), hit.Groups[1].Value);
            if (url is null || commit is null)
                return (false, "The latest GitHub release has no Disctop build attached.");
            if (Same(current.Commit, commit))
                return (false, "This is already the newest build on GitHub.");
            if (Updates.Read(Updater.UpdateAppFolder) is { } waiting && Same(waiting.Commit, commit))
                return (false, "The newest build from GitHub is already downloaded. Press Update ready.");

            await using (var download = await Http.GetStreamAsync(url, ct))
            await using (var file = File.Create(zip))
                await download.CopyToAsync(file, ct);
            if (Directory.Exists(staging))
                Directory.Delete(staging, true);
            ZipFile.ExtractToDirectory(zip, staging);
            if (Updates.Read(staging) is not { } build || !Updates.IsComplete(staging, build))
                return (false, "The download from GitHub was incomplete. Nothing was changed.");
            if (build.CommitTime <= current.CommitTime)
                return (false, "The build on GitHub is not newer than this one.");

            Directory.CreateDirectory(Path.GetDirectoryName(Updater.UpdateAppFolder)!);
            if (Directory.Exists(Updater.UpdateAppFolder))
                Directory.Delete(Updater.UpdateAppFolder, true);
            Directory.Move(staging, Updater.UpdateAppFolder);
            return (true, $"Build {build.Label} was downloaded from GitHub and is ready to install.");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or InvalidDataException or JsonException or UnauthorizedAccessException)
        {
            return (false, ex is HttpRequestException ? "GitHub could not be reached. Check your internet connection." : $"The GitHub update did not work: {ex.Message}");
        }
        finally
        {
            try
            {
                File.Delete(zip);
                if (Directory.Exists(staging))
                    Directory.Delete(staging, true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // cleaned up at the next check
            }
        }
    }
}
