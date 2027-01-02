using System.IO;
using System.Media;

namespace DiscusDesktop.App;

/// <summary>The small noises of handling discs, tapes and cases. Made here from noise and sine waves, so no files ship with the app.
/// Quiet in simple mode and when "Case and deck sounds" is off.</summary>
internal static class Sounds
{
    private const int Rate = 22050;
    private static readonly Dictionary<string, SoundPlayer> Made = [];

    public static void Play(string name)
    {
        if (!App.Settings.CaseSounds || !ThemeManager.Profile.Effects)
            return;
        try
        {
            if (!Made.TryGetValue(name, out var player))
            {
                player = new SoundPlayer(Wave(name));
                player.Load();
                Made[name] = player;
            }
            player.Play();
        }
        catch (Exception ex) when (ex is InvalidOperationException or TimeoutException) // no sound device
        {
        }
    }

    private static MemoryStream Wave(string name)
    {
        var random = new Random(3);
        double Noise() => random.NextDouble() * 2 - 1;
        var (seconds, at) = name switch
        {
            // a plastic lid: two sharp ticks
            "case" => (0.12, (Func<double, double>)(t => Noise() * (Math.Exp(-t * 220) + 0.6 * Math.Exp(-Math.Abs(t - 0.06) * 300)) * 0.5)),
            // one tooth of a reel
            "reel" => (0.03, t => (Noise() * 0.4 + Math.Sin(t * Math.PI * 2 * 1700) * 0.3) * Math.Exp(-t * 260)),
            // a needle in a groove: hiss and pops
            "crackle" => (1.1, t => (Noise() * 0.025 + (random.Next(900) == 0 ? Noise() * 0.55 : 0)) * Math.Min(1, (1.1 - t) * 4)),
            // cloth over a disc
            "cloth" => (0.16, t => Noise() * 0.09 * Math.Sin(Math.PI * t / 0.16)),
            // something breaking
            "break" => (0.5, t => Noise() * (Math.Exp(-t * 18) * 0.7 + (random.Next(260) == 0 ? 0.5 * Math.Exp(-t * 5) : 0))),
            // tape static
            "static" => (0.7, t => Noise() * 0.13 * Math.Min(1, (0.7 - t) * 5)),
            // cardboard and packing tape
            "box" => (0.45, t => Noise() * (t < 0.2 ? 0.16 * Math.Sin(Math.PI * t / 0.2) : 0.4 * Math.Exp(-(t - 0.3) * (t - 0.3) * 900))),
            _ => (0.05, t => Math.Sin(t * Math.PI * 2 * 900) * 0.2 * Math.Exp(-t * 90)),
        };
        var count = (int)(seconds * Rate);
        var stream = new MemoryStream();
        var w = new BinaryWriter(stream);
        w.Write("RIFF"u8);
        w.Write(36 + count * 2);
        w.Write("WAVEfmt "u8);
        w.Write(16);
        w.Write((short)1); // PCM
        w.Write((short)1); // mono
        w.Write(Rate);
        w.Write(Rate * 2);
        w.Write((short)2);
        w.Write((short)16);
        w.Write("data"u8);
        w.Write(count * 2);
        var soft = 0.0;
        for (var i = 0; i < count; i++)
        {
            var value = at(i / (double)Rate);
            soft += (value - soft) * (name == "cloth" ? 0.18 : 1); // cloth has no edge to it
            w.Write((short)(Math.Clamp(soft, -1, 1) * 16000));
        }
        stream.Position = 0;
        return stream;
    }
}
