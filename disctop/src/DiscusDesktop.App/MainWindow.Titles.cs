using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using DiscusDesktop.Core;

namespace DiscusDesktop.App;

// What the user owns besides music (docs/owned-discs.md), and the games in a linked Steam account.
public partial class MainWindow
{
    private OwnedTitles? _titles;
    private SteamList? _steam;
    private TitleNotes? _notes;

    /// <summary>One store for the shelf, search and the page that adds them, like <see cref="Discs"/>.</summary>
    internal OwnedTitles Titles => _titles ??= new OwnedTitles(App.SettingsDir, App.Settings.HistoryFolder);

    internal SteamList Steam => _steam ??= new SteamList(App.SettingsDir, App.Settings.HistoryFolder, App.Settings.ShareSteamGames);

    internal TitleNotes Notes => _notes ??= new TitleNotes(App.SettingsDir, App.Settings.HistoryFolder);

    /// <summary>What is owned with its ratings, statuses and play times, as they are now.</summary>
    internal TitleBook TitleBook() => new(Titles.All(), Steam.Games, Notes, _audioBooks);

    /// <summary>The page to add something of this kind, or to change <paramref name="title"/> or what is said about a Steam game or an
    /// audiobook. <paramref name="second"/>: a show rather than a movie, a comic rather than a book.
    /// <paramref name="collection"/>: the one to add to, empty for a new one.</summary>
    internal TitleWindow ShowTitlePage(string kind, OwnedTitle? title = null, SteamGame? game = null, bool second = false, AudioBook? audio = null, string? collection = null)
    {
        var page = _pages.Find(p => p.Source is TitleWindow)?.Source as TitleWindow ?? new TitleWindow(this, _http);
        page.Open(kind, title, game, second, audio, collection);
        ShowPage(page);
        return page;
    }

    internal void TitlesChanged()
    {
        _shelf?.RefreshTitles();
        FindPosters(); // of the one just added
        FindCovers();
        FindPictures();
        CountShelfWhenIdle();
    }

    internal void ShowGames() => ShowShelf(OwnedTitle.Game);

    internal void ShowMovies() => ShowShelf(OwnedTitle.Movie);

    /// <summary>The names of the collections the user made, by name; where one is spelled two ways, the later.</summary>
    internal List<string> Collections() => Titles.All().Where(t => t.Kind == OwnedTitle.Item).GroupBy(t => OwnedTitle.Plain(t.Format))
        .Select(g => g.MaxBy(t => t.ChangedAt)!.Format).Order(StringComparer.CurrentCultureIgnoreCase).ToList();

    /// <summary>Throws what the disk throws; what was renamed before that stays renamed.</summary>
    // shortcut: writes the file once for each thing in it, fine for some hundreds; one write for all if a collection of thousands is slow
    internal void RenameCollection(string was, string name)
    {
        foreach (var title in Titles.All().Where(t => t.Kind == OwnedTitle.Item && OwnedTitle.Plain(t.Format) == OwnedTitle.Plain(was)))
        {
            var work = TitleBook().Of(title);
            var now = title with { Format = name };
            if (now.Key != title.Key && Titles.All().FirstOrDefault(t => t.Key == now.Key) is { } there) // both had it: one line for the two
                now = now with { Count = (title.Count ?? 1) + (there.Count ?? 1), Barcode = there.Barcode ?? now.Barcode, By = there.By ?? now.By };
            Titles.Correct(title, now);
            MoveBelongings(Belonging.Of(title), Belonging.Of(now));
            var shelf = TitleBook();
            if (shelf.Of(now).Key != work.Key)
                Notes.Move(work, shelf.Of(now), shelf);
        }
    }

    internal void ShowShelf(string kind, string collection = "")
    {
        CollectionWindow.StartAt(kind, collection);
        _shelf = null; // made again, at that shelf
        ShowDiscCollection();
    }

    /// <summary>False when Windows could not open it.</summary>
    internal static bool OpenInBrowser(string address)
    {
        try
        {
            Process.Start(new ProcessStartInfo(address) { UseShellExecute = true })?.Dispose();
            return true;
        }
        catch (Win32Exception)
        {
            return false;
        }
    }

    internal void ShowChoices(FrameworkElement anchor, List<(string Text, Action Run)> choices) => ShowMenu(anchor, choices);

    private List<FindEntry> TitleEntries() => Titles.All()
        .Select(t => new FindEntry(t.Title, string.Join(" · ", new[] { t.Kind == OwnedTitle.Item ? null : t.KindName, t.By, t.Year?.ToString(), t.FormatName }
            .Where(s => s is not null)), t))
        .Concat(Steam.Games.Select(g => new FindEntry(g.Title, "Game · Steam", g)))
        .Concat(FoundAudioBooks().Select(b => new FindEntry(b.Title, b.By is null ? "Audiobook" : $"Audiobook · {b.By}", b))).ToList();

    private FindRow TitleRow(FindEntry entry) => new(entry.Name, entry.Detail)
    {
        Run = () =>
        {
            LeaveForFind();
            if (entry.Target is OwnedTitle title)
                ShowTitlePage(title.Kind, title);
            else if (entry.Target is AudioBook audio)
                ShowTitlePage(OwnedTitle.Book, audio: audio);
            else
                ShowTitlePage(OwnedTitle.Game, game: (SteamGame)entry.Target);
        },
    };
}
