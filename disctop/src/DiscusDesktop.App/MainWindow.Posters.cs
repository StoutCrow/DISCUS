using System.IO;
using System.Net.Http;
using DiscusDesktop.Core;

namespace DiscusDesktop.App;

// Posters of the owned movies and shows, from TMDB with the person's own token. The token is only in Windows Credential Manager.
public partial class MainWindow
{
    private const string PosterName = "tmdb";

    private PosterList? _posters;
    private HttpClient? _posterHttp;
    private CancellationTokenSource? _findingPosters;

    /// <summary>What the last look for posters ended with, when that was not well.</summary>
    internal string? PosterProblem { get; private set; }

    /// <summary>TMDB no longer takes the saved token, so another one can be entered.</summary>
    internal bool PosterRefused { get; private set; }

    internal static string? PosterToken => CredentialStore.Read(PosterName, PosterName);

    /// <summary>Made at the start, which throws away what is older than TMDB allows, also when the shelf is never opened.</summary>
    private PosterList Posters => _posters ??= new PosterList(App.SettingsDir);

    private static string Tmdb(string real) =>
#if DEBUG
        Environment.GetEnvironmentVariable("DISCUS_TMDB_URL") is { Length: > 0 } test ? test : // automated checks ask a mock
#endif
        real;

    /// <summary>The address of its poster, or null for the plain case.</summary>
    internal string? PosterOf(OwnedTitle title) => title.Kind == OwnedTitle.Movie && Posters.Of(title) is { } path
        ? $"{Tmdb(PosterClient.Pictures)}t/p/w342{path}" : null;

    /// <summary>Checks the token with TMDB, then keeps it. Throws a <see cref="PosterException"/>, or an InvalidOperationException when
    /// Windows did not save it.</summary>
    internal async Task LinkPostersAsync(string token, CancellationToken ct)
    {
        await NewPosterClient(token).CheckAsync(ct);
        CredentialStore.Save(PosterName, PosterName, token);
        _findingPosters?.Cancel(); // one with the old token
        _findingPosters = null;
        PosterRefused = false;
        FindPosters();
    }

    /// <summary>Removes the token and all that TMDB said. False when Windows did not remove the token.</summary>
    internal bool UnlinkPosters()
    {
        _findingPosters?.Cancel();
        (PosterProblem, PosterRefused) = (null, false);
        CredentialStore.Delete(PosterName);
        try
        {
            Posters.Forget();
        }
        finally
        {
            _shelf?.RefreshTitles();
        }
        return PosterToken is null;
    }

    /// <summary>TMDB's number for it from Wikidata, when the line names its Wikidata item; null when there is none or Wikidata
    /// cannot be reached, and the poster is then looked for by name. Only the Wikidata number is sent.</summary>
    private async Task<int?> TmdbNumber(OwnedTitle title, CancellationToken ct)
    {
        if (title.Wikidata is not { } item)
            return null;
#if DEBUG
        if (Environment.GetEnvironmentVariable("DISCUS_TMDB_URL") is { Length: > 0 })
            return null; // automated checks ask a mock, never Wikidata
#endif
        try
        {
            return await TitleLookup.TmdbAsync(_http, item, title.Tv == true, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or System.Text.Json.JsonException || ex is TaskCanceledException && !ct.IsCancellationRequested)
        {
            return null;
        }
    }

    private PosterClient NewPosterClient(string token) =>
        // a client of its own that follows no redirect, which would hand the token to another address
        new(_posterHttp ??= SteamClient.NewHttp(), token, Tmdb(PosterClient.Api));

    /// <summary>Asks TMDB about the movies and shows it was not asked about yet, one after the other, and puts what it finds on the
    /// shelf. Does nothing without a token.</summary>
    internal async void FindPosters()
    {
        if (_findingPosters is not null || PosterToken is not { } token)
            return;
        var finding = _findingPosters = new CancellationTokenSource();
        (PosterProblem, PosterRefused) = (null, false);
        try
        {
            Posters.Expire();
            var client = NewPosterClient(token);
            var since = 0;
            while (Titles.All().FirstOrDefault(t => t.Kind == OwnedTitle.Movie && Posters.Needs(t)) is { } title)
            {
                var path = await client.FindAsync(title, finding.Token, await TmdbNumber(title, finding.Token));
                if (finding.IsCancellationRequested)
                    return;
                Posters.Set(title, path);
                if (++since % 20 != 0)
                    continue;
                Posters.Save();
                _shelf?.RefreshTitles();
            }
            if (since == 0)
                return;
            Posters.Save();
            _shelf?.RefreshTitles();
        }
        catch (OperationCanceledException)
        {
            // unlinked meanwhile
        }
        catch (Exception ex) when (ex is PosterException or IOException or UnauthorizedAccessException)
        {
            PosterRefused = ex is PosterException { Refused: true };
            PosterProblem = ex is PosterException ? ex.Message : $"The posters could not be saved: {ex.Message}";
            _shelf?.RefreshTitles(); // those found before it, and what went wrong
        }
        finally
        {
            if (_findingPosters == finding)
                _findingPosters = null;
        }
    }
}
