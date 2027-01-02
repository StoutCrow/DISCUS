namespace DiscusDesktop.Core;

/// <summary>Two corrections of a photo, on its pixels (32 bits each, blue green red alpha): squaring up something shot at an
/// angle, and painting out a plain background.</summary>
public static class PictureTools
{
    /// <summary>The four-sided piece whose corners are given (top left, top right, bottom right, bottom left), drawn as a
    /// rectangle of the sides' average length.</summary>
    public static (byte[] Pixels, int Width, int Height) Straighten(byte[] pixels, int width, int height, IReadOnlyList<(double X, double Y)> corners)
    {
        var (p0, p1, p2, p3) = (corners[0], corners[1], corners[2], corners[3]);
        static double Long((double X, double Y) a, (double X, double Y) b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
        var wide = Math.Clamp((int)Math.Round((Long(p0, p1) + Long(p3, p2)) / 2), 1, 4096);
        var high = Math.Clamp((int)Math.Round((Long(p0, p3) + Long(p1, p2)) / 2), 1, 4096);

        // the perspective map from the unit square onto the four corners (Heckbert)
        var (dx1, dx2, dx3) = (p1.X - p2.X, p3.X - p2.X, p0.X - p1.X + p2.X - p3.X);
        var (dy1, dy2, dy3) = (p1.Y - p2.Y, p3.Y - p2.Y, p0.Y - p1.Y + p2.Y - p3.Y);
        var under = dx1 * dy2 - dx2 * dy1;
        var g = under == 0 ? 0 : (dx3 * dy2 - dx2 * dy3) / under;
        var h = under == 0 ? 0 : (dx1 * dy3 - dx3 * dy1) / under;
        var (a, b) = (p1.X - p0.X + g * p1.X, p3.X - p0.X + h * p3.X);
        var (d, e) = (p1.Y - p0.Y + g * p1.Y, p3.Y - p0.Y + h * p3.Y);

        var result = new byte[wide * high * 4];
        for (var y = 0; y < high; y++)
        {
            var v = (y + 0.5) / high;
            for (var x = 0; x < wide; x++)
            {
                var u = (x + 0.5) / wide;
                var w = g * u + h * v + 1;
                var sx = Math.Clamp((a * u + b * v + p0.X) / w - 0.5, 0, width - 1);
                var sy = Math.Clamp((d * u + e * v + p0.Y) / w - 0.5, 0, height - 1);
                var (left, top) = ((int)sx, (int)sy);
                var (right, bottom) = (Math.Min(left + 1, width - 1), Math.Min(top + 1, height - 1));
                var (fx, fy) = (sx - left, sy - top);
                for (var c = 0; c < 4; c++)
                {
                    var above = pixels[(top * width + left) * 4 + c] * (1 - fx) + pixels[(top * width + right) * 4 + c] * fx;
                    var below = pixels[(bottom * width + left) * 4 + c] * (1 - fx) + pixels[(bottom * width + right) * 4 + c] * fx;
                    result[(y * wide + x) * 4 + c] = (byte)Math.Round(above * (1 - fy) + below * fy);
                }
            }
        }
        return (result, wide, high);
    }

    /// <summary>Paints everything that can be reached from the edges and is near the edges' usual colour. Only a fairly plain
    /// background comes out cleanly.</summary>
    /// <param name="tolerance">How far from that colour still counts, 0 to 255 on the channel furthest off.</param>
    public static byte[] ClearBackground(byte[] pixels, int width, int height, int tolerance, (byte R, byte G, byte B) paint)
    {
        var edge = new List<int>();
        for (var x = 0; x < width; x++)
        {
            edge.Add(x);
            edge.Add((height - 1) * width + x);
        }
        for (var y = 1; y < height - 1; y++)
        {
            edge.Add(y * width);
            edge.Add(y * width + width - 1);
        }
        int Middle(int channel)
        {
            var all = edge.Select(i => pixels[i * 4 + channel]).Order().ToArray();
            return all[all.Length / 2];
        }
        var (blue, green, red) = (Middle(0), Middle(1), Middle(2));
        bool Like(int i) => Math.Abs(pixels[i * 4] - blue) <= tolerance && Math.Abs(pixels[i * 4 + 1] - green) <= tolerance
            && Math.Abs(pixels[i * 4 + 2] - red) <= tolerance;

        var result = (byte[])pixels.Clone();
        var seen = new bool[width * height];
        var waiting = new Stack<int>();
        void Reach(int i)
        {
            if (seen[i] || !Like(i))
                return;
            seen[i] = true;
            waiting.Push(i);
        }
        foreach (var i in edge)
            Reach(i);
        while (waiting.TryPop(out var at))
        {
            (result[at * 4], result[at * 4 + 1], result[at * 4 + 2], result[at * 4 + 3]) = (paint.B, paint.G, paint.R, 255);
            var x = at % width;
            if (x > 0)
                Reach(at - 1);
            if (x < width - 1)
                Reach(at + 1);
            if (at >= width)
                Reach(at - width);
            if (at + width < width * height)
                Reach(at + width);
        }
        return result;
    }
}
