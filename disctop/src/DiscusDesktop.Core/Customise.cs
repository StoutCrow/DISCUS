using System.Globalization;

namespace DiscusDesktop.Core;

/// <summary>The turntable's plinth: <paramref name="Dark"/> and <paramref name="Light"/> are its two tones; <paramref name="Grain"/>
/// is how much of the wood's figure shows, 0 for paint or metal.</summary>
public sealed record DeckFinish(string Id, string Name, int Dark, int Light, double Grain);

/// <summary>The vinyl: the colour in shade and where the light lies on it.</summary>
public sealed record RecordColour(string Id, string Name, int Dark, int Light);

/// <summary>What the person can change about the look. The first of each list is the default.</summary>
public static class Customise
{
    public static readonly DeckFinish[] Finishes =
    [
        new("walnut", "Walnut", 0x33200F, 0x7A5231, 1),
        new("oak", "Oak", 0x8A6238, 0xD2A96F, 1),
        new("black", "Black", 0x0B0B0D, 0x3A3A40, 0),
        new("white", "White", 0xBDBAB3, 0xF4F2EC, 0),
        new("silver", "Silver", 0x84878E, 0xDADDE2, 0),
    ];

    public static readonly RecordColour[] Records =
    [
        new("black", "Black", 0x060607, 0xC9D2E0),
        new("red", "Red", 0x6E1014, 0xFF9C93),
        new("blue", "Blue", 0x10275C, 0x9FC0FF),
        new("green", "Green", 0x0E4527, 0x9CE6B8),
        new("amber", "Amber", 0x7A4A0C, 0xFFD98C),
        new("ivory", "Ivory", 0xC9C4B8, 0xFFFFFF),
    ];

    public static readonly (string Name, string Hex)[] Accents =
    [
        ("Red", "#C0392B"), ("Amber", "#C77F0A"), ("Green", "#2E8B57"), ("Teal", "#12868C"),
        ("Blue", "#2868C7"), ("Ultrasonic 2009", "#1E78B4"), ("Violet", "#7C55C4"), ("Rose", "#C2447A"),
    ];

    public static DeckFinish Finish(string? id) => Finishes.FirstOrDefault(f => f.Id == id) ?? Finishes[0];

    public static RecordColour Record(string? id) => Records.FirstOrDefault(r => r.Id == id) ?? Records[0];

    /// <summary>"#RRGGBB", the # optional; null for anything else.</summary>
    public static (byte R, byte G, byte B)? ParseColour(string? text)
    {
        var hex = text?.Trim().TrimStart('#');
        return hex is { Length: 6 } && int.TryParse(hex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var v)
            ? ((byte)(v >> 16), (byte)(v >> 8), (byte)v)
            : null;
    }

    /// <summary>The chosen colour, darkened (light theme) or lightened (dark theme) until it has 4.5:1 against everything it is
    /// drawn on or has drawn on it.</summary>
    public static (byte R, byte G, byte B) Readable((byte R, byte G, byte B) c, bool dark, params (byte R, byte G, byte B)[] against)
    {
        if (dark)
            return CoverColour.LightenForDark(c, against);
        for (var i = 0; i < 40 && against.Any(bg => CoverColour.Contrast(c, bg) < 4.5); i++)
            c = ((byte)(c.R * 0.9), (byte)(c.G * 0.9), (byte)(c.B * 0.9));
        return c;
    }

    /// <summary>The one way back: accent, turntable, record, icon, and everything shown again.</summary>
    public static void Reset(AppSettings s)
    {
        s.AccentColor = null;
        s.DeckFinish = Finishes[0].Id;
        s.RecordColour = Records[0].Id;
        s.IconColor = null;
        s.HiddenSidebar = [];
        s.HiddenTabs = [];
    }
}
