// Paints Disctop's analog machines (its own drawing code) into public/art/*.png, so the web player shows the same ones.
// Run by ../make-analog-art.ps1.
using System.Buffers.Binary;
using System.IO.Compression;
using DiscusDesktop.Core;

var folder = args[0];
var scale = double.Parse(args[1], System.Globalization.CultureInfo.InvariantCulture);
Directory.CreateDirectory(folder);

var finish = Customise.Finish(null);
var parts = new (string Name, AnalogPicture Picture)[]
{
    ("vinyl-body", AnalogMachine.Draw(AnalogLook.Vinyl, true, scale, finish)),
    ("vinyl-platter", AnalogPaint.Platter(scale, Customise.Record(null))),
    ("vinyl-turning", AnalogPaint.RecordTurning(scale)),
    ("vinyl-arm", AnalogPaint.Arm(scale)),
    ("vinyl-shadow", AnalogPaint.ArmShadow(scale)),
    ("cd-body", AnalogMachine.Draw(AnalogLook.Cd, true, scale)),
    ("cd-well", AnalogPaint.CdWell(scale)),
    ("cd-turning", AnalogPaint.CdTurning(scale)),
    ("cd-hub", AnalogPaint.CdHub(scale)),
    ("tape-body", AnalogMachine.Draw(AnalogLook.Cassette, true, scale)),
    ("tape-inside", AnalogPaint.CassetteInside(scale)),
    ("tape-pack", AnalogPaint.TapePack(scale)),
    ("tape-glass", AnalogPaint.CassetteGlass(scale)),
    ("tape-shell", AnalogPaint.CassetteShell(scale)),
    ("tape-hub", AnalogPaint.ReelHub(scale)),
    ("tape-prev", AnalogMachine.Key(AnalogLook.Cassette, MachineKey.Previous, false, scale)),
    ("tape-play", AnalogMachine.Key(AnalogLook.Cassette, MachineKey.Play, false, scale)),
    ("tape-pause", AnalogMachine.Key(AnalogLook.Cassette, MachineKey.Pause, false, scale)),
    ("tape-next", AnalogMachine.Key(AnalogLook.Cassette, MachineKey.Next, false, scale)),
};

// the finishes and record colours of Disctop's Customize page; the first of each is already above
parts = [.. parts,
    .. Customise.Finishes.Skip(1).Select(f => ("vinyl-body-" + f.Id, AnalogMachine.Draw(AnalogLook.Vinyl, true, scale, f))),
    .. Customise.Records.Skip(1).Select(r => ("vinyl-platter-" + r.Id, AnalogPaint.Platter(scale, r)))];

foreach (var (name, p) in parts)
{
    File.WriteAllBytes(Path.Combine(folder, name + ".png"), Png(p));
    Console.WriteLine($"{name}: [{p.X}, {p.Y}, {p.Width}, {p.Height}]");
}
foreach (var look in new[] { AnalogLook.Vinyl, AnalogLook.Cd, AnalogLook.Cassette })
{
    var at = AnalogMachine.LayoutOf(look);
    Console.WriteLine($"{look} deck: {at.DeckX} {at.DeckY} {at.DeckScale}");
}

static byte[] Png(AnalogPicture p)
{
    // premultiplied BGRA to straight RGBA, each row led by the "up" filter
    int w = p.PixelWidth, h = p.PixelHeight;
    var rgba = new byte[w * h * 4];
    for (var i = 0; i < rgba.Length; i += 4)
    {
        int a = p.Bgra[i + 3];
        for (var c = 0; c < 3; c++)
            rgba[i + c] = a == 0 ? (byte)0 : (byte)Math.Min(255, (p.Bgra[i + 2 - c] * 255 + a / 2) / a);
        rgba[i + 3] = (byte)a;
    }
    var rows = new byte[h * (w * 4 + 1)];
    for (var y = 0; y < h; y++)
    {
        var at = y * (w * 4 + 1);
        rows[at] = 2;
        for (var x = 0; x < w * 4; x++)
            rows[at + 1 + x] = (byte)(rgba[y * w * 4 + x] - (y > 0 ? rgba[(y - 1) * w * 4 + x] : 0));
    }
    var packed = new MemoryStream();
    using (var z = new ZLibStream(packed, CompressionLevel.SmallestSize, true))
        z.Write(rows);

    var png = new MemoryStream();
    png.Write([137, 80, 78, 71, 13, 10, 26, 10]);
    var head = new byte[13];
    BinaryPrimitives.WriteInt32BigEndian(head, w);
    BinaryPrimitives.WriteInt32BigEndian(head.AsSpan(4), h);
    head[8] = 8; // bits
    head[9] = 6; // RGBA
    Chunk("IHDR", head);
    Chunk("IDAT", packed.ToArray());
    Chunk("IEND", []);
    return png.ToArray();

    void Chunk(string type, byte[] data)
    {
        var body = System.Text.Encoding.ASCII.GetBytes(type).Concat(data).ToArray();
        var four = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(four, data.Length);
        png.Write(four);
        png.Write(body);
        var crc = 0xFFFFFFFFu;
        foreach (var b in body)
        {
            crc ^= b;
            for (var k = 0; k < 8; k++)
                crc = (crc & 1) != 0 ? 0xEDB88320u ^ (crc >> 1) : crc >> 1;
        }
        BinaryPrimitives.WriteUInt32BigEndian(four, ~crc);
        png.Write(four);
    }
}
