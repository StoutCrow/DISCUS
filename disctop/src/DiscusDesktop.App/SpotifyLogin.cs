using System.Diagnostics;
using System.Net.Http;
using DiscusDesktop.Core.Sync;

namespace DiscusDesktop.App;

/// <summary>The one Spotify sign-in: the client ID in settings, the refresh token in Credential Manager.</summary>
internal static class SpotifyLogin
{
    public const string Name = "spotify"; // its name in Credential Manager

    /// <summary>Uses the saved sign-in, or opens the browser for one. <paramref name="say"/> shows what to do meanwhile.</summary>
    public static async Task<SpotifyPlaylists> ConnectAsync(HttpClient http, string clientId, Action<string> say, CancellationToken ct)
    {
        if (clientId.Length == 0 || !clientId.All(char.IsAsciiLetterOrDigit))
            throw new SyncException("Paste the client ID of your Spotify app. It is letters and numbers.");
        App.Settings.SpotifyClientId = clientId;
        App.SaveSettings();
        var token = CredentialStore.Read(Name, clientId);
        if (token is null)
        {
            say("Allow Disctop in the browser window that opened.");
            // long enough to sign in, not so long that a closed tab locks the window for good
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(TimeSpan.FromMinutes(3));
            token = await SpotifyAuth.SignInAsync(http, clientId,
                page => Process.Start(new ProcessStartInfo(page) { UseShellExecute = true }), limit.Token);
            Keep(clientId, token);
            say("Reading...");
        }
        return new SpotifyPlaylists(http, clientId, token, fresh => Keep(clientId, fresh));
    }

    private static void Keep(string clientId, string token)
    {
        try
        {
            CredentialStore.Save(Name, clientId, token);
        }
        catch (InvalidOperationException ex)
        {
            throw new SyncException($"The sign-in could not be saved: {ex.Message}");
        }
    }
}