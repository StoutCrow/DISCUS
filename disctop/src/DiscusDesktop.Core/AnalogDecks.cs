namespace DiscusDesktop.Core;

/// <summary>What plays the song in the player, in its window and full screen alike. Cover is the plain player.</summary>
public enum AnalogLook
{
    Cover,
    Vinyl,
    Cd,
    Cassette,
}

/// <summary>Where the moving parts of the analog decks are, in the units of the drawing (290 wide, 250 high). Pure sums.</summary>
public static class AnalogDecks
{
    public const double Width = 290, Height = 250;

    // vinyl: the record, and the arm that swings over it
    public const double RecordX = 125, RecordY = 125, RecordRadius = 106, LabelRadius = 40;
    public const double PivotX = 257, PivotY = 37, ArmLength = 155;
    public const double FirstGroove = 100, LastGroove = 48;

    public const double CdX = 145, CdY = 125, CdLabelRadius = 46;

    // cassette: the reels, and the wound tape on each
    public const double LeftReelX = 90, RightReelX = 200, ReelY = 123;
    public const double FullReel = 46, EmptyReel = 22;

    public const double VinylDegrees = 60, CdDegrees = 120, ReelDegrees = -50; // a second: slower than real ones, so each frame is a small step

    /// <summary>How far through the song, 0 to 1; 0 when the length isn't known.</summary>
    public static double Progress(TimeSpan position, TimeSpan duration) =>
        duration <= TimeSpan.Zero ? 0 : Math.Clamp(position / duration, 0, 1);

    /// <summary>How far the arm is turned clockwise from hanging straight down, so that the needle sits on the groove for
    /// <paramref name="progress"/>: the outermost at the start of the song, the one beside the label at its end.</summary>
    public static double NeedleAngle(double progress)
    {
        var groove = FirstGroove + (LastGroove - FirstGroove) * Math.Clamp(progress, 0, 1);
        double dx = PivotX - RecordX, dy = RecordY - PivotY;
        var gap = Math.Sqrt(dx * dx + dy * dy);
        var aside = Math.Acos((gap * gap + ArmLength * ArmLength - groove * groove) / (2 * gap * ArmLength));
        return (Math.Atan2(dx, dy) - aside) * 180 / Math.PI;
    }

    /// <summary>The radius of the tape on the left and right reel. The amount of tape stays the same, so a reel grows quickly while
    /// it is nearly empty and slowly when it is nearly full, as on a real one.</summary>
    public static (double Left, double Right) Reels(double progress)
    {
        progress = Math.Clamp(progress, 0, 1);
        return (Radius(1 - progress), Radius(progress));

        static double Radius(double share) =>
            Math.Sqrt(EmptyReel * EmptyReel + share * (FullReel * FullReel - EmptyReel * EmptyReel));
    }
}

/// <summary>When full screen's controls and the pointer show: from a real move of the mouse until it has been still for a while.</summary>
public sealed class ScreenControls
{
    public static readonly TimeSpan Stay = TimeSpan.FromSeconds(5);
    /// <summary>A nudged desk moves the pointer a pixel or two; that is not a gesture.</summary>
    public const double Nudge = 6;

    private (double X, double Y)? _rest;
    private TimeSpan _since;

    public bool Shown { get; private set; }

    /// <summary>The pointer is at this place. Windows also reports this when a window opens under a still mouse, so the first place counts as rest.</summary>
    public void Pointer(double x, double y, TimeSpan now)
    {
        if (_rest is not { } rest)
        {
            _rest = (x, y);
            return;
        }
        if (!Shown && Math.Abs(x - rest.X) + Math.Abs(y - rest.Y) < Nudge)
            return;
        if (Shown && (x, y) == rest)
            return;
        _rest = (x, y);
        Show(now);
    }

    /// <summary>Shows them without a move (one was used, or reached with the keyboard).</summary>
    public void Show(TimeSpan now) => (Shown, _since) = (true, now);

    /// <summary>Hides them once their time is up, also under a pointer left lying on them; true when that changed something.
    /// <paramref name="held"/> while something is dragged or a menu is open: their time then starts again.</summary>
    public bool Tick(TimeSpan now, bool held = false)
    {
        if (held)
            _since = now;
        if (!Shown || now - _since < Stay)
            return false;
        Shown = false;
        return true;
    }

    public void Reset() => (_rest, Shown) = (null, false);
}
