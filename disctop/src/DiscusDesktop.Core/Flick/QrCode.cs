using System.Text;

namespace DiscusDesktop.Core.Flick;

/// <summary>A small QR code encoder: bytes only, error correction level M, versions 1 to 15 (about 400 bytes),
/// which covers a pairing link. Follows ISO/IEC 18004.</summary>
public static class QrCode
{
    // per version at level M: error correction bytes in each block, and how many blocks
    private static readonly (int Check, int Blocks)[] Levels =
    [
        (10, 1), (16, 1), (26, 1), (18, 2), (24, 2), (16, 4), (18, 4), (22, 4), (22, 5), (26, 5), (30, 5), (22, 8), (22, 9), (24, 9), (24, 10),
    ];

    /// <summary>The modules, [row, column], true for dark. The 4 module quiet zone around it is the caller's to draw.</summary>
    public static bool[,] Encode(string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        for (var version = 1; version <= Levels.Length; version++)
        {
            var (check, blocks) = Levels[version - 1];
            var total = RawModules(version) / 8;
            var room = total - check * blocks;
            var lengthBits = version < 10 ? 8 : 16;
            if (4 + lengthBits + bytes.Length * 8 > room * 8)
                continue;
            return Draw(version, Interleave(Data(bytes, lengthBits, room), check, blocks, total));
        }
        throw new ArgumentException("Too long for a QR code.", nameof(text));
    }

    private static byte[] Data(byte[] bytes, int lengthBits, int room)
    {
        var data = new byte[room];
        var at = 0;
        Put(0b0100, 4); // byte mode
        Put(bytes.Length, lengthBits);
        foreach (var b in bytes)
            Put(b, 8);
        at = Math.Min(at + 4, room * 8); // terminator
        for (var i = (at + 7) / 8; i < room; i++)
            data[i] = (byte)((i - (at + 7) / 8) % 2 == 0 ? 0xEC : 0x11);
        return data;

        void Put(int value, int bits)
        {
            for (var i = bits - 1; i >= 0; i--, at++)
                data[at / 8] |= (byte)(((value >> i) & 1) << (7 - at % 8));
        }
    }

    /// <summary>Splits into blocks, gives each its Reed-Solomon bytes, and interleaves them as they go on the code.</summary>
    private static byte[] Interleave(byte[] data, int check, int blocks, int total)
    {
        var shortBlocks = blocks - total % blocks;
        var shortLength = total / blocks - check;
        var parts = new List<(byte[] Data, byte[] Check)>();
        for (int i = 0, at = 0; i < blocks; i++)
        {
            var part = data[at..(at += shortLength + (i < shortBlocks ? 0 : 1))];
            parts.Add((part, Remainder(part, check)));
        }
        var result = new List<byte>(total);
        for (var i = 0; i <= shortLength; i++)
            result.AddRange(parts.Where(p => i < p.Data.Length).Select(p => p.Data[i]));
        for (var i = 0; i < check; i++)
            result.AddRange(parts.Select(p => p.Check[i]));
        return [.. result];
    }

    private static byte[] Remainder(byte[] data, int degree)
    {
        var divisor = new byte[degree];
        divisor[degree - 1] = 1;
        var root = 1;
        for (var i = 0; i < degree; i++)
        {
            for (var j = 0; j < degree; j++)
                divisor[j] = (byte)(Multiply(divisor[j], root) ^ (j + 1 < degree ? divisor[j + 1] : 0));
            root = Multiply(root, 2);
        }
        var result = new byte[degree];
        foreach (var b in data)
        {
            var factor = b ^ result[0];
            Array.Copy(result, 1, result, 0, degree - 1);
            result[degree - 1] = 0;
            for (var j = 0; j < degree; j++)
                result[j] ^= (byte)Multiply(divisor[j], factor);
        }
        return result;
    }

    private static int Multiply(int x, int y)
    {
        var z = 0;
        for (var i = 7; i >= 0; i--)
        {
            z = (z << 1) ^ ((z >> 7) * 0x11D);
            z ^= ((y >> i) & 1) * x;
        }
        return z & 0xFF;
    }

    private static int RawModules(int version)
    {
        var result = (16 * version + 128) * version + 64;
        if (version >= 2)
        {
            var aligns = version / 7 + 2;
            result -= (25 * aligns - 10) * aligns - 55;
            if (version >= 7)
                result -= 36;
        }
        return result;
    }

    private static bool[,] Draw(int version, byte[] codewords)
    {
        var size = version * 4 + 17;
        var dark = new bool[size, size];
        var fixedModule = new bool[size, size]; // patterns: no data there and no mask

        void Set(int row, int column, bool on)
        {
            dark[row, column] = on;
            fixedModule[row, column] = true;
        }

        for (var i = 0; i < size; i++) // timing
        {
            Set(6, i, i % 2 == 0);
            Set(i, 6, i % 2 == 0);
        }
        foreach (var (cr, cc) in new[] { (3, 3), (3, size - 4), (size - 4, 3) }) // finders with their separators
            for (var dr = -4; dr <= 4; dr++)
                for (var dc = -4; dc <= 4; dc++)
                {
                    var (r, c) = (cr + dr, cc + dc);
                    var ring = Math.Max(Math.Abs(dr), Math.Abs(dc));
                    if (r >= 0 && r < size && c >= 0 && c < size)
                        Set(r, c, ring is not (2 or 4));
                }
        if (version > 1)
        {
            var count = version / 7 + 2;
            var step = (version * 4 + count * 2 + 1) / (count * 2 - 2) * 2;
            var positions = new int[count];
            positions[0] = 6;
            for (int i = count - 1, at = size - 7; i > 0; i--, at -= step)
                positions[i] = at;
            for (var i = 0; i < count; i++)
                for (var j = 0; j < count; j++)
                {
                    if ((i, j) == (0, 0) || (i, j) == (0, count - 1) || (i, j) == (count - 1, 0))
                        continue;
                    for (var dr = -2; dr <= 2; dr++)
                        for (var dc = -2; dc <= 2; dc++)
                            Set(positions[i] + dr, positions[j] + dc, Math.Max(Math.Abs(dr), Math.Abs(dc)) != 1);
                }
        }

        void Format(int mask)
        {
            var rest = mask; // level M is 00, so the data is the mask alone
            for (var i = 0; i < 10; i++)
                rest = (rest << 1) ^ ((rest >> 9) * 0x537);
            var bits = ((mask << 10) | rest) ^ 0x5412;
            bool Bit(int i) => ((bits >> i) & 1) != 0;
            for (var i = 0; i <= 5; i++)
                Set(i, 8, Bit(i));
            Set(7, 8, Bit(6));
            Set(8, 8, Bit(7));
            Set(8, 7, Bit(8));
            for (var i = 9; i < 15; i++)
                Set(8, 14 - i, Bit(i));
            for (var i = 0; i < 8; i++)
                Set(8, size - 1 - i, Bit(i));
            for (var i = 8; i < 15; i++)
                Set(size - 15 + i, 8, Bit(i));
            Set(size - 8, 8, true);
        }

        Format(0); // reserves the places
        if (version >= 7)
        {
            var rest = version;
            for (var i = 0; i < 12; i++)
                rest = (rest << 1) ^ ((rest >> 11) * 0x1F25);
            var bits = (version << 12) | rest;
            for (var i = 0; i < 18; i++)
            {
                var on = ((bits >> i) & 1) != 0;
                Set(i / 3, size - 11 + i % 3, on);
                Set(size - 11 + i % 3, i / 3, on);
            }
        }

        // the data zigzags up and down in pairs of columns, from the right
        var bit = 0;
        for (var right = size - 1; right >= 1; right -= 2)
        {
            if (right == 6)
                right = 5;
            for (var step = 0; step < size; step++)
                for (var j = 0; j < 2; j++)
                {
                    var column = right - j;
                    var row = ((right + 1) & 2) == 0 ? size - 1 - step : step;
                    if (fixedModule[row, column] || bit >= codewords.Length * 8)
                        continue;
                    dark[row, column] = ((codewords[bit / 8] >> (7 - bit % 8)) & 1) != 0;
                    bit++;
                }
        }

        void Mask(int mask)
        {
            for (var y = 0; y < size; y++)
                for (var x = 0; x < size; x++)
                    if (!fixedModule[y, x] && mask switch
                    {
                        0 => (x + y) % 2 == 0,
                        1 => y % 2 == 0,
                        2 => x % 3 == 0,
                        3 => (x + y) % 3 == 0,
                        4 => (x / 3 + y / 2) % 2 == 0,
                        5 => x * y % 2 + x * y % 3 == 0,
                        6 => (x * y % 2 + x * y % 3) % 2 == 0,
                        _ => ((x + y) % 2 + x * y % 3) % 2 == 0,
                    })
                        dark[y, x] = !dark[y, x];
        }

        var (best, least) = (0, int.MaxValue);
        for (var mask = 0; mask < 8; mask++)
        {
            Format(mask);
            Mask(mask);
            var penalty = Penalty(dark);
            if (penalty < least)
                (best, least) = (mask, penalty);
            Mask(mask); // back off again
        }
        Format(best);
        Mask(best);
        return dark;
    }

    /// <summary>How hard a pattern is to read: long runs, solid squares, things that look like a finder, and imbalance.</summary>
    private static int Penalty(bool[,] dark)
    {
        var size = dark.GetLength(0);
        var score = 0;
        var on = 0;
        for (var line = 0; line < size; line++)
            foreach (var across in new[] { true, false })
            {
                var run = 0;
                var window = 0;
                for (var i = 0; i < size; i++)
                {
                    var module = across ? dark[line, i] : dark[i, line];
                    run = i > 0 && module == (across ? dark[line, i - 1] : dark[i - 1, line]) ? run + 1 : 1;
                    score += run == 5 ? 3 : run > 5 ? 1 : 0;
                    window = ((window << 1) | (module ? 1 : 0)) & 0x7FF;
                    if (i >= 10 && window is 0b10111010000 or 0b00001011101)
                        score += 40;
                }
            }
        for (var y = 0; y < size; y++)
            for (var x = 0; x < size; x++)
            {
                if (dark[y, x])
                    on++;
                if (y > 0 && x > 0 && dark[y, x] == dark[y - 1, x] && dark[y, x] == dark[y, x - 1] && dark[y, x] == dark[y - 1, x - 1])
                    score += 3;
            }
        return score + Math.Abs(on * 20 - size * size * 10) / (size * size) * 10;
    }
}
