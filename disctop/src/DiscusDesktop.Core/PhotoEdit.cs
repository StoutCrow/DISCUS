using System.Text.Json;

namespace DiscusDesktop.Core;

/// <summary>One of the colour bands: hue, saturation and brightness, each -1 to 1.</summary>
public sealed record PhotoBand(double Hue = 0, double Saturation = 0, double Light = 0);

/// <summary>A brush stroke: x,y pairs as shares of the original picture, so cropping and turning do not move it.</summary>
public sealed record PhotoStroke(double[] Points, double Size, bool Erase = false);

/// <summary>Words, or a shape when <paramref name="Shape"/> is named. Place and size are shares of the finished picture.</summary>
public sealed record PhotoMark(string Words, string Shape, double X, double Y, double Size, int Colour, string Font = "Segoe UI");

/// <summary>Everything done to a photo. Never changed in place, which is what makes undo simple.</summary>
public sealed record PhotoEdit
{
    public string Filter { get; init; } = "Original";
    public double Strength { get; init; } = 1;
    public PhotoLook Own { get; init; } = new();
    /// <summary>Where blacks, shadows, middle, lights and whites end up, 0 to 1.</summary>
    public double[] Curve { get; init; } = [0, 0.25, 0.5, 0.75, 1];
    public PhotoBand[] Bands { get; init; } = [.. Enumerable.Range(0, BandNames.Count).Select(_ => new PhotoBand())];
    /// <summary>Effects, applied in this order.</summary>
    public PhotoEffect[] Effects { get; init; } = [];

    public int Shape { get; init; }
    public double Zoom { get; init; }
    public double Across { get; init; }
    public double Down { get; init; }
    public double Straighten { get; init; }
    public int Turns { get; init; }
    public bool Flipped { get; init; }

    /// <summary>0: changes everywhere. 1: only where painted. 2: everywhere but there.</summary>
    public int Area { get; init; }
    public PhotoStroke[] Strokes { get; init; } = [];
    public double Soft { get; init; } = 0.5;
    public PhotoMark[] Marks { get; init; } = [];

    public const int MostEffects = 8;
    public static readonly IReadOnlyList<string> BandNames = ["Reds", "Oranges", "Yellows", "Greens", "Aquas", "Blues", "Purples"];
    private static readonly double[] BandHues = [0, 30, 60, 120, 180, 240, 290];

    /// <summary>A changed copy of BGRA pixels: filter and adjustments, curve and colour bands, then the effects.</summary>
    public byte[] Colour(byte[] pixels, int width, int height)
    {
        var filter = PhotoLook.Filters.FirstOrDefault(f => f.Name == Filter).Look ?? new PhotoLook();
        var result = filter.Over(Own, Strength).Apply(pixels, width, height);
        CurveAndBands(result);
        foreach (var effect in Effects)
            result = effect.Apply(result, width, height);
        return result;
    }

    /// <summary>The 256 brightnesses the curve turns each one into: smooth through its five points.</summary>
    public byte[] Table()
    {
        var table = new byte[256];
        for (var v = 0; v < 256; v++)
        {
            var at = v / 255.0 * 4;
            var i = Math.Min(3, (int)at);
            var t = at - i;
            double p1 = Curve[i], p2 = Curve[i + 1];
            double m1 = (p2 - Curve[Math.Max(0, i - 1)]) / (i == 0 ? 1 : 2), m2 = (Curve[Math.Min(4, i + 2)] - p1) / (i == 3 ? 1 : 2);
            var y = (2 * t * t * t - 3 * t * t + 1) * p1 + (t * t * t - 2 * t * t + t) * m1 + (-2 * t * t * t + 3 * t * t) * p2 + (t * t * t - t * t) * m2;
            table[v] = (byte)(Math.Clamp(y, 0, 1) * 255 + 0.5);
        }
        return table;
    }

    private void CurveAndBands(byte[] p)
    {
        var bands = Bands.Any(b => b != new PhotoBand());
        var table = Table();
        if (!bands && table.Select((v, i) => v == i).All(same => same))
            return;
        Parallel.For(0, p.Length / 4, n =>
        {
            var i = n * 4;
            p[i] = table[p[i]];
            p[i + 1] = table[p[i + 1]];
            p[i + 2] = table[p[i + 2]];
            if (bands)
                Band(p, i);
        });
    }

    private void Band(byte[] p, int i)
    {
        double b = p[i] / 255.0, g = p[i + 1] / 255.0, r = p[i + 2] / 255.0;
        double most = Math.Max(r, Math.Max(g, b)), span = most - Math.Min(r, Math.Min(g, b));
        if (span <= 0)
            return; // grey has no colour to belong to
        var hue = 60 * (most == r ? (g - b) / span : most == g ? 2 + (b - r) / span : 4 + (r - g) / span);
        hue = (hue + 360) % 360;
        var low = BandHues.Length - 1;
        while (BandHues[low] > hue)
            low--;
        var high = (low + 1) % BandHues.Length;
        var t = (hue - BandHues[low]) / ((BandHues[high] - BandHues[low] + 360) % 360);
        double Mix(Func<PhotoBand, double> get) => get(Bands[low]) * (1 - t) + get(Bands[high]) * t;

        var saturation = span / most;
        var strength = saturation; // pale colours move less
        hue = (hue + Mix(x => x.Hue) * 60 + 360) % 360;
        saturation = Math.Clamp(saturation * (1 + Mix(x => x.Saturation)), 0, 1);
        most = Math.Clamp(most * (1 + Mix(x => x.Light) * 0.6 * strength), 0, 1);
        double Part(int n)
        {
            var k = (n + hue / 60) % 6;
            return most - most * saturation * Math.Max(0, Math.Min(Math.Min(k, 4 - k), 1));
        }
        (p[i], p[i + 1], p[i + 2]) = ((byte)(Part(1) * 255 + 0.5), (byte)(Part(3) * 255 + 0.5), (byte)(Part(5) * 255 + 0.5));
    }

    /// <summary>Keeps the edited picture only where the mask says, by <see cref="Area"/>. One mask byte a pixel.</summary>
    public void Blend(byte[] original, byte[] edited, byte[] mask)
    {
        if (Area == 0)
            return;
        for (var n = 0; n < mask.Length; n++)
        {
            var t = (Area == 1 ? mask[n] : 255 - mask[n]) / 255.0;
            for (var c = n * 4; c < n * 4 + 3; c++)
                edited[c] = (byte)(original[c] + (edited[c] - original[c]) * t + 0.5);
        }
    }

    /// <summary>The part of an edit that a saved filter keeps: colour and effects, not crop, brush or words.</summary>
    public PhotoEdit Recipe() => new() { Filter = Filter, Strength = Strength, Own = Own, Curve = Curve, Bands = Bands, Effects = Effects };

    /// <summary>This edit with a recipe's colour and effects.</summary>
    public PhotoEdit With(PhotoEdit recipe) =>
        this with { Filter = recipe.Filter, Strength = recipe.Strength, Own = recipe.Own, Curve = recipe.Curve, Bands = recipe.Bands, Effects = recipe.Effects };
}

/// <summary>The person's own filters, kept in one file.</summary>
public sealed class PhotoFilterStore
{
    private readonly string _path;
    private readonly bool _unreadable;

    public Dictionary<string, PhotoEdit> Filters { get; } = new(StringComparer.OrdinalIgnoreCase);

    public PhotoFilterStore(string folder)
    {
        _path = Path.Combine(folder, "photo-filters.json");
        try
        {
            if (!File.Exists(_path))
                return;
            foreach (var (name, edit) in JsonSerializer.Deserialize<Dictionary<string, PhotoEdit>>(File.ReadAllText(_path)) ?? [])
                Filters[name] = Sound(edit);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            _unreadable = true; // left as it is, never written over
        }
    }

    // a file from another version, or edited by hand, must not break the editor
    private static PhotoEdit Sound(PhotoEdit e) => new PhotoEdit().With(e) with
    {
        Own = e.Own ?? new(),
        Curve = e.Curve is { Length: 5 } ? e.Curve : new PhotoEdit().Curve,
        Bands = e.Bands is { } b && b.Length == PhotoEdit.BandNames.Count && b.All(x => x is not null) ? b : new PhotoEdit().Bands,
        Effects = [.. (e.Effects ?? []).Where(x => PhotoEffect.All.Any(k => k.Name == x?.Name)).Take(PhotoEdit.MostEffects)],
    };

    /// <summary>Why it could not be kept, or null.</summary>
    public string? Save()
    {
        if (_unreadable)
            return "The saved filters file could not be read, so it is not being written over.";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            File.WriteAllText(_path + ".new", JsonSerializer.Serialize(Filters));
            File.Move(_path + ".new", _path, overwrite: true);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return ex.Message;
        }
    }
}
