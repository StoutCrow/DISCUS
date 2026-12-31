// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
//
// Ported to C# and changed for Disctop from am-lyrics 1.11.2, https://github.com/binimum/am-lyrics (src/InstrumentalMotion.ts).

namespace DiscusDesktop.Core.AmLyrics;

/// <summary>The three dots of an instrumental break: they breathe, fill up one by one, and shrink away just before the singing
/// starts again. Times are ms since the break began.</summary>
public static class LyricBreak
{
    /// <summary>A pause this long inside a song gets its dots.</summary>
    public const double Shortest = 7000;
    public const int Dots = 3;

    /// <summary>The dots are gone this long before the break ends.</summary>
    public const double Collapse = 500;

    private const double ExitLead = 1300, Stage1 = 1000, Stage2 = 300, FadeOut = 500, FadeIn = 800, Stagger = 60;
    private const double Small = 0.9, Large = 1.2, Gone = 0.2, SettlePad = 200;

    private static double ExitStart(double duration) => Math.Max(FadeIn, duration - Collapse - ExitLead);

    /// <summary>The size of the dots, 1 being their own.</summary>
    public static double Scale(double time, double duration)
    {
        var exit = ExitStart(duration);
        if (time < exit)
            return Breath(time, exit);
        var from = Breath(exit, exit);
        time -= exit;
        if (time <= Stage1)
            return from + (Large - from) * Bezier(time / Stage1, 0.25, 0.1, 0.25, 1);
        return Large + (Gone - Large) * Bezier(Math.Min(1, (time - Stage1) / Stage2), 0.42, 0, 1, 1);
    }

    /// <summary>How filled dot <paramref name="index"/> is, 0 to 1; a dot that waits for its turn is a quarter there.</summary>
    public static double Fill(int index, double time, double duration)
    {
        var exit = ExitStart(duration);
        var start = Math.Min(exit * 0.5, index * Stagger);
        var shown = start + FadeIn;
        var counting = Math.Min(exit, 1000);
        var slot = Math.Max(300, exit - counting) / Dots;
        var from = Math.Max(shown, counting + index * slot);
        var to = from + Math.Max(50, slot - 100);
        return time <= shown
            ? 0.25 * Math.Clamp((time - start) / FadeIn, 0, 1)
            : 0.25 + 0.75 * Math.Clamp((time - from) / (to - from), 0, 1);
    }

    /// <summary>How visible all of it is: 1, until it fades with the shrinking.</summary>
    public static double Opacity(double time, double duration)
    {
        var fade = Math.Clamp((time - ExitStart(duration) - Stage1) / FadeOut, 0, 1);
        return 1 - fade * fade;
    }

    /// <summary>Slow breaths, as many whole ones as fit, resting a moment at both ends.</summary>
    public static double Breath(double time, double exit)
    {
        var usable = Math.Max(800, exit);
        var breaths = Math.Max(1, Math.Floor(usable / 1000 * 0.25));
        var half = usable / breaths / 2;
        time = Math.Clamp(time, 0, exit);
        var cycle = Math.Floor(time / (half * 2));
        if (cycle >= breaths && cycle > 0)
            cycle--;
        var local = time - cycle * half * 2;
        var up = local < half;
        var t = Math.Clamp(((up ? local : local - half) - SettlePad) / Math.Max(100, half - 2 * SettlePad), 0, 1);
        t = 0.5 * (1 - Math.Cos(Math.PI * t));
        return up ? Small + (Large - Small) * t : Large + (Small - Large) * t;
    }

    private static double Bezier(double x, double x1, double y1, double x2, double y2)
    {
        static double At(double u, double a, double b) => 3 * (1 - u) * (1 - u) * u * a + 3 * (1 - u) * u * u * b + u * u * u;
        var (low, high) = (0.0, 1.0);
        for (var i = 0; i < 20; i++)
        {
            var mid = (low + high) / 2;
            if (At(mid, x1, x2) < x)
                low = mid;
            else
                high = mid;
        }
        return At((low + high) / 2, y1, y2);
    }
}
