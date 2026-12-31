namespace DiscusDesktop.Core;

/// <summary>How far the wheel moves a page, and how it gets there.</summary>
public static class WheelMath
{
    /// <summary>One notch of a mouse wheel, in Windows' own units. A touchpad sends much smaller pieces of it.</summary>
    public const int Notch = 120;

    /// <summary>A notch moves this far at Windows' default of 3 lines and the app's Normal scroll speed. A touchpad's small
    /// pieces move in proportion.</summary>
    public const double PixelsPerNotch = 72;

    /// <summary>The pixels to move (positive is down) for a wheel turn of <paramref name="delta"/> (positive is up).
    /// <paramref name="lines"/> is the Windows "lines per notch" setting; -1 there means a whole page. <paramref name="percent"/> is
    /// the app's own scroll speed, 100 for Normal.</summary>
    public static double Distance(int delta, int lines, double viewport, int percent) =>
        -delta / (double)Notch * (lines < 0 ? viewport : PixelsPerNotch * lines / 3) * Math.Clamp(percent, 25, 300) / 100;

    /// <summary>A whole notch is eased; anything finer is a touchpad or a smooth wheel, which already moves by itself.</summary>
    public static bool Glides(int delta) => delta % Notch == 0;

    /// <summary>Where a glide stands after <paramref name="milliseconds"/> more: about 95% of the way in 135 ms, however the
    /// frames fall.</summary>
    public static double Step(double from, double to, double milliseconds)
    {
        var next = to + (from - to) * Math.Exp(-milliseconds / 45);
        return Math.Abs(to - next) < 0.5 ? to : next;
    }
}
