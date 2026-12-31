namespace DiscusDesktop.Core;

/// <summary>What the app needs to know about one kind of <see cref="OwnedTitle"/> (docs/owned-discs.md, "Kinds").</summary>
/// <param name="Formats">As saved and as shown; empty when the format is a name that is typed.</param>
/// <param name="Offered">Names offered where the format is typed.</param>
/// <param name="By">What the line under the title is called, or null when this kind has none.</param>
/// <param name="Statuses">As saved and as shown; empty when this kind has none.</param>
public sealed record ShelfKind(string Word, string Shelf, string One, string Many, string FormatLabel,
    IReadOnlyList<(string Word, string Name)> Formats, IReadOnlyList<string> Offered, string? By, IReadOnlyList<(string Word, string Name)> Statuses)
{
    public static readonly IReadOnlyList<ShelfKind> All =
    [
        new(OwnedTitle.Movie, "Movies & TV", "Movie", "movies", "Format", OwnedTitle.MovieFormats, [], null,
            [("planned", "Want to watch"), ("started", "Watching"), ("finished", "Watched"), ("stopped", "Stopped")]),
        new(OwnedTitle.Game, "Games", "Game", "games", "Machine", [], OwnedTitle.Machines, "Made by",
            [("planned", "Want to play"), ("started", "Playing"), ("finished", "Finished"), ("stopped", "Stopped")]),
        new(OwnedTitle.Book, "Books", "Book", "books", "Format",
            [("paperback", "Paperback"), ("hardcover", "Hardcover"), ("issue", "Single issue"), ("ebook", "E-book"), ("audiobook", "Audiobook")], [], "Author",
            [("planned", "Want to read"), ("started", "Reading"), ("finished", "Read"), ("stopped", "Stopped")]),
        new(OwnedTitle.BoardGame, "Board games", "Board game", "board games", "Type", [("game", "Game"), ("expansion", "Expansion")], [], "Maker",
            [("planned", "Want to play"), ("started", "Playing"), ("finished", "Played"), ("stopped", "Stopped")]),
        new(OwnedTitle.Console, "Devices", "Console", "consoles", "Type",
            [("console", "Console"), ("handheld", "Handheld"), ("accessory", "Accessory")], [], "Maker", []),
        new(OwnedTitle.Tech, "Devices", "Device", "devices", "Type",
            [("phone", "Phone"), ("computer", "Computer"), ("tablet", "Tablet"), ("player", "Player"), ("audio", "Audio"), ("other", "Other")], [], "Maker", []),
        new(OwnedTitle.Card, "Trading cards", "Card", "cards", "Card game or sport", [],
            ["Pokémon", "Magic: The Gathering", "Yu-Gi-Oh!", "One Piece", "Lorcana", "Digimon", "Star Wars: Unlimited", "Baseball", "Basketball",
                "Football", "Hockey", "Soccer"], null, []),
        new(OwnedTitle.Item, "Collections", "Item", "things", "Collection", [], [], "Maker", []),
    ];

    private static readonly ShelfKind Disc = new(OwnedTitle.Disc, "Music discs", "Disc", "discs", "Format",
        [("record", "Record"), ("cd", "CD"), ("tape", "Tape")], [], "Artist", []);

    /// <summary>One for each shelf. Consoles stand among the devices: two kinds in the files, as the phone reads them, and one shelf.</summary>
    public static readonly IReadOnlyList<ShelfKind> Shelves = All.Where(k => k.Word != OwnedTitle.Console).ToList();

    /// <summary>Every type of device, whichever of the two kinds it is saved as.</summary>
    public static readonly IReadOnlyList<(string Word, string Name)> DeviceFormats = [.. Of(OwnedTitle.Console).Formats, .. Of(OwnedTitle.Tech).Formats];

    public static bool IsDevice(string kind) => kind is OwnedTitle.Console or OwnedTitle.Tech;

    /// <summary>The kind whose shelf shows this one.</summary>
    public static string ShelfOf(string kind) => kind == OwnedTitle.Console ? OwnedTitle.Tech : kind;

    /// <summary>The kind a device of this type is saved as. One already there keeps its kind while its type stays as it was.</summary>
    public static string KindFor(string kind, string format, OwnedTitle? was = null) => !IsDevice(kind) ? kind
        : was is not null && was.Format == format ? was.Kind
        : Of(OwnedTitle.Console).Formats.Any(f => f.Word == format) ? OwnedTitle.Console : OwnedTitle.Tech;

    /// <summary>A phone or a console is not rated, and a disc has the ratings of its songs. A rating saved before stays in the file.</summary>
    public static bool HasRating(string kind) => !IsDevice(kind) && kind != OwnedTitle.Disc;

    public static bool Known(string? kind) => All.Any(k => k.Word == kind);

    public static ShelfKind Of(string kind) => kind == OwnedTitle.Disc ? Disc : All.First(k => k.Word == kind);
}