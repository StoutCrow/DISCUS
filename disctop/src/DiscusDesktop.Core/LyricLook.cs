namespace DiscusDesktop.Core;

public enum LyricColour { Player, Cover, Own }
public enum LyricAlign { Player, Left, Centre, Right }
public enum LyricFont { Player, Sans, Serif, Typewriter }
public enum LyricMotionLevel { Full, Calm, Off }
public enum LyricGlow { Off, Soft, Strong }

/// <summary>The Lyrics page in Settings. The phone app has the same names, order and start values.</summary>
public sealed class LyricSettings
{
    public const int Smallest = 70, Largest = 160, MostOffsetMs = 2000;

    public int SizePercent { get; set; } = 100;
    public LyricColour Colour { get; set; }
    /// <summary>For <see cref="LyricColour.Own">My own</see>, as RRGGBB.</summary>
    public int OwnColour { get; set; } = 0xFFC877;
    public LyricAlign Align { get; set; }
    /// <summary>Lights the words as they are sung; off lights the whole line.</summary>
    public bool Words { get; set; } = true;
    /// <summary>Later when positive: for lyrics that run ahead of the music.</summary>
    public int OffsetMs { get; set; }
    /// <summary>How many lines are shown, or 0 for as many as fit.</summary>
    public int Lines { get; set; }
    public LyricFont Font { get; set; }
    public LyricMotionLevel Motion { get; set; }
    public LyricGlow Glow { get; set; } = LyricGlow.Soft;
    public bool Blur { get; set; } = true;

    /// <summary>The same with everything a hand-edited or newer file may hold brought into range.</summary>
    public LyricSettings Checked() => new()
    {
        SizePercent = Math.Clamp(SizePercent, Smallest, Largest),
        Colour = Known(Colour, LyricColour.Player),
        OwnColour = OwnColour & 0xFFFFFF,
        Align = Known(Align, LyricAlign.Player),
        Words = Words,
        OffsetMs = Math.Clamp(OffsetMs, -MostOffsetMs, MostOffsetMs),
        Lines = Lines is 1 or 3 or 5 or 7 ? Lines : 0,
        Font = Known(Font, LyricFont.Player),
        Motion = Known(Motion, LyricMotionLevel.Full),
        Glow = Known(Glow, LyricGlow.Soft),
        Blur = Blur,
    };

    private static T Known<T>(T value, T otherwise) where T : struct, Enum => Enum.IsDefined(value) ? value : otherwise;

    /// <summary>The Timing setting in words.</summary>
    public static string OffsetText(int ms) => ms == 0 ? "On time" : FormattableString.Invariant($"{Math.Abs(ms) / 1000.0:0.0} s {(ms > 0 ? "later" : "earlier")}");
}

/// <summary>Where the lyrics are shown: colours as RRGGBB. <see cref="Display"/>: on the display of a machine, which has its own
/// colours, a steady glow and no blur.</summary>
public sealed record LyricHost(int Lit, int Quiet, int Background, int? Cover, double FontSize, LyricAlign Align, bool Display = false);

/// <summary>What the lyrics look like in one place, worked out from the settings and that place. <see cref="Steady"/>: what was sung keeps
/// glowing, as the segments of a display do.</summary>
public sealed record LyricLook(
    int Lit, int Quiet, int Halo, double GlowStrength, double FontSize, LyricAlign Align, LyricFont Font, int Lines, bool Words,
    LyricMotionLevel Motion, bool Blur, TimeSpan Offset, bool Steady)
{
    public static LyricLook From(LyricSettings s, LyricHost host)
    {
        int? chosen = s.Colour switch
        {
            LyricColour.Cover => host.Cover,
            LyricColour.Own => s.OwnColour,
            _ => null,
        };
        var lit = chosen is { } c ? Readable(c, host.Background) : host.Lit;
        return new LyricLook(
            lit,
            chosen is null ? host.Quiet : Mix(lit, host.Background, 0.4),
            chosen is null && !host.Display ? host.Cover ?? host.Lit : lit,
            s.Glow switch { LyricGlow.Off => 0, LyricGlow.Strong => 1, _ => 0.6 },
            Math.Round(host.FontSize * s.SizePercent / 100, 1),
            s.Align != LyricAlign.Player ? s.Align : host.Align,
            s.Font,
            s.Lines,
            s.Words,
            s.Motion,
            s.Blur && !host.Display,
            TimeSpan.FromMilliseconds(s.OffsetMs),
            host.Display);
    }

    /// <summary>How visible a line is because of <see cref="Lines"/>, this many lines from the one in focus: 1 or 0, and in between
    /// while the focus moves.</summary>
    public double Shown(double away) => Lines == 0 ? 1 : Math.Clamp((Lines + 1) / 2.0 - Math.Abs(away), 0, 1);

    /// <summary><paramref name="t"/> of the way from one colour to the other.</summary>
    public static int Mix(int a, int b, double t)
    {
        static int One(int a, int b, int shift, double t) => (int)Math.Round(((a >> shift) & 255) * (1 - t) + ((b >> shift) & 255) * t) << shift;
        return One(a, b, 16, t) | One(a, b, 8, t) | One(a, b, 0, t);
    }

    /// <summary>The colour, moved towards white (black on a light background) until it can be read.</summary>
    private static int Readable(int colour, int background)
    {
        static (byte, byte, byte) Parts(int c) => ((byte)(c >> 16), (byte)(c >> 8), (byte)c);
        var goal = CoverColour.Luminance(Parts(background)) < 0.18 ? 0xFFFFFF : 0;
        for (var i = 0; i <= 20; i++)
        {
            var c = Mix(colour, goal, i / 20.0);
            if (CoverColour.Contrast(Parts(c), Parts(background)) >= 4.5)
                return c;
        }
        return goal;
    }
}
