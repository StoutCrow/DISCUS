using System.Text.RegularExpressions;
using System.Windows.Media;
using DiscusDesktop.Core;

namespace DiscusDesktop.App;

/// <summary>Line drawings of each kind of thing on the shelves, for those without a picture. On a field of 24 by 24, drawn with a round pen;
/// "M8,8 V8.01" is a dot.</summary>
internal static partial class ShelfIcons
{
    private const string Reels = " M8,10 A2.5,2.5 0 1 1 7.99,10 Z M16,10 A2.5,2.5 0 1 1 15.99,10 Z", Disc = "M12,2.5 A9.5,9.5 0 1 1 11.99,2.5 Z M12,9.5 A2.5,2.5 0 1 1 11.99,9.5 Z";

    private static readonly Dictionary<string, string> Drawn = new()
    {
        ["film"] = "M3,10 H21 V20.5 H3 Z M3,10 L2.6,6.2 L20.2,3 L20.9,6.6 Z M8.2,5.2 L10.2,8.7 M13.6,4.2 L15.6,7.7",
        ["tv"] = "M2.5,5 H21.5 V17 H2.5 Z M12,17 V20.5 M7.5,20.5 H16.5",
        ["vhs"] = "M2,5.5 H22 V18.5 H2 Z M10.5,12.5 H13.5" + Reels,
        ["disc"] = Disc + " M5.5,12 A6.5,6.5 0 0 1 12,5.5",
        ["record"] = Disc + " M12,6 A6,6 0 1 1 11.99,6 Z M12,12 V12.01",
        ["tape"] = "M3.5,5.5 H20.5 A1.5,1.5 0 0 1 22,7 V17 A1.5,1.5 0 0 1 20.5,18.5 H3.5 A1.5,1.5 0 0 1 2,17 V7 A1.5,1.5 0 0 1 3.5,5.5 Z M6.5,18.5 L7.5,16.5 H16.5 L17.5,18.5" + Reels.Replace("10", "8.7"),
        ["pad"] = "M7,6.5 H17 C20.5,6.5 22,12 22,15.5 C22,18.8 19,19.3 17.3,17 L16,15 H8 L6.7,17 C5,19.3 2,18.8 2,15.5 C2,12 3.5,6.5 7,6.5 Z M8,8.8 V12.8 M6,10.8 H10 M16.2,9.5 V9.51 M18.2,11.8 V11.81",
        ["cartridge"] = "M5,3 H19 V21 H15.5 V19 H8.5 V21 H5 Z M8,6.5 H16 V14.5 H8 Z",
        ["console"] = "M2,12.5 H22 V18.5 H2 Z M2,12.5 L5,5.5 H19 L22,12.5 M5,15.5 H11.5 M18.5,15.5 V15.51 M15.5,15.5 V15.51",
        ["handheld"] = "M7,2 H17 A1.5,1.5 0 0 1 18.5,3.5 V20.5 A1.5,1.5 0 0 1 17,22 H7 A1.5,1.5 0 0 1 5.5,20.5 V3.5 A1.5,1.5 0 0 1 7,2 Z M8.5,5 H15.5 V11 H8.5 Z M9.5,14.5 V18.5 M7.5,16.5 H11.5 M14,17.8 V17.81 M16,15.6 V15.61",
        ["phone"] = "M8,2 H16 A1.5,1.5 0 0 1 17.5,3.5 V20.5 A1.5,1.5 0 0 1 16,22 H8 A1.5,1.5 0 0 1 6.5,20.5 V3.5 A1.5,1.5 0 0 1 8,2 Z M6.5,5 H17.5 M6.5,17.5 H17.5 M12,19.8 V19.81",
        ["computer"] = "M4.5,5 H19.5 V15.5 H4.5 Z M4.5,15.5 L2,19 H22 L19.5,15.5",
        ["tablet"] = "M5.5,2 H18.5 A1.5,1.5 0 0 1 20,3.5 V20.5 A1.5,1.5 0 0 1 18.5,22 H5.5 A1.5,1.5 0 0 1 4,20.5 V3.5 A1.5,1.5 0 0 1 5.5,2 Z M11,19.3 H13",
        ["player"] = "M7,2 H17 A1.5,1.5 0 0 1 18.5,3.5 V20.5 A1.5,1.5 0 0 1 17,22 H7 A1.5,1.5 0 0 1 5.5,20.5 V3.5 A1.5,1.5 0 0 1 7,2 Z M8.3,4.8 H15.7 V10 H8.3 Z M12,12.3 A3.6,3.6 0 1 1 11.99,12.3 Z M12,15.9 V15.91",
        ["audio"] = "M4,16 V12 A8,8 0 0 1 20,12 V16 M4,14 H7.5 V20 H5.5 A1.5,1.5 0 0 1 4,18.5 Z M20,14 H16.5 V20 H18.5 A1.5,1.5 0 0 0 20,18.5 Z",
        ["chip"] = "M7,7 H17 V17 H7 Z M10.3,10.3 H13.7 V13.7 H10.3 Z M9.5,3.5 V7 M14.5,3.5 V7 M9.5,17 V20.5 M14.5,17 V20.5 M3.5,9.5 H7 M3.5,14.5 H7 M17,9.5 H20.5 M17,14.5 H20.5",
        ["die"] = "M5.5,4 H18.5 A1.5,1.5 0 0 1 20,5.5 V18.5 A1.5,1.5 0 0 1 18.5,20 H5.5 A1.5,1.5 0 0 1 4,18.5 V5.5 A1.5,1.5 0 0 1 5.5,4 Z M8.3,8.3 V8.31 M15.7,8.3 V8.31 M12,12 V12.01 M8.3,15.7 V15.71 M15.7,15.7 V15.71",
        ["more"] = "M4,8 H16 V20 H4 Z M7.3,11.3 V11.31 M12.7,16.7 V16.71 M10,14 V14.01 M19.5,2 V7.5 M16.7,4.8 H22.3",
        ["card"] = "M8,2.5 H20 V18 H8 Z M8,6 H4.5 V21.5 H16.5 V18 M14,6.5 L15.1,9 L17.8,9.3 L15.8,11.1 L16.4,13.8 L14,12.4 L11.6,13.8 L12.2,11.1 L10.2,9.3 L12.9,9 Z",
        ["book"] = "M5,4.5 A2,2 0 0 1 7,2.5 H19.5 V18 H7 A1.8,1.8 0 0 0 7,21.5 H19.5 V18 M5,4.5 V19.7 M9,7 H15.5",
        ["comic"] = "M3,3.5 H21 V16 H12 L7,21 V16 H3 Z M7,8 H17 M7,11.7 H13",
        ["box"] = "M3,7.5 L12,3 L21,7.5 V16.8 L12,21.5 L3,16.8 Z M3,7.5 L12,12 L21,7.5 M12,12 V21.5 M7.5,5.2 L16.5,9.8",
    };

    private static readonly Dictionary<string, Geometry> Made = [];

    public static readonly IReadOnlyList<(string Key, string Label)> DeviceIconCategories =
    [
        ("phone", "Phone"), ("computer", "Computer"), ("tablet", "Tablet"), ("player", "Player"),
        ("audio", "Audio"), ("console", "Console"), ("handheld", "Handheld"), ("pad", "Controller"), ("chip", "Other"),
    ];

    /// <param name="second">A TV show, or a comic.</param>
    public static Geometry Of(string kind, string? format = null, bool second = false, string? iconCategory = null)
    {
        var name = !string.IsNullOrWhiteSpace(iconCategory) && Drawn.ContainsKey(iconCategory) ? iconCategory : kind switch
        {
            OwnedTitle.Movie => second ? "tv" : format switch { "vhs" => "vhs", "digital" => "film", null => "film", _ => "disc" },
            OwnedTitle.Game => Cartridge(format) ? "cartridge" : "pad",
            OwnedTitle.Book => format == "audiobook" ? "audio" : second || format == "issue" ? "comic" : "book",
            OwnedTitle.BoardGame => format == "expansion" ? "more" : "die",
            OwnedTitle.Console => format switch { "handheld" => "handheld", "accessory" => "pad", _ => "console" },
            OwnedTitle.Tech => format switch { "phone" or "computer" or "tablet" or "player" or "audio" => format, _ => "chip" },
            OwnedTitle.Card => "card",
            OwnedTitle.Disc => format switch { "cd" => "disc", "tape" => "tape", _ => "record" },
            _ => "box",
        };
        if (!Made.TryGetValue(name, out var made))
        {
            Made[name] = made = Geometry.Parse(Dot().Replace(Drawn[name], m => $"M{m.Groups[1]},{m.Groups[2]} m-0.5,0 a0.5,0.5 0 1 1 1,0 a0.5,0.5 0 1 1 -1,0 Z"));
            made.Freeze();
        }
        return made;
    }

    [GeneratedRegex(@"M([\d.]+),([\d.]+) V[\d]*\.\d*1(?= M|$)")]
    private static partial Regex Dot();

    private static bool Cartridge(string? machine) => machine is not null && (machine.StartsWith("Game Boy", StringComparison.OrdinalIgnoreCase)
        || machine.StartsWith("Switch", StringComparison.OrdinalIgnoreCase) || machine is "NES" or "SNES" or "Nintendo 64" or "Nintendo DS" or "Nintendo 3DS" or "Mega Drive" or "PS Vita");
}
