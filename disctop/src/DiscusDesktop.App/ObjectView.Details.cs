using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace DiscusDesktop.App;

// The small parts that make a case read as a thing: hinges, clips, hubs, screws, reels and the shine on clear plastic.
internal sealed partial class ObjectView
{
    private readonly AxisAngleRotation3D _reelLeft = new(new Vector3D(0, 0, 1), 0), _reelRight = new(new Vector3D(0, 0, 1), 0);

    // light off a smooth surface: added over what is there, so it brightens and never hides
    private static Material Shine(byte strength) => new EmissiveMaterial(new LinearGradientBrush(
    [
        new GradientStop(Color.FromArgb(0, 0, 0, 0), 0.18), new GradientStop(Color.FromArgb(strength, 255, 255, 255), 0.27),
        new GradientStop(Color.FromArgb(0, 0, 0, 0), 0.36), new GradientStop(Color.FromArgb(0, 0, 0, 0), 0.5),
        new GradientStop(Color.FromArgb((byte)(strength / 2), 255, 255, 255), 0.56), new GradientStop(Color.FromArgb(0, 0, 0, 0), 0.64),
    ], new Point(0, 0), new Point(1, 1)));

    private static Material Gloss(Color colour, byte shine = 160) => new MaterialGroup
    {
        Children = { new DiffuseMaterial(new SolidColorBrush(colour)), new SpecularMaterial(new SolidColorBrush(Color.FromRgb(shine, shine, shine)), 55) },
    };

    private static void Block(Model3DGroup into, double x, double y, double z, double wide, double tall, double deep, Material all) =>
        Box(into, x - wide / 2, x + wide / 2, y - tall / 2, y + tall / 2, z, z + deep, all, all, all);

    // a round stud standing up from z
    private static Model3DGroup Stud(double x, double y, double z, double radius, double deep, Material side, Material cap)
    {
        const int steps = 32;
        var group = new Model3DGroup();
        var top = new MeshGeometry3D();
        var wall = new MeshGeometry3D();
        top.Positions.Add(new Point3D(x, y, z + deep));
        top.TextureCoordinates.Add(new Point(0.5, 0.5));
        for (var i = 0; i <= steps; i++)
        {
            var (sin, cos) = Math.SinCos(i * Math.PI * 2 / steps);
            top.Positions.Add(new Point3D(x + cos * radius, y + sin * radius, z + deep));
            top.TextureCoordinates.Add(new Point(0.5 + cos / 2, 0.5 - sin / 2));
            wall.Positions.Add(new Point3D(x + cos * radius, y + sin * radius, z));
            wall.Positions.Add(new Point3D(x + cos * radius, y + sin * radius, z + deep));
        }
        for (var i = 0; i < steps; i++)
        {
            foreach (var corner in new[] { 0, i + 1, i + 2 })
                top.TriangleIndices.Add(corner);
            var o = i * 2;
            foreach (var corner in new[] { o, o + 2, o + 1, o + 1, o + 2, o + 3 })
                wall.TriangleIndices.Add(corner);
        }
        group.Children.Add(new GeometryModel3D(wall, side));
        group.Children.Add(new GeometryModel3D(top, cap));
        return group;
    }

    // a hub with teeth (a reel) or a plain cross (a screw head), drawn rather than loaded
    private static Material Toothed(int teeth, Color face, Color cut)
    {
        var drawing = new DrawingGroup();
        using (var dc = drawing.Open())
        {
            var middle = new Point(50, 50);
            dc.DrawEllipse(new SolidColorBrush(face), null, middle, 50, 50);
            dc.DrawEllipse(new SolidColorBrush(cut), null, middle, 24, 24);
            var pen = new Pen(new SolidColorBrush(face), 9);
            for (var i = 0; i < teeth; i++)
            {
                var (sin, cos) = Math.SinCos(i * Math.PI * 2 / teeth);
                dc.DrawLine(pen, new Point(50 + cos * 26, 50 + sin * 26), new Point(50 + cos * 11, 50 + sin * 11));
            }
        }
        return new DiffuseMaterial(new DrawingBrush(drawing));
    }

    private static void LidParts(CaseObject item, Model3DGroup lid, double w, double h, double d)
    {
        var clear = Gloss(Color.FromRgb(206, 216, 226), 230);
        switch (item.Holds)
        {
            case Held.Disc when item.Width > item.Height: // a jewel case: knuckles along the hinge, tabs that hold the booklet
                foreach (var y in new[] { -h * 0.86, -h * 0.3, h * 0.3, h * 0.86 })
                    Block(lid, -w - 0.012, y, 0.004, 0.03, h * 0.16, d * 0.8, clear);
                foreach (var y in new[] { -h * 0.62, h * 0.62 })
                    Block(lid, w - 0.05, y, -0.014, 0.05, h * 0.2, 0.014, clear);
                break;
            case Held.Disc or Held.Card: // a plastic keep case: a catch on the open edge, clips for the booklet
                foreach (var y in new[] { -h * 0.45, h * 0.45 })
                {
                    Block(lid, w + 0.008, y, 0, 0.02, h * 0.14, d * 0.6, Gloss(item.Shell));
                    Block(lid, w - 0.07, y, -0.018, 0.09, h * 0.08, 0.018, Gloss(item.Shell));
                }
                break;
        }
        // the shine on the front, last, so it lies over the print
        if (item.Holds != Held.Record)
            lid.Children.Add(Quad(Shine(46), new(-w, h, d + 0.002), new(-w, -h, d + 0.002), new(w, -h, d + 0.002), new(w, h, d + 0.002)));
    }

    private void TrayParts(CaseObject item, Model3DGroup body, double w, double h, double d)
    {
        var dark = Gloss(Color.FromRgb(44, 46, 54), 90);
        switch (item.Holds)
        {
            case Held.Disc:
                var radius = Math.Min(w, h) * 2 * 0.44;
                var hub = radius * 0.115;
                // the hub the disc clicks on to, with its push button
                body.Children.Add(Stud(0, 0, 0, hub, 0.03, dark, Toothed(6, Color.FromRgb(72, 74, 84), Color.FromRgb(24, 25, 30))));
                if (item.Width > item.Height) // the ribbed strip of a jewel case tray
                    for (var i = 0; i < 26; i++)
                        Block(body, -w + 0.05, -h * 0.92 + i * h * 1.84 / 25, 0.001, 0.07, h * 0.022, 0.012, dark);
                else
                    foreach (var y in new[] { -h * 0.5, h * 0.5 })
                        Block(body, -w + 0.035, y, 0.001, 0.04, h * 0.3, 0.02, Gloss(item.Shell));
                break;
            case Held.Record: // the paper inner sleeve the record has half left
                var paper = Gloss(Color.FromRgb(238, 233, 220), 20);
                Block(body, w * 0.06, 0, 0.002, w * 1.72, h * 1.86, 0.002, paper);
                break;
        }
    }

    // on the cassette: screws, the openings for the heads, and reels that turn
    private void TapeParts(Model3DGroup tape, double w, double h, double top)
    {
        var screw = Toothed(4, Color.FromRgb(188, 190, 196), Color.FromRgb(70, 72, 78));
        var steel = Gloss(Color.FromRgb(150, 152, 158));
        foreach (var (x, y) in new[] { (-0.86, 0.8), (0.86, 0.8), (-0.86, -0.8), (0.86, -0.8), (0.0, -0.62) })
            tape.Children.Add(Stud(x * w * 0.46, y * h * 0.45, top, w * 0.018, 0.004, steel, screw));
        foreach (var x in new[] { -0.44, -0.18, 0.18, 0.44 })
            Block(tape, x * w * 0.46, -h * 0.4, top - 0.002, w * 0.07, h * 0.075, 0.004, Gloss(Color.FromRgb(8, 8, 10), 30));

        // where the label's window is drawn, in the same proportions
        var drawn = 900 * h / w;
        var y0 = -55 / drawn * h * 0.9;
        foreach (var (side, turn, wound) in new[] { (-1, _reelLeft, 1.9), (1, _reelRight, 1.25) })
        {
            var x = side * 132 / 900.0 * w * 0.92;
            var r = 60 / 900.0 * w * 0.92;
            var pack = Stud(x, y0, top + 0.001, Math.Min(r * wound, 75 / 900.0 * w * 0.92), 0.002, Gloss(Color.FromRgb(58, 40, 30), 60), Gloss(Color.FromRgb(58, 40, 30), 60));
            var reel = Stud(x, y0, top + 0.004, r * 0.82, 0.008, Gloss(Color.FromRgb(232, 228, 218)), Toothed(6, Color.FromRgb(232, 228, 218), Color.FromRgb(20, 18, 18)));
            reel.Transform = new RotateTransform3D(turn, new Point3D(x, y0, 0));
            tape.Children.Add(pack);
            tape.Children.Add(reel);
        }
    }
}
