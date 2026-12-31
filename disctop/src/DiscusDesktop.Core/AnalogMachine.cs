using static DiscusDesktop.Core.AnalogPaint;

namespace DiscusDesktop.Core;

/// <summary>Where something lies on the machine, in units.</summary>
public readonly record struct Place(double X, double Y, double Width, double Height)
{
    public double CentreX => X + Width / 2;
    public double CentreY => Y + Height / 2;
    public Place Grown(double by) => new(X - by, Y - by, Width + 2 * by, Height + 2 * by);
}

/// <summary>Where the parts of one machine are: the drawing and what answers the mouse both go by this.</summary>
public sealed record MachineLayout(
    double DeckX, double DeckY, double DeckScale, // where AnalogDecks' drawing starts, and its size
    Place Display, Place Power, Place[] Looks, Place Previous, Place Play, Place Next, Place Volume, Place Exit)
{
    public Place Of(MachineKey key) => key switch
    {
        MachineKey.Previous => Previous,
        MachineKey.Play or MachineKey.Pause => Play,
        MachineKey.Next => Next,
        MachineKey.Exit => Exit,
        _ => Looks[(int)key],
    };
}

/// <summary>The keys of a machine. The looks are in the order of <see cref="AnalogLook"/> after Cover.</summary>
public enum MachineKey
{
    Vinyl,
    Cd,
    Cassette,
    Previous,
    Play,
    Pause,
    Next,
    Exit,
}

/// <summary>Draws the machine a look plays on, 480 by 270 units: a turntable, a CD player or a tape deck, with its display, buttons
/// and volume. Same light as the parts that turn. Pure sums, safe on any thread.</summary>
public static class AnalogMachine
{
    public const double Width = 480, Height = 270;

    /// <summary>What the player's small panel shows: only the part that plays, in a housing of its own.</summary>
    public static readonly Place Small = new(0, 0, 302, 268);

    public static MachineLayout LayoutOf(AnalogLook look) => look switch
    {
        // the plain player: the cover where a machine has its deck, and flat buttons
        AnalogLook.Cover => new(34, 35, 1, new(255, 30, 198, 138), new(262, 208, 34, 28), [default, default, default],
            new(306, 178, 28, 24), new(340, 174, 32, 32), new(378, 178, 28, 24), new(412, 184, 38, 12), new(390, 214, 60, 16)),
        AnalogLook.Cassette => new(36, 4, 0.80, new(306, 22, 152, 112), new(306, 146, 34, 28),
            [new(350, 150, 34, 24), new(387, 150, 34, 24), new(424, 150, 34, 24)],
            new(30, 206, 74, 40), new(108, 206, 86, 40), new(198, 206, 74, 40), new(306, 238, 84, 12), new(400, 235, 58, 16)),
        _ => new(look == AnalogLook.Cd ? 6 : 14, 10, 1, new(306, 22, 152, 112), new(306, 146, 34, 28),
            [new(350, 150, 34, 24), new(387, 150, 34, 24), new(424, 150, 34, 24)],
            new(306, 194, 30, 28), new(340, 190, 40, 36), new(384, 194, 30, 28), new(422, 190, 36, 36), new(394, 237, 58, 15)),
    };

    /// <summary>The machine without what moves and without its keys: those are pictures of their own (<see cref="Key"/>), so that
    /// pressing one doesn't paint it all again. <paramref name="small"/> for <see cref="Small"/>.</summary>
    public static AnalogPicture Draw(AnalogLook look, bool small, double scale, DeckFinish? finish = null)
    {
        var c = small ? new Canvas(Small, scale) : new Canvas(new(0, 0, Width, Height), scale);
        var at = LayoutOf(look);
        var body = new Place(6, 4, small ? 290 : 468, 256);
        if (!small)
            Room(c);
        switch (look)
        {
            case AnalogLook.Cd:
                CdBody(c, at, body, small);
                break;
            case AnalogLook.Cassette:
                TapeBody(c, at, body, small);
                break;
            default:
                Turntable(c, at, body, small, finish ?? Customise.Finishes[0]);
                break;
        }
        if (small)
            return c.Picture();
        Display(c, at.Display);
        Rocker(c, at.Power, true);
        if (look == AnalogLook.Cassette)
            Slot(c, at.Volume);
        else
            Knob(c, at.Volume.CentreX, at.Volume.CentreY, KnobRadius(at), look == AnalogLook.Cd);
        return c.Picture();
    }

    /// <summary>One key as it looks now, with a little room round it for its shadow. The words on it are the app's.</summary>
    public static AnalogPicture Key(AnalogLook look, MachineKey key, bool pressed, double scale)
    {
        var p = LayoutOf(look).Of(key);
        var c = new Canvas(p.Grown(5), scale);
        if (look == AnalogLook.Cover)
        {
            var white = pressed ? 0xC8C8CE : 0xF4F4F6;
            if (key == MachineKey.Exit)
                c.Fill(p, (x, y) => (0xFFFFFF, (pressed ? 0.24 : 0.14) * Cover(Box(x, y, p.X, p.Y, p.Width, p.Height, p.Height / 2), c.Scale)));
            else if (key is MachineKey.Play or MachineKey.Pause)
            {
                c.Fill(p, (x, y) => (white, Cover(Length(x - p.CentreX, y - p.CentreY) - p.Width / 2, c.Scale)));
                PlayPause(c, p.CentreX, p.CentreY, key == MachineKey.Pause, 0x17171B);
            }
            else
                Skip(c, p.CentreX, p.CentreY, key == MachineKey.Next ? 1 : -1, white);
            return c.Picture();
        }
        var metal = look == AnalogLook.Cd;
        int top = metal ? 0x8A909B : 0xF1EFEA, bottom = metal ? 0x3B3F46 : 0xA9A69E;
        if (look == AnalogLook.Cassette && key > MachineKey.Cassette)
            (top, bottom) = (0x55585E, 0x1D1E21); // the big keys under the door
        var mark = LightMarks(look, key) ? 0xF2F4F7 : 0x26262A;
        Key(c, p, key <= MachineKey.Cassette || key == MachineKey.Exit ? 3 : 4, top, bottom, pressed);
        var down = pressed ? 0.8 : 0;
        switch (key)
        {
            case MachineKey.Previous or MachineKey.Next:
                Skip(c, p.CentreX, p.CentreY + down, key == MachineKey.Next ? 1 : -1, mark);
                break;
            case MachineKey.Play or MachineKey.Pause:
                PlayPause(c, p.CentreX, p.CentreY + down, key == MachineKey.Pause, mark);
                break;
            case not MachineKey.Exit:
                Lamp(c, p.CentreX, p.Y + 4.6, 1.7, 0xFFB347, pressed);
                break;
        }
        return c.Picture();
    }

    /// <summary>Whether a key is dark, so that its words and marks are light.</summary>
    public static bool LightMarks(AnalogLook look, MachineKey key) => look is AnalogLook.Cd or AnalogLook.Cover || look == AnalogLook.Cassette && key > MachineKey.Cassette;

    /// <summary>The volume's moving part: the mark on the knob's cap pointing straight up, or the fader's cap at its lowest.</summary>
    public static AnalogPicture VolumeMark(AnalogLook look, double scale)
    {
        var at = LayoutOf(look);
        if (look == AnalogLook.Cassette)
        {
            var cap = FaderCap(at.Volume, 0);
            var f = new Canvas(cap.Grown(5), scale);
            Fader(f, cap);
            return f.Picture();
        }
        var c = new Canvas(at.Volume, scale);
        double cx = at.Volume.CentreX, cy = at.Volume.CentreY, radius = KnobRadius(at);
        c.Fill(at.Volume, (x, y) => (0xE2572B, Cover(Box(cy - y, x - cx, radius * 0.38, -0.9, radius * 0.40, 1.8, 0.9), c.Scale)));
        return c.Picture();
    }

    /// <summary>How far the knob is turned from straight up for a volume from 0 to 1, in degrees.</summary>
    public static double KnobAngle(double volume) => -135 + 270 * Math.Clamp(volume, 0, 1);

    /// <summary>How far the fader's cap has travelled for a volume from 0 to 1.</summary>
    public static double FaderTravel(Place fader, double volume) => (fader.Width - 12) * Math.Clamp(volume, 0, 1);

    private static Place FaderCap(Place p, double volume) => new(p.X + FaderTravel(p, volume), p.Y, 12, p.Height);

    private static double KnobRadius(MachineLayout at) => at.Volume.Width / 2 - 3;

    /// <summary>What lies over the turning parts: the CD player's clear lid, or the tape deck's door glass. Null for the turntable.</summary>
    public static AnalogPicture? DrawCover(AnalogLook look, bool small, double scale)
    {
        if (look is not (AnalogLook.Cd or AnalogLook.Cassette))
            return null;
        var c = new Canvas(small ? Small : new(0, 0, Width, Height), scale);
        var at = LayoutOf(look);
        if (look == AnalogLook.Cd)
        {
            double cx = at.DeckX + AnalogDecks.CdX, cy = at.DeckY + AnalogDecks.CdY;
            var all = new Place(cx - 124, cy - 124, 248, 248);
            c.Fill(all, (x, y) =>
            {
                double dx = x - cx, dy = y - cy, r = Length(dx, dy), a = Math.Atan2(dy, dx);
                var rim = Cover(Math.Abs(r - 117.5) - 2, c.Scale);
                return (Mix(0x9AA2AE, 0xFFFFFF, 0.5 + 0.5 * Math.Cos(2 * (a + 0.8))), 0.55 * rim);
            });
            c.Fill(all, (x, y) =>
            {
                double dx = x - cx, dy = y - cy, r = Length(dx, dy);
                // one broad reflection of a window, cut by a curve
                var shine = Cover(r - 113, c.Scale) * Math.Clamp((Length(dx - 70, dy - 90) - 150) / 5, 0, 1);
                return (0xFFFFFF, 0.10 * shine * Math.Clamp(1.15 - (r / 200), 0, 1));
            });
        }
        else
        {
            var door = Door;
            c.Fill(door, (x, y) =>
            {
                var glass = Cover(Box(x, y, door.X + 7, door.Y + 7, door.Width - 14, door.Height - 14, 5), c.Scale);
                var slant = x + (y - door.Y) * 0.55;
                var band = Math.Clamp((slant - 70) / 2, 0, 1) * Math.Clamp((132 - slant) / 2, 0, 1) + 0.6 * Math.Clamp((slant - 140) / 2, 0, 1) * Math.Clamp((152 - slant) / 2, 0, 1);
                return (0xFFFFFF, glass * (0.055 * band + 0.03));
            });
        }
        return c.Picture();
    }

    private static readonly Place Door = new(16, 14, 272, 180);

    // ---- the three machines ----

    private static void Room(Canvas c) => c.Fill(new(0, 0, Width, Height), (x, y) =>
        (Mix(0x232329, 0x070708, Length((x - 200) / 300, (y - 90) / 190)), 1));

    private static void Turntable(Canvas c, MachineLayout at, Place body, bool small, DeckFinish finish)
    {
        Feet(c, body);
        Shadow(c, body, 8, 5, 12, 0.8);
        Plinth(c, body, 9, finish);
        // the metal sheet the controls sit in
        if (!small)
        {
            var plate = new Place(298, 9, 168, 247);
            Shadow(c, plate, 4, 0.8, 2.2, 0.75);
            Brushed(c, plate, 4, 0xB9AF9C, 0xEDE4D2, 0x9A907D);
            foreach (var (x, y) in Corners(plate, 5))
                Screw(c, x, y);
        }
        // the arm's base and its rest
        double px = at.DeckX + AnalogDecks.PivotX, py = at.DeckY + AnalogDecks.PivotY;
        Shadow(c, new(px - 22, py - 22, 44, 44), 22, 1.5, 4, 0.7);
        Turned(c, px, py, 22, 0x2A2A2E, 0x5A5A62);
        Turned(c, px, py, 18, 0x74747B, 0xD2D2D9);
        Shadow(c, new(px - 6, py + 142, 14, 9), 3, 1, 3, 0.6);
        Raised(c, new(px - 6, py + 142, 14, 9), 3, 0x4A4A50, 0x1E1E21);
    }

    private static void CdBody(Canvas c, MachineLayout at, Place body, bool small)
    {
        Feet(c, body);
        Shadow(c, body, 16, 5, 12, 0.85);
        Brushed(c, body, 14, 0x34373D, 0x5A5F68, 0x1D1F23);
        // the raised ring that carries the lid, and the lid's hinge
        double cx = at.DeckX + AnalogDecks.CdX, cy = at.DeckY + AnalogDecks.CdY;
        Raised(c, new(cx - 26, 5, 52, 10), 3, 0x6A6F78, 0x2A2D32);
        Shadow(c, new(cx - 123, cy - 123, 246, 246), 123, 1.5, 4, 0.6);
        Turned(c, cx, cy, 122.5, 0x2B2E33, 0x7C828C);
        if (!small)
            c.Fill(new(298, 14, 2, 236), (x, y) => (x < 299 ? 0x101114 : 0x7A808A, 0.8)); // a joint between the halves
    }

    private static void TapeBody(Canvas c, MachineLayout at, Place body, bool small)
    {
        Feet(c, body);
        Shadow(c, body, 7, 5, 12, 0.85);
        Brushed(c, body, 6, 0xAEB1B6, 0xE4E6EA, 0x83868C);
        foreach (var (x, y) in Corners(body, 5))
            Screw(c, x, y);
        // the door: a dark frame around a deep, lit space
        Shadow(c, Door, 9, 1.2, 3, 0.8);
        Raised(c, Door, 8, 0x3C3E43, 0x17181A);
        var inside = Door.Grown(-7);
        c.Fill(inside, (x, y) => (Mix(0x3A342C, 0x0B0B0C, (y - inside.Y) / inside.Height * 1.3), Cover(Box(x, y, inside.X, inside.Y, inside.Width, inside.Height, 5), c.Scale)));
        InnerShadow(c, inside, 5, 6, 0.8);
        // the row the keys stand in
        Sunk(c, new(26, 202, 250, 48), 5, 0x121315);
        if (small)
            return;
        // two meters under the display
        foreach (var left in new[] { 306.0, 384.0 })
            Meter(c, new(left, MeterTop, 74, 41));
    }

    /// <summary>A level meter's face; the needle turns about the middle of its lower edge.</summary>
    private static void Meter(Canvas c, Place p)
    {
        Raised(c, p, 4, 0x3A3C40, 0x141517);
        var face = p.Grown(-3);
        double nx = p.CentreX, ny = MeterPivotY;
        c.Fill(face, (x, y) =>
        {
            var lit = Math.Exp(-Math.Pow(Length((x - nx) / 40, (y - ny + 14) / 34), 2));
            return (Mix(0xC98F3F, 0xFFEBC0, 0.35 + 0.75 * lit), Cover(Box(x, y, face.X, face.Y, face.Width, face.Height, 2.5), c.Scale));
        });
        c.Fill(face, (x, y) =>
        {
            double dx = x - nx, dy = ny - y, r = Length(dx, dy) + 2.5, a = Math.Atan2(dx, dy) * 180 / Math.PI;
            if (Math.Abs(a) > 41)
                return (0, 0);
            var step = Math.Abs(Math.IEEERemainder(a, 8)) * Math.PI / 180 * r;
            var tick = Math.Max(step - 0.35, Math.Abs(r - 40.5) - 2.6);
            var arc = Math.Max(Math.Abs(r - 37.5) - (a > 16 ? 1.1 : 0.35), 0);
            return (a > 16 ? 0xB3261E : 0x2B2118, Math.Max(Cover(tick, c.Scale), arc <= 0 ? 1 : Cover(arc, c.Scale)));
        });
        InnerShadow(c, face, 2.5, 4, 0.6);
    }

    private const double MeterTop = 187;
    /// <summary>Where the two needles turn, and how far they reach from there.</summary>
    public const double LeftMeterX = 343, RightMeterX = 421, MeterPivotY = MeterTop + 41 + 8, NeedleFrom = 12, NeedleTo = 39;

    /// <summary>How far a meter's needle leans for a level from 0 to 1, in degrees from upright.</summary>
    public static double MeterAngle(double level) => -40 + 80 * Math.Clamp(level, 0, 1);

    // ---- what every machine has ----

    /// <summary>Dark glass in a sunken frame; the text goes on it.</summary>
    private static void Display(Canvas c, Place p)
    {
        var frame = p.Grown(3);
        Sunk(c, frame, 5, 0x0C0C0E);
        c.Fill(p, (x, y) => (Mix(0x15181A, 0x060708, (y - p.Y) / p.Height), Cover(Box(x, y, p.X, p.Y, p.Width, p.Height, 3), c.Scale)));
        InnerShadow(c, p, 3, 5, 0.8);
        c.Fill(p, (x, y) =>
        {
            var slant = x - p.X + (y - p.Y) * 0.9;
            return (0xFFFFFF, 0.045 * Cover(Box(x, y, p.X, p.Y, p.Width, p.Height, 3), c.Scale) * Math.Clamp((slant - 118) / 1.5, 0, 1));
        });
    }

    /// <summary>A two-way switch: the half that is pressed in lies in shade, and its lamp is lit when on.</summary>
    private static void Rocker(Canvas c, Place p, bool on)
    {
        Sunk(c, p, 5, 0x0A0A0B);
        var cap = p.Grown(-2.5);
        c.Fill(cap, (x, y) =>
        {
            var u = (x - cap.X) / cap.Width;
            var tilt = on ? 1 - u : u; // the high side catches the light
            var face = tilt > 0.5 ? 0.55 + 0.45 * tilt : 0.18 + 0.25 * tilt;
            return (Mix(0x17171A, 0x6B6D74, face * (1.05 - 0.4 * (y - cap.Y) / cap.Height)), Cover(Box(x, y, cap.X, cap.Y, cap.Width, cap.Height, 3.2), c.Scale));
        });
        c.Fill(cap, (x, y) => (0xFFFFFF, 0.30 * Edge(Box(x, y, cap.X, cap.Y, cap.Width, cap.Height, 3.2), 0.7, c.Scale) * (y < cap.CentreY ? 1 : 0.15)));
        double lx = cap.X + cap.Width * 0.76, rx = cap.X + cap.Width * 0.24;
        Lamp(c, lx, cap.CentreY, 2.6, 0x62F08A, on);
        c.Fill(new(rx - 4, cap.CentreY - 4, 8, 8), (x, y) => (0xE8E8EC, 0.7 * Cover(Math.Abs(Length(x - rx, y - cap.CentreY) - 2.3) - 0.35, c.Scale)));
    }

    /// <summary>The switch alone, for the plain player.</summary>
    public static AnalogPicture Switch(bool on, double scale)
    {
        var c = new Canvas(new(0, 0, 40, 34), scale);
        Rocker(c, new(3, 3, 34, 28), on);
        return c.Picture();
    }

    // ---- pieces ----

    private static void Key(Canvas c, Place p, double corner, int top, int bottom, bool pressed)
    {
        c.Fill(p.Grown(1.4), (x, y) => (0x08080A, 0.85 * Cover(Box(x, y, p.X - 1, p.Y - 1, p.Width + 2, p.Height + 2, corner + 1), c.Scale)));
        if (pressed)
        {
            var low = new Place(p.X + 0.5, p.Y + 0.9, p.Width - 1, p.Height - 1.2);
            c.Fill(low, (x, y) => (Mix(Mix(bottom, 0x000000, 0.18), Mix(top, bottom, 0.45), (y - low.Y) / low.Height), Cover(Box(x, y, low.X, low.Y, low.Width, low.Height, corner), c.Scale)));
            InnerShadow(c, low, corner, 3.4, 0.55);
            return;
        }
        Shadow(c, p, corner, 1.4, 2.6, 0.6);
        Raised(c, p, corner, top, bottom);
        // the slightly hollow top a finger rests in
        var dish = p.Grown(-2.6);
        c.Fill(dish, (x, y) => (Mix(Mix(top, bottom, 0.62), top, (y - dish.Y) / dish.Height), 0.55 * Cover(Box(x, y, dish.X, dish.Y, dish.Width, dish.Height, corner), c.Scale)));
    }

    private static void Raised(Canvas c, Place p, double corner, int top, int bottom)
    {
        c.Fill(p, (x, y) => (Mix(top, bottom, (y - p.Y) / p.Height), Cover(Box(x, y, p.X, p.Y, p.Width, p.Height, corner), c.Scale)));
        c.Fill(p, (x, y) =>
        {
            var edge = Edge(Box(x, y, p.X, p.Y, p.Width, p.Height, corner), 1, c.Scale);
            return y < p.CentreY ? (0xFFFFFF, 0.55 * edge * Math.Clamp((p.CentreY - y) / p.Height * 2.4, 0, 1)) : (0x000000, 0.5 * edge * Math.Clamp((y - p.CentreY) / p.Height * 2.4, 0, 1));
        });
    }

    private static void Sunk(Canvas c, Place p, double corner, int colour)
    {
        c.Fill(p.Grown(1), (x, y) => (0xFFFFFF, 0.35 * Cover(Box(x, y, p.X, p.Y + 0.9, p.Width, p.Height, corner), c.Scale))); // light on the lower lip
        c.Fill(p, (x, y) => (colour, Cover(Box(x, y, p.X, p.Y, p.Width, p.Height, corner), c.Scale)));
        InnerShadow(c, p, corner, 3, 0.9);
    }

    private static void Shadow(Canvas c, Place p, double corner, double away, double reach, double strength) =>
        c.Fill(p.Grown(reach + away), (x, y) => (0x000000, strength * Soft(Box(x, y, p.X + away * 0.5, p.Y + away, p.Width, p.Height, corner), reach)));

    /// <summary>The shade of a frame on what lies inside it, deeper under the upper left edge.</summary>
    private static void InnerShadow(Canvas c, Place p, double corner, double reach, double strength) => c.Fill(p, (x, y) =>
    {
        var inside = Cover(Box(x, y, p.X, p.Y, p.Width, p.Height, corner), c.Scale);
        return (0x000000, strength * inside * Soft(-Box(x, y, p.X + reach * 0.35, p.Y + reach * 0.55, p.Width, p.Height, corner), reach));
    });

    private static void Plinth(Canvas c, Place p, double corner, DeckFinish finish)
    {
        c.Fill(p, (x, y) =>
        {
            var grain = Noise(x * 0.011 + 3, y * 0.35) * 0.55 + Noise(x * 0.045, y * 1.7 + 40) * 0.45;
            var wave = 0.5 + 0.5 * Math.Sin((y + 16 * Noise(x * 0.010, y * 0.028 + 9)) * 0.40);
            var pore = Math.Pow(Noise(x * 0.10, y * 2.6 + 90), 6);
            var tone = finish.Grain > 0 ? 0.18 + 0.48 * grain + 0.26 * wave : 0.75 - 0.6 * (y - p.Y) / p.Height; // paint and metal shade down
            return (Mix(Mix(finish.Dark, finish.Light, tone), Mix(finish.Dark, 0x000000, 0.45), 0.7 * pore * finish.Grain), Cover(Box(x, y, p.X, p.Y, p.Width, p.Height, corner), c.Scale));
        });
        Bevel(c, p, corner);
        c.Fill(p, (x, y) => (0xFFE9CF, 0.10 * Cover(Box(x, y, p.X, p.Y, p.Width, p.Height, corner), c.Scale) * Math.Exp(-Math.Pow(Length((x - 60) / 190, (y - 10) / 110), 2)))); // lacquer
    }

    private static void Brushed(Canvas c, Place p, double corner, int dark, int light, int shade)
    {
        var fine = Math.Min(3, c.Scale * 0.8);
        c.Fill(p, (x, y) =>
        {
            var line = Noise(x * 0.018 + 11, y * fine) - 0.5;
            var glow = Math.Exp(-Math.Pow((x - p.X - p.Width * 0.30 + (y - p.Y) * 0.35) / (p.Width * 0.42), 2));
            return (Mix(Mix(dark, light, 0.12 + 0.75 * glow + 0.24 * line), shade, 0.5 * (y - p.Y) / p.Height), Cover(Box(x, y, p.X, p.Y, p.Width, p.Height, corner), c.Scale));
        });
        Bevel(c, p, corner);
    }

    private static void Bevel(Canvas c, Place p, double corner) => c.Fill(p, (x, y) =>
    {
        var d = Box(x, y, p.X, p.Y, p.Width, p.Height, corner);
        double up = Math.Min(x - p.X, y - p.Y), down = Math.Min(p.X + p.Width - x, p.Y + p.Height - y);
        var side = Math.Clamp((down - up) / (corner + 2), -1, 1); // fades round the two corners where light meets shade
        return side > 0 ? (0xFFFFFF, 0.40 * side * Edge(d, 1.5, c.Scale)) : (0x000000, -0.50 * side * Edge(d, 2.2, c.Scale));
    });

    private static void Feet(Canvas c, Place body)
    {
        foreach (var x in new[] { body.X + 34, body.X + body.Width - 78 })
            Raised(c, new(x, body.Y + body.Height - 4, 44, 9), 3, 0x3A3A3E, 0x0C0C0D);
    }

    private static void Turned(Canvas c, double cx, double cy, double radius, int dark, int light) => c.Fill(new(cx - radius - 1, cy - radius - 1, radius * 2 + 2, radius * 2 + 2), (x, y) =>
    {
        double dx = x - cx, dy = y - cy, r = Length(dx, dy);
        var ring = 0.10 * (Noise(r * Math.Min(2.5, c.Scale * 0.8), 5) - 0.5);
        var shade = Mix(dark, light, 0.5 + 0.5 * Math.Cos(2 * (Math.Atan2(dy, dx) + 0.8)) + ring);
        return (Mix(shade, 0xFFFFFF, 0.4 * Edge(r - radius, 0.8, c.Scale) * Lit(dx, dy)), Cover(r - radius, c.Scale));
    });

    private static void Knob(Canvas c, double cx, double cy, double radius, bool dark)
    {
        for (var i = 0; i <= 10; i++)
        {
            var (sin, cos) = Math.SinCos((-135 + 27 * i) * Math.PI / 180);
            double tx = cx + sin * (radius + 3.6), ty = cy - cos * (radius + 3.6);
            c.Fill(new(tx - 1.5, ty - 1.5, 3, 3), (x, y) => (dark ? 0xDDE1E8 : 0x2B2B2E, 0.85 * Cover(Length(x - tx, y - ty) - (i % 5 == 0 ? 0.85 : 0.5), c.Scale)));
        }
        Shadow(c, new(cx - radius, cy - radius, radius * 2, radius * 2), radius, 2.4, 5, 0.75);
        // a grip with fine ribs, and a turned cap on it
        c.Fill(new(cx - radius - 1, cy - radius - 1, radius * 2 + 2, radius * 2 + 2), (x, y) =>
        {
            double dx = x - cx, dy = y - cy, a = Math.Atan2(dy, dx), r = Length(dx, dy);
            var rib = 0.5 + 0.5 * Math.Cos(a * 48);
            return (Mix(0x0E0E10, 0x5E6067, (0.25 + 0.75 * Lit(dx, dy)) * (0.35 + 0.65 * rib)), Cover(r - radius + 0.35 * (1 - rib), c.Scale));
        });
        Turned(c, cx, cy, radius - 2.6, 0x7F828A, 0xE9EAEE);
    }

    /// <summary>The slot the fader runs in, with its scale.</summary>
    private static void Slot(Canvas c, Place p)
    {
        for (var i = 0; i <= 10; i++)
        {
            var tx = p.X + 6 + (p.Width - 12) * i / 10;
            c.Fill(new(tx - 1, p.Y - 3.5, 2, 4), (x, y) => (0x2B2B2E, 0.8 * Cover(Box(x, y, tx - 0.3, p.Y - 3 + (i % 5 == 0 ? 0 : 1), 0.6, i % 5 == 0 ? 3 : 2, 0.2), c.Scale)));
        }
        Sunk(c, new(p.X, p.CentreY - 1.8, p.Width, 3.6), 1.8, 0x0B0B0D);
    }

    private static void Fader(Canvas c, Place cap)
    {
        Shadow(c, cap, 2, 1.6, 3.2, 0.7);
        Raised(c, cap, 2, 0x5A5D64, 0x1C1D20);
        c.Fill(cap, (x, y) => (0xF2F2F4, Cover(Box(x, y, cap.CentreX - 0.5, cap.Y + 1.5, 1, cap.Height - 3, 0.4), c.Scale)));
    }

    private static void Lamp(Canvas c, double cx, double cy, double radius, int colour, bool on)
    {
        if (on)
            c.Fill(new(cx - radius * 5, cy - radius * 5, radius * 10, radius * 10), (x, y) => (colour, 0.45 * Math.Pow(Math.Clamp(1 - Length(x - cx, y - cy) / (radius * 5), 0, 1), 2)));
        c.Fill(new(cx - radius - 1, cy - radius - 1, radius * 2 + 2, radius * 2 + 2), (x, y) =>
        {
            double dx = x - cx, dy = y - cy;
            var spot = Math.Exp(-Math.Pow(Length(dx + radius * 0.3, dy + radius * 0.35) / (radius * 0.6), 2));
            var body = on ? Mix(colour, 0xFFFFFF, 0.75 * spot) : Mix(0x2A2A2D, 0x77777D, 0.6 * spot);
            return (body, Cover(Length(dx, dy) - radius, c.Scale));
        });
    }

    private static void Screw(Canvas c, double cx, double cy) => c.Fill(new(cx - 4, cy - 4, 8, 8), (x, y) =>
    {
        double dx = x - cx, dy = y - cy, r = Length(dx, dy), u = (dx * 0.8 + dy * 0.6), v = (dx * 0.6 - dy * 0.8);
        var slot = Cover(Math.Max(Math.Abs(v) - 0.4, r - 2.2), c.Scale);
        return (Mix(Mix(0x66666B, 0xE8E8ED, 0.5 - 0.12 * (dx + dy)), 0x1D1D20, slot), Math.Max(Cover(r - 2.6, c.Scale), 0.5 * Cover(r - 3.2, c.Scale)));
    });

    private static IEnumerable<(double X, double Y)> Corners(Place p, double inset) =>
        [(p.X + inset, p.Y + inset), (p.X + p.Width - inset, p.Y + inset), (p.X + inset, p.Y + p.Height - inset), (p.X + p.Width - inset, p.Y + p.Height - inset)];

    // ---- the marks on the keys: each a distance to its edge ----

    private static double Triangle(double x, double y, double half, double length) => // points right, its middle at 0
        Math.Max(-x - length / 2, (Math.Abs(y) * length + (x - length / 2) * half) / Length(half, length));

    private static void PlayPause(Canvas c, double cx, double cy, bool playing, int colour) => c.Fill(new(cx - 9, cy - 9, 18, 18), (x, y) =>
    {
        double dx = x - cx, dy = y - cy;
        return (colour, Cover(playing ? Math.Min(Box(dx, dy, -4.6, -5.4, 3.2, 10.8, 0.6), Box(dx, dy, 1.4, -5.4, 3.2, 10.8, 0.6)) : Triangle(dx - 0.8, dy, 6, 10.5), c.Scale));
    });

    private static void Skip(Canvas c, double cx, double cy, int way, int colour) => c.Fill(new(cx - 9, cy - 9, 18, 18), (x, y) =>
    {
        double dx = (x - cx) * way, dy = y - cy;
        return (colour, Cover(Math.Min(Math.Min(Triangle(dx + 3.2, dy, 4, 6), Triangle(dx - 1.8, dy, 4, 6)), Box(dx, dy, 4.8, -4, 1.5, 8, 0.4)), c.Scale));
    });

    /// <summary>A picture under construction. Each fill only touches its own part, so many small ones stay quick.</summary>
    private sealed class Canvas
    {
        private readonly Ink[] _pixels;
        private readonly Place _all;
        private readonly int _w, _h;

        public Canvas(Place all, double scale)
        {
            Scale = Math.Clamp(scale, 0.25, MaxScale);
            _all = all;
            (_w, _h) = (Math.Max(1, (int)Math.Round(all.Width * Scale)), Math.Max(1, (int)Math.Round(all.Height * Scale)));
            _pixels = new Ink[_w * _h];
        }

        public double Scale { get; }

        public void Fill(Place where, Func<double, double, (int Rgb, double Alpha)> paint)
        {
            int left = Math.Max(0, (int)Math.Floor((where.X - _all.X) * Scale) - 1), right = Math.Min(_w, (int)Math.Ceiling((where.X - _all.X + where.Width) * Scale) + 1);
            int top = Math.Max(0, (int)Math.Floor((where.Y - _all.Y) * Scale) - 1), bottom = Math.Min(_h, (int)Math.Ceiling((where.Y - _all.Y + where.Height) * Scale) + 1);
            void Row(int py)
            {
                for (var px = left; px < right; px++)
                {
                    var (rgb, alpha) = paint(_all.X + (px + 0.5) / Scale, _all.Y + (py + 0.5) / Scale);
                    _pixels[py * _w + px].Over(rgb, alpha);
                }
            }
            if (bottom - top > 60)
                Parallel.For(top, bottom, Row);
            else
                for (var py = top; py < bottom; py++)
                    Row(py);
        }

        public AnalogPicture Picture()
        {
            var bgra = new byte[_pixels.Length * 4];
            for (int n = 0, i = 0; n < _pixels.Length; n++, i += 4)
            {
                ref var p = ref _pixels[n];
                (bgra[i], bgra[i + 1], bgra[i + 2], bgra[i + 3]) = ((byte)(p.B * 255 + 0.5), (byte)(p.G * 255 + 0.5), (byte)(p.R * 255 + 0.5), (byte)(p.A * 255 + 0.5));
            }
            return new(_all.X, _all.Y, _all.Width, _all.Height, _w, _h, bgra);
        }
    }
}
