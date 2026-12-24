using Tessa.Design.Controls;
using Tessa.Design.Rendering;
using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Windows.Input;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Automation.Provider;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Tessa.Design.Localization;
using Tessa.Desktop.Rendering;

namespace Tessa.Desktop.Controls;

// The section plane in the 3D view: a translucent quad in the accent colour where the plane
// cuts the box, with a round handle at its centre and its value beside the handle.
//
// Drag the handle to move the plane along its normal (the pointer's movement projected on
// the normal's direction on screen), drag its edge to tilt it about its centre (the edge
// follows the pointer). Arrow keys nudge it while the view has focus (Shift: bigger steps,
// Alt: tilt), Home and End go to the ends, Escape cancels a drag. A screen reader sees a
// slider for the position. Every change goes through PlaneCommand (with a PlaneEdit); the
// owner moves the plane and sets Plane back. While dragging, the quad follows the pointer at
// once and the command runs at most every few frames (slower when the owner takes long to
// recompute), so dragging stays smooth on the CPU renderer.
public sealed partial class SceneView
{
    public static readonly StyledProperty<ScenePlane?> PlaneProperty =
        AvaloniaProperty.Register<SceneView, ScenePlane?>(nameof(Plane));

    public static readonly StyledProperty<ICommand?> PlaneCommandProperty =
        AvaloniaProperty.Register<SceneView, ICommand?>(nameof(PlaneCommand));

    // Off for a thumbnail: the quad without the handle, and no interaction with it.
    public static readonly StyledProperty<bool> ShowsPlaneHandleProperty =
        AvaloniaProperty.Register<SceneView, bool>(nameof(ShowsPlaneHandle), true);

    // Off when the block is cut at the plane: the cap is the section, and a tint would change
    // its colours (only the outline and the handle are drawn then).
    public static readonly StyledProperty<bool> FillsPlaneProperty =
        AvaloniaProperty.Register<SceneView, bool>(nameof(FillsPlane), true);

    public bool FillsPlane { get => GetValue(FillsPlaneProperty); set => SetValue(FillsPlaneProperty, value); }

    public ScenePlane? Plane { get => GetValue(PlaneProperty); set => SetValue(PlaneProperty, value); }
    public ICommand? PlaneCommand { get => GetValue(PlaneCommandProperty); set => SetValue(PlaneCommandProperty, value); }
    public bool ShowsPlaneHandle { get => GetValue(ShowsPlaneHandleProperty); set => SetValue(ShowsPlaneHandleProperty, value); }

    private enum PlanePart { None, Handle, Edge }

    // Hit radii in device-independent pixels.
    private const double HandleRadius = 7, HandleHit = 11, EdgeHit = 6;
    private const double SmallStep = 0.01, LargeStep = 0.1, SmallAngle = 1, LargeAngle = 10;

    // Made on first use (a cursor needs the platform).
    private static Cursor? s_grab, s_vertical, s_horizontal;
    private static Cursor GrabCursor => s_grab ??= new Cursor(StandardCursorType.Hand);
    private static Cursor VerticalCursor => s_vertical ??= new Cursor(StandardCursorType.SizeNorthSouth);
    private static Cursor HorizontalCursor => s_horizontal ??= new Cursor(StandardCursorType.SizeWestEast);

    private PlanePart _hoverPart;
    private PlanePart _planeDrag;
    private Point _planePressedAt;
    private ScenePlane _planeAtPress;
    private Vector3 _pivot, _grabbed;
    private ScenePlane? _preview;
    private PlaneEdit? _pending;
    private DispatcherTimer? _throttle;
    private long _lastPush;
    private double _pushInterval = MinPushInterval;
    private bool _keyboardFocus;
    private bool _tilting;
    private IPointer? _dragPointer;

    private const double MinPushInterval = 33, MaxPushInterval = 250;

    private bool PlaneInteractive => ShowsPlaneHandle && Plane is not null && PlaneCommand is not null;

    // The plane as drawn: the preview while dragging, else the owner's.
    private ScenePlane? DrawnPlane => _planeDrag != PlanePart.None && _preview is { } p ? p : Plane;

    private float PixelsPerUnit() => _camera.Scale(Bounds.Width, Bounds.Height, Fit().Radius);

    private Point Screen(Vector3 p)
    {
        var (centre, radius) = Fit();
        var q = _camera.Project(p, centre, radius, Bounds.Width, Bounds.Height);
        return new Point(q.X, q.Y);
    }

    // The quad's corners (world) and its centre, or null when the plane misses the box.
    private (Vector3[] Corners, Vector3 Centre)? PlaneQuad(ScenePlane plane)
    {
        var corners = PlaneGizmo.BoxSection(plane.Normal, plane.Offset, BoxMin, BoxMax);
        if (corners.Length < 3) return null;
        return (corners, corners.Aggregate(Vector3.Zero, (s, c) => s + c) / corners.Length);
    }

    private (PlanePart Part, Vector3 At) HitPlane(Point p)
    {
        if (!PlaneInteractive || Plane is not { } plane || PlaneQuad(plane) is not var (corners, centre)) return (PlanePart.None, default);
        var at = new Vector2((float)p.X, (float)p.Y);
        var handle = Screen(centre);
        if (Vector2.Distance(at, new Vector2((float)handle.X, (float)handle.Y)) <= HandleHit) return (PlanePart.Handle, centre);
        float best = float.MaxValue;
        Vector3 grabbed = default;
        for (int i = 0; i < corners.Length; i++)
        {
            var (a, b) = (corners[i], corners[(i + 1) % corners.Length]);
            var (sa, sb) = (Screen(a), Screen(b));
            var va = new Vector2((float)sa.X, (float)sa.Y);
            var vb = new Vector2((float)sb.X, (float)sb.Y);
            float d = PlaneGizmo.DistanceToSegment(at, va, vb);
            if (d >= best) continue;
            best = d;
            // The projection is affine: the same fraction along the edge in 3D.
            var ab = vb - va;
            float t = ab.LengthSquared() > 0 ? Math.Clamp(Vector2.Dot(at - va, ab) / ab.LengthSquared(), 0, 1) : 0;
            grabbed = a + t * (b - a);
        }
        return best <= EdgeHit ? (PlanePart.Edge, grabbed) : (PlanePart.None, default);
    }

    private bool BeginPlaneDrag(PointerPressedEventArgs e)
    {
        var properties = e.GetCurrentPoint(this).Properties;
        if (!properties.IsLeftButtonPressed || e.KeyModifiers.HasFlag(KeyModifiers.Shift)) return false;
        var (part, at) = HitPlane(e.GetPosition(this));
        if (part == PlanePart.None || Plane is not { } plane) return false;
        _planeDrag = part;
        _planePressedAt = e.GetPosition(this);
        _planeAtPress = plane;
        _preview = plane;
        _tilting = part == PlanePart.Edge;
        _pivot = PlaneQuad(plane)!.Value.Centre;
        _grabbed = at;
        _dragPointer = e.Pointer;
        e.Pointer.Capture(this);
        Focus();
        e.Handled = true;
        InvalidateVisual();
        return true;
    }

    private void DragPlane(Point p)
    {
        var start = _planeAtPress;
        var delta = new Vector2((float)(p.X - _planePressedAt.X), (float)(p.Y - _planePressedAt.Y));
        float along = PlaneGizmo.AlongNormal(delta, _camera.Basis, start.Normal, PixelsPerUnit());
        if (_planeDrag == PlanePart.Handle)
        {
            float offset = Math.Clamp(start.Offset + along, start.Min, start.Max);
            _preview = start with { Offset = offset };
            Request(new PlaneEdit(_preview.Value.Position));
        }
        else
        {
            var arm = _grabbed - _pivot;
            var normal = PlaneGizmo.Tilt(start.Normal, arm, arm.Length(), along);
            var (lo, hi) = PlaneGizmo.Range(normal, BoxMin, BoxMax);
            _preview = new ScenePlane(normal, Vector3.Dot(normal, _pivot), lo, hi);
            var (azimuth, elevation) = PlaneGizmo.Angles(normal);
            Request(new PlaneEdit(_preview.Value.Position, azimuth, elevation, _pivot));
        }
        InvalidateVisual();
    }

    private void EndPlaneDrag(IPointer pointer, bool cancel = false)
    {
        _dragPointer = null;
        if (cancel)
        {
            var start = _planeAtPress;
            var (azimuth, elevation) = PlaneGizmo.Angles(start.Normal);
            _pending = _tilting ? new PlaneEdit(start.Position, azimuth, elevation) : new PlaneEdit(start.Position);
        }
        _planeDrag = PlanePart.None;
        _preview = null;
        _tilting = false;
        pointer.Capture(null);
        Flush();
        Redraw(); // at full resolution again
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        if (_planeDrag == PlanePart.None) return;
        // Lost to something else: keep where the plane got to.
        _dragPointer = null;
        _planeDrag = PlanePart.None;
        _preview = null;
        _tilting = false;
        Flush();
        Redraw();
    }

    // Runs the command now if the last run was long enough ago, else once the interval is up
    // (with the latest edit).
    private void Request(PlaneEdit edit)
    {
        _pending = edit;
        double since = Stopwatch.GetElapsedTime(_lastPush).TotalMilliseconds;
        if (since >= _pushInterval)
        {
            Flush();
            return;
        }
        _throttle ??= new DispatcherTimer(TimeSpan.FromMilliseconds(MinPushInterval), DispatcherPriority.Input, (_, _) => Flush());
        _throttle.Interval = TimeSpan.FromMilliseconds(Math.Max(1, _pushInterval - since));
        _throttle.Start();
    }

    private void Flush()
    {
        _throttle?.Stop();
        if (_pending is not { } edit || PlaneCommand is not { } command) return;
        _pending = null;
        if (!command.CanExecute(edit)) return;
        long started = Stopwatch.GetTimestamp();
        command.Execute(edit);
        // The owner recomputes synchronously: wait twice as long as that took before the next run.
        double took = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        _pushInterval = Math.Clamp(2 * took, MinPushInterval, MaxPushInterval);
        _lastPush = Stopwatch.GetTimestamp();
    }

    private void UpdatePlaneHover(Point p)
    {
        var (part, _) = HitPlane(p);
        if (part != _hoverPart)
        {
            _hoverPart = part;
            InvalidateVisual();
        }
        Cursor = part switch
        {
            PlanePart.Handle => HandleCursor(),
            PlanePart.Edge => GrabCursor,
            _ => null,
        };
    }

    // Up–down or left–right arrows, whichever way the normal runs on screen.
    private Cursor HandleCursor()
    {
        if (Plane is not { } plane) return VerticalCursor;
        var axis = PlaneGizmo.ScreenAxis(_camera.Basis, plane.Normal, 1);
        return MathF.Abs(axis.X) > MathF.Abs(axis.Y) ? HorizontalCursor : VerticalCursor;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || !PlaneInteractive || Plane is not { } plane) return;
        if (e.Key == Key.Escape && _planeDrag != PlanePart.None && _dragPointer is { } pointer)
        {
            EndPlaneDrag(pointer, cancel: true);
            e.Handled = true;
            return;
        }
        if (_planeDrag != PlanePart.None) return;
        bool big = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        bool tilt = e.KeyModifiers.HasFlag(KeyModifiers.Alt);
        double step = big ? LargeStep : SmallStep, angle = big ? LargeAngle : SmallAngle;
        var (azimuth, elevation) = PlaneGizmo.Angles(plane.Normal);
        PlaneEdit? edit = (e.Key, tilt) switch
        {
            (Key.Up or Key.Right, false) => new PlaneEdit(Math.Min(1, plane.Position + step)),
            (Key.Down or Key.Left, false) => new PlaneEdit(Math.Max(0, plane.Position - step)),
            (Key.Home, false) => new PlaneEdit(0),
            (Key.End, false) => new PlaneEdit(1),
            (Key.Left, true) => new PlaneEdit(plane.Position, (azimuth - angle + 360) % 360, elevation),
            (Key.Right, true) => new PlaneEdit(plane.Position, (azimuth + angle) % 360, elevation),
            (Key.Up, true) => new PlaneEdit(plane.Position, azimuth, Math.Min(90, elevation + angle)),
            (Key.Down, true) => new PlaneEdit(plane.Position, azimuth, Math.Max(-90, elevation - angle)),
            _ => null,
        };
        if (edit is null) return;
        _keyboardFocus = true;
        _tilting = tilt;
        _pending = edit;
        Flush();
        e.Handled = true;
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        base.OnKeyUp(e);
        if (_tilting && _planeDrag == PlanePart.None && e.Key is Key.LeftAlt or Key.RightAlt)
        {
            _tilting = false;
            InvalidateVisual();
        }
    }

    protected override void OnGotFocus(FocusChangedEventArgs e)
    {
        base.OnGotFocus(e);
        _keyboardFocus = e.NavigationMethod is NavigationMethod.Tab or NavigationMethod.Directional;
        InvalidateVisual();
    }

    protected override void OnLostFocus(FocusChangedEventArgs e)
    {
        base.OnLostFocus(e);
        _keyboardFocus = false;
        _tilting = false;
        InvalidateVisual();
    }

    private Color ResourceColor(string key, Color fallback) =>
        this.TryFindResource(key, ActualThemeVariant, out var value) && value is ISolidColorBrush b ? b.Color : fallback;

    // The accent for lines and selection (the lighter one in dark mode), else the accent.
    private Color PlaneAccent() =>
        this.TryFindResource("AccentHighlightBrush", ActualThemeVariant, out var v) && v is ISolidColorBrush b ? b.Color
        : ResourceColor("AccentBrush", Color.Parse("#6F93FF"));

    private void RenderPlane(DrawingContext context)
    {
        if (DrawnPlane is not { } plane || PlaneQuad(plane) is not var (corners, centre)) return;
        var accent = PlaneAccent();
        bool active = _planeDrag != PlanePart.None || (_hoverPart != PlanePart.None && ShowsPlaneHandle);
        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            g.BeginFigure(Screen(corners[0]), true);
            for (int i = 1; i < corners.Length; i++) g.LineTo(Screen(corners[i]));
            g.EndFigure(true);
        }
        bool edge = _planeDrag == PlanePart.Edge || (_planeDrag == PlanePart.None && _hoverPart == PlanePart.Edge);
        context.DrawGeometry(FillsPlane ? new SolidColorBrush(accent, active ? 0.24 : 0.14) : null,
            new Pen(new SolidColorBrush(accent, ShowsPlaneHandle ? 0.95 : 0.8), edge ? 2.5 : 1.5, lineJoin: PenLineJoin.Round), geometry);
        if (!ShowsPlaneHandle) return;

        var at = Screen(centre);
        var ring = ResourceColor("HudTextBrush", Color.Parse("#ECECEE"));
        // The direction the handle moves, while it is hovered or dragged.
        if (_planeDrag == PlanePart.Handle || (_planeDrag == PlanePart.None && _hoverPart == PlanePart.Handle))
        {
            var axis = PlaneGizmo.ScreenAxis(_camera.Basis, plane.Normal, 1);
            if (axis.Length() > 0.05f)
            {
                var dir = Vector2.Normalize(axis);
                var tip = new Point(dir.X * 22, dir.Y * 22);
                var pen = new Pen(new SolidColorBrush(accent), 1.5, lineCap: PenLineCap.Round);
                context.DrawLine(pen, at - tip, at + tip);
            }
        }
        double r = _planeDrag == PlanePart.Handle || _hoverPart == PlanePart.Handle ? HandleRadius + 1 : HandleRadius;
        context.DrawEllipse(new SolidColorBrush(accent), new Pen(new SolidColorBrush(ring), 1.5), at, r, r);

        // The value beside the handle, digits of fixed width so it doesn't jitter.
        string label = PlaneLabel(plane);
        var text = TabularText.Create(label, this, Tessa.Design.Theme.TextSize.Of(11.5), new SolidColorBrush(ring));
        var box = new Rect(at.X + r + 8, at.Y - text.Height / 2 - 3, text.Width + 14, text.Height + 6);
        if (box.Right > Bounds.Width - 4) box = box.WithX(at.X - r - 8 - box.Width);
        context.DrawRectangle(new SolidColorBrush(ResourceColor("HudBrush", Color.Parse("#E01C1D20"))),
            new Pen(new SolidColorBrush(ResourceColor("HudBorderBrush", Color.Parse("#393B41"))), 1), box, 6, 6);
        context.DrawText(text, new Point(box.X + 7, box.Y + 3));
    }

    // x = 0.500 for a plane normal to an axis, n · p = 0.500 for an oblique one; the angles
    // of the normal while tilting.
    internal static string PlaneLabel(ScenePlane plane, bool tilting = false)
    {
        var (azimuth, elevation) = PlaneGizmo.Angles(plane.Normal);
        if (tilting) return L.F("az {0:0}° · el {1:0}°", azimuth, elevation);
        var n = plane.Normal;
        string axis = MathF.Abs(n.X) > 0.9999f ? "x" : MathF.Abs(n.Y) > 0.9999f ? "y" : MathF.Abs(n.Z) > 0.9999f ? "z" : "";
        float offset = axis.Length > 0 && n.X + n.Y + n.Z < 0 ? -plane.Offset : plane.Offset;
        return axis.Length > 0
            ? string.Create(CultureInfo.InvariantCulture, $"{axis} = {offset:0.000}")
            : string.Create(CultureInfo.InvariantCulture, $"n · p = {plane.Offset:0.000}");
    }

    private string PlaneLabel(ScenePlane plane) => PlaneLabel(plane, _tilting);

    private void RenderFocusRing(DrawingContext context)
    {
        if (!IsFocused || !_keyboardFocus) return;
        var focus = ResourceColor("FocusBrush", Color.Parse("#6096FE"));
        context.DrawRectangle(null, new Pen(new SolidColorBrush(focus), 2), new Rect(Bounds.Size).Deflate(1), 6, 6);
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new SceneViewAutomationPeer(this);

    internal void SetPlanePosition(double value)
    {
        _pending = new PlaneEdit(Math.Clamp(value, 0, 1));
        Flush();
    }

    // A screen reader sees the view as a slider for the plane's position (0–1).
    private sealed class SceneViewAutomationPeer(SceneView owner) : ControlAutomationPeer(owner), IRangeValueProvider
    {
        public bool IsReadOnly => !owner.PlaneInteractive;
        public double Minimum => 0;
        public double Maximum => 1;
        public double Value => owner.Plane?.Position ?? 0;
        public double LargeChange => LargeStep;
        public double SmallChange => SmallStep;
        public void SetValue(double value) => owner.SetPlanePosition(value);

        protected override AutomationControlType GetAutomationControlTypeCore() =>
            owner.PlaneInteractive ? AutomationControlType.Slider : AutomationControlType.Image;

        protected override string? GetHelpTextCore() => owner.PlaneInteractive
            ? L.T("Arrow keys move the section plane, Alt with arrows tilts it, Shift takes bigger steps")
            : base.GetHelpTextCore();

        internal void PlaneChanged(double oldValue, double newValue) =>
            RaisePropertyChangedEvent(Avalonia.Automation.RangeValuePatternIdentifiers.ValueProperty, oldValue, newValue);
    }

    private void OnPlaneChanged(AvaloniaPropertyChangedEventArgs change)
    {
        if (ControlAutomationPeer.FromElement(this) is SceneViewAutomationPeer peer)
            peer.PlaneChanged((change.OldValue as ScenePlane?)?.Position ?? 0, (change.NewValue as ScenePlane?)?.Position ?? 0);
    }
}
