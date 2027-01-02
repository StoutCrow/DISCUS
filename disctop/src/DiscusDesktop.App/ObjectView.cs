using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace DiscusDesktop.App;

/// <summary>What is inside a case: a record that slides out of its sleeve, a disc on its hub, a tape shell or a game card.</summary>
internal enum Held { Record, Disc, Tape, Card }

/// <summary>A case to be turned in the hand. Sizes are in decimetres; each face is drawn from a WPF element.</summary>
internal sealed record CaseObject(double Width, double Height, double Depth, Color Shell, Held Holds,
    FrameworkElement Front, FrameworkElement Back, FrameworkElement Lid, FrameworkElement Tray, FrameworkElement Spine, FrameworkElement Medium)
{
    /// <summary>A record's other side, drawn mirrored so that it reads right once turned over.</summary>
    public FrameworkElement? MediumBack { get; init; }

    /// <summary>A cassette box hinges along its foot; everything else opens like a book.</summary>
    public bool HingeAtFoot => Holds == Held.Tape;
}

/// <summary>Shows a <see cref="CaseObject"/> in three dimensions: drag to turn it, roll the wheel to come closer, double-click to
/// open or shut it.</summary>
internal sealed partial class ObjectView : Border
{
    private readonly Viewport3D _viewport = new() { ClipToBounds = true };
    private readonly PerspectiveCamera _camera = new() { FieldOfView = 28, LookDirection = new Vector3D(0, 0, -1) };
    private readonly Model3DGroup _scene = new();
    private readonly AxisAngleRotation3D _yaw = new(new Vector3D(0, 1, 0), 0), _pitch = new(new Vector3D(1, 0, 0), 0), _hinge = new(new Vector3D(0, 1, 0), 0);
    private readonly TranslateTransform3D _centre = new(), _slide = new();
    private readonly AxisAngleRotation3D _turning = new(new Vector3D(0, 0, 1), 0);
    private Model3DGroup? _body;
    private GeometryModel3D? _spine;
    private CaseObject? _case;
    private readonly AxisAngleRotation3D _flip = new(new Vector3D(0, 1, 0), 0);
    private readonly TranslateTransform3D _lift = new();
    private readonly HashSet<Model3D> _inside = [], _pages = [];
    private Point _pressed;
    private Model3D? _under;

    /// <summary>Which side of a record is up.</summary>
    public bool SideB { get; set; }

    /// <summary>The disc in an open case is being pulled out.</summary>
    public event Action? TakenOut;

    /// <summary>The booklet in an open case was clicked.</summary>
    public event Action? BookletAsked;

    private double _toYaw, _toPitch, _open, _toOpen, _zoom = 1;
    private Point? _grip;
    private bool _running;
    private TimeSpan _last;

    public bool Spinning { get => _spinning; set { _spinning = value; Run(); } }
    private bool _spinning;
    public bool IsOpen => _toOpen > 0.5;

    /// <summary>Raised when a double-click opens or shuts the case.</summary>
    public event Action<bool>? Opened;

    public ObjectView()
    {
        Background = Brushes.Transparent; // so that it takes the mouse all over
        Cursor = Cursors.SizeAll;
        var shadow = new System.Windows.Shapes.Ellipse
        {
            Height = 34, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(170, 0, 170, 14), IsHitTestVisible = false,
            Fill = new RadialGradientBrush(Color.FromArgb(120, 0, 0, 0), Color.FromArgb(0, 0, 0, 0)),
        };
        Child = new Grid { Children = { shadow, _viewport } };
        _viewport.Camera = _camera;
        var lights = new Model3DGroup
        {
            Children = { new AmbientLight(Color.FromRgb(150, 150, 150)), new DirectionalLight(Color.FromRgb(120, 120, 120), new Vector3D(0.35, -0.45, -1)) },
        };
        _viewport.Children.Add(new ModelVisual3D { Content = lights });
        _viewport.Children.Add(new ModelVisual3D { Content = _scene });
        SizeChanged += (_, _) => Apply();
        IsVisibleChanged += (_, _) => Run();
    }

    public void Show(CaseObject item)
    {
        _case = item;
        _scene.Children.Clear();
        _inside.Clear();
        _pages.Clear();
        SideB = false;
        _flip.Angle = 0;
        _lift.OffsetZ = 0;
        double w = item.Width / 2, h = item.Height / 2, d = item.Depth / 2;
        var shell = Plain(item.Shell);

        var lid = new Model3DGroup();
        Box(lid, -w, w, -h, h, 0, d, Face(item.Front, 50), Face(item.Lid), shell, turnBack: item.HingeAtFoot);
        _pages.Add(lid.Children[1]); // the inside of the lid
        _hinge.Axis = item.HingeAtFoot ? new Vector3D(1, 0, 0) : new Vector3D(0, 1, 0);
        LidParts(item, lid, w, h, d);
        lid.Transform = new RotateTransform3D(_hinge, item.HingeAtFoot ? new Point3D(0, -h, 0) : new Point3D(-w, 0, 0));

        _body = new Model3DGroup();
        Box(_body, -w, w, -h, h, -d, 0, Face(item.Tray), Face(item.Back, 30), shell);
        TrayParts(item, _body, w, h, d);
        _body.Children.Add(Medium(item));
        _body.Children.Add(lid);
        _spine = Quad(Face(item.Spine), new(-w - 0.002, h, -d), new(-w - 0.002, -h, -d), new(-w - 0.002, -h, d), new(-w - 0.002, h, d));

        var turned = new Model3DGroup { Children = { _body } };
        turned.Transform = new Transform3DGroup
        {
            Children = { _centre, new RotateTransform3D(_yaw), new RotateTransform3D(_pitch) },
        };
        _scene.Children.Add(turned);
        _open = _toOpen = 0;
        _zoom = 1;
        // it comes up from side-on and settles facing you
        (_yaw.Angle, _pitch.Angle) = (-75, 4);
        View("Front");
    }

    /// <summary>Turns to the front, the back, or opens it. <paramref name="at"/> once makes it jump there with no movement.</summary>
    public void View(string face, bool atOnce = false)
    {
        var yaw = face switch { "Back" => 162.0, "Inside" => 0.0, _ => -18.0 };
        _toYaw = yaw + 360 * Math.Round((_yaw.Angle - yaw) / 360); // the shortest way round
        _toPitch = face == "Inside" ? 12 : 8;
        _toOpen = face == "Inside" ? 1 : 0;
        if (atOnce || !Motion.ShouldAnimate(this))
            (_yaw.Angle, _pitch.Angle, _open) = (_toYaw, _toPitch, _toOpen);
        Apply();
        Run();
    }

    private void Run()
    {
        var wanted = IsVisible && _case is not null;
        if (wanted && !_running)
        {
            _last = default;
            CompositionTarget.Rendering += Frame;
        }
        else if (!wanted && _running)
            CompositionTarget.Rendering -= Frame;
        _running = wanted;
    }

    private void Frame(object? sender, EventArgs e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime;
        var dt = _last == default ? 0.016 : Math.Min(0.05, (now - _last).TotalSeconds);
        if (dt <= 0)
            return;
        _last = now;
        if (_spinning && _grip is null && Motion.ShouldAnimate(this))
            _toYaw = _yaw.Angle + 2400 * dt / 6.0;
        var ease = 1 - Math.Exp(-dt * 7);
        _yaw.Angle += (_toYaw - _yaw.Angle) * ease;
        _pitch.Angle += (_toPitch - _pitch.Angle) * ease;
        _open += (_toOpen - _open) * (1 - Math.Exp(-dt * 5));
        if (_case?.Holds == Held.Record)
        {
            _flip.Angle += ((SideB ? 180 : 0) - _flip.Angle) * (1 - Math.Exp(-dt * 6));
            // it comes up off the sleeve to turn over
            _lift.OffsetZ = Math.Sin(_flip.Angle * Math.PI / 180) * _case.Width * 0.5;
        }
        if (_case?.Holds is Held.Record or Held.Disc && _open > 0.9 && Motion.ShouldAnimate(this))
            _turning.Angle = (_turning.Angle - dt * (_case.Holds == Held.Record ? 60 : 24)) % 360;
        if (_case?.Holds is Held.Tape && _open > 0.9 && Motion.ShouldAnimate(this))
        {
            _reelLeft.Angle = (_reelLeft.Angle - dt * 70) % 360;
            _reelRight.Angle = (_reelRight.Angle - dt * 110) % 360;
        }
        Apply();
    }

    private void Apply()
    {
        if (_case is null || _body is null || _spine is null)
            return;
        double w = _case.Width, h = _case.Height;
        _hinge.Angle = _case.HingeAtFoot ? 168 * _open : -172 * _open;
        // an open case is twice as big one way, and stays centred as it opens
        (_centre.OffsetX, _centre.OffsetY) = _case.HingeAtFoot ? (0.0, h / 2 * _open) : (w / 2 * _open, 0.0);
        _slide.OffsetX = _case.Holds == Held.Record ? w * 0.34 * Math.Max(0, _open * 2 - 1) : 0;
        var shut = _open < 0.04;
        if (shut != _body.Children.Contains(_spine))
        {
            if (shut) _body.Children.Add(_spine);
            else _body.Children.Remove(_spine);
        }
        var wide = w * (_case.HingeAtFoot ? 1 : 1 + _open) + _slide.OffsetX;
        var tall = h * (_case.HingeAtFoot ? 1 + _open : 1);
        var aspect = ActualHeight > 0 ? ActualWidth / ActualHeight : 1.6;
        var half = Math.Tan(_camera.FieldOfView * Math.PI / 360); // the camera's angle is across
        _camera.Position = new Point3D(0, 0, Math.Max(wide / 2 / half, tall / 2 * aspect / half) * 1.18 / _zoom + _case.Depth);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        e.Handled = true;
        if (e.ClickCount == 2)
        {
            View(IsOpen ? "Front" : "Inside");
            Sounds.Play("case");
            Opened?.Invoke(IsOpen);
            return;
        }
        _under = _open > 0.9 ? (VisualTreeHelper.HitTest(_viewport, e.GetPosition(_viewport)) as RayMeshGeometry3DHitTestResult)?.ModelHit : null;
        _grip = _pressed = e.GetPosition(this);
        CaptureMouse();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_grip is not { } from)
            return;
        var at = e.GetPosition(this);
        if (_under is { } part && _inside.Contains(part) && TakenOut is not null)
        {
            if ((at - _pressed).Length < 8)
                return;
            _grip = null;
            _under = null;
            ReleaseMouseCapture();
            TakenOut.Invoke();
            return;
        }
        _grip = at;
        _toYaw += (at.X - from.X) * 0.5;
        _toPitch = Math.Clamp(_toPitch + (at.Y - from.Y) * 0.4, -70, 70);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        var clicked = _grip is not null && (e.GetPosition(this) - _pressed).Length < 5 && _under is { } part && _pages.Contains(part);
        _grip = null;
        _under = null;
        ReleaseMouseCapture();
        if (clicked)
            BookletAsked?.Invoke();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        _grip = null;
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        _zoom = Math.Clamp(_zoom * (e.Delta > 0 ? 1.12 : 1 / 1.12), 0.6, 2.6);
        e.Handled = true;
        Apply();
    }

    // ---- shapes ----

    private static Material Plain(Color colour) => new DiffuseMaterial(new SolidColorBrush(colour));

    private static Material Face(FrameworkElement drawn, byte gloss = 0)
    {
        Material paper = new DiffuseMaterial(new VisualBrush(drawn));
        if (gloss == 0)
            return paper;
        return new MaterialGroup { Children = { paper, new SpecularMaterial(new SolidColorBrush(Color.FromRgb(gloss, gloss, gloss)), 40) } };
    }

    // corners in the order top left, bottom left, bottom right, top right, as seen from the side that shows
    private static GeometryModel3D Quad(Material material, Point3D a, Point3D b, Point3D c, Point3D d, bool turned = false)
    {
        Point[] uv = turned ? [new(1, 1), new(1, 0), new(0, 0), new(0, 1)] : [new(0, 0), new(0, 1), new(1, 1), new(1, 0)];
        var mesh = new MeshGeometry3D { Positions = [a, b, c, d], TextureCoordinates = [.. uv], TriangleIndices = [0, 1, 2, 0, 2, 3] };
        return new GeometryModel3D(mesh, material);
    }

    private static void Box(Model3DGroup into, double x0, double x1, double y0, double y1, double z0, double z1, Material front, Material back, Material edge, bool turnBack = false)
    {
        into.Children.Add(Quad(front, new(x0, y1, z1), new(x0, y0, z1), new(x1, y0, z1), new(x1, y1, z1)));
        into.Children.Add(Quad(back, new(x1, y1, z0), new(x1, y0, z0), new(x0, y0, z0), new(x0, y1, z0), turnBack));
        into.Children.Add(Quad(edge, new(x0, y1, z0), new(x0, y0, z0), new(x0, y0, z1), new(x0, y1, z1)));
        into.Children.Add(Quad(edge, new(x1, y1, z1), new(x1, y0, z1), new(x1, y0, z0), new(x1, y1, z0)));
        into.Children.Add(Quad(edge, new(x0, y1, z0), new(x0, y1, z1), new(x1, y1, z1), new(x1, y1, z0)));
        into.Children.Add(Quad(edge, new(x0, y0, z1), new(x0, y0, z0), new(x1, y0, z0), new(x1, y0, z1)));
    }

    // a flat ring, both sides, with the picture laid across it
    private static GeometryModel3D Ring(Material material, double outer, double inner, double z)
    {
        const int steps = 96;
        var mesh = new MeshGeometry3D();
        for (var i = 0; i <= steps; i++)
        {
            var (sin, cos) = Math.SinCos(i * Math.PI * 2 / steps);
            foreach (var r in new[] { outer, inner })
            {
                mesh.Positions.Add(new Point3D(cos * r, sin * r, z));
                mesh.TextureCoordinates.Add(new Point(0.5 + cos * r / outer / 2, 0.5 - sin * r / outer / 2));
            }
        }
        for (var i = 0; i < steps; i++)
        {
            var o = i * 2;
            foreach (var corner in new[] { o, o + 2, o + 1, o + 1, o + 2, o + 3 })
                mesh.TriangleIndices.Add(corner);
        }
        return new GeometryModel3D(mesh, material) { BackMaterial = Plain(Color.FromRgb(150, 156, 166)) };
    }

    private Model3D Medium(CaseObject item)
    {
        double w = item.Width, h = item.Height, d = item.Depth;
        var face = Face(item.Medium, item.Holds is Held.Record or Held.Disc ? (byte)110 : (byte)30);
        var group = new Model3DGroup();
        switch (item.Holds)
        {
            case Held.Record or Held.Disc:
                var radius = Math.Min(w, h) * (item.Holds == Held.Record ? 0.48 : 0.44);
                var ring = Ring(face, radius, item.Holds == Held.Record ? radius * 0.025 : radius * 0.125, 0);
                if (item.Holds == Held.Disc)
                    ring.BackMaterial = Gloss(Color.FromRgb(196, 204, 218), 255);
                if (item.Holds == Held.Record)
                    ring.BackMaterial = Plain(Color.FromRgb(14, 14, 16));
                if (item.MediumBack is { } other)
                    ring.BackMaterial = Face(other, 110);
                ring.Transform = new RotateTransform3D(_turning);
                group.Children.Add(ring);
                _inside.Add(ring);
                var sheen = Ring(Shine((byte)(item.Holds == Held.Record ? 90 : 60)), radius, radius * 0.34, 0.003);
                sheen.BackMaterial = null;
                group.Children.Add(sheen);
                _inside.Add(sheen);
                group.Transform = new Transform3DGroup { Children = { new RotateTransform3D(_flip), _lift, _slide, new TranslateTransform3D(0, 0, item.Holds == Held.Record ? 0.01 : 0.022) } };
                break;
            case Held.Tape:
                Box(group, -w * 0.46, w * 0.46, -h * 0.45, h * 0.45, 0.002, d * 0.34, face, Plain(Colors.Black), Gloss(Color.FromRgb(28, 27, 30), 90));
                TapeParts(group, w, h, d * 0.34);
                break;
            default:
                Box(group, -w * 0.15, w * 0.15, -h * 0.13, h * 0.13, 0.002, d * 0.3, face, Plain(Colors.Black), Plain(Color.FromRgb(40, 40, 44)));
                for (var i = 0; i < 9; i++) // its gold contacts
                    Block(group, -w * 0.11 + i * w * 0.0275, -h * 0.1, d * 0.3, w * 0.016, h * 0.035, 0.002, Gloss(Color.FromRgb(222, 180, 76), 220));
                break;
        }
        return group;
    }
}
