using System.Numerics;
using System.Runtime.InteropServices;
using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Tessa.Desktop.Rendering;

namespace Tessa.Desktop.Controls;

// A 3D view of triangles rendered on the CPU (SoftwareRenderer). Drag to orbit, Shift-drag
// or right-drag to pan, scroll to zoom towards the pointer, double-click to reset the view;
// hovering sets HoveredItem and HoveredTag, clicking runs PickCommand with the item under the
// pointer (-1 for none). Markers are drawn as small rings over the image (for features too
// small to see, such as sliver elements). The view fits the sphere
// around FitMin–FitMax; it refits when they change, keeping the angle. A small axis triad
// and the unit cube's outline give the orientation. The section plane can be drawn and moved
// in the view (SceneView.Plane.cs).
// The bitmap is released when the view leaves the visual tree (controls are not disposed).
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1001", Justification = "Released in OnDetachedFromVisualTree.")]
public sealed partial class SceneView : Control
{
    public static readonly StyledProperty<IReadOnlyList<SceneTriangle>> TrianglesProperty =
        AvaloniaProperty.Register<SceneView, IReadOnlyList<SceneTriangle>>(nameof(Triangles), []);

    public static readonly StyledProperty<bool[]?> HighlightedProperty =
        AvaloniaProperty.Register<SceneView, bool[]?>(nameof(Highlighted));

    public static readonly StyledProperty<Vector3> FitMinProperty =
        AvaloniaProperty.Register<SceneView, Vector3>(nameof(FitMin), Vector3.Zero);

    public static readonly StyledProperty<Vector3> FitMaxProperty =
        AvaloniaProperty.Register<SceneView, Vector3>(nameof(FitMax), Vector3.One);

    public static readonly StyledProperty<bool> ShowCubeProperty =
        AvaloniaProperty.Register<SceneView, bool>(nameof(ShowCube), true);

    // The box drawn when ShowCube is on (the unit cube unless set: a tessellation file's domain).
    public static readonly StyledProperty<Vector3> BoxMinProperty =
        AvaloniaProperty.Register<SceneView, Vector3>(nameof(BoxMin), Vector3.Zero);

    public static readonly StyledProperty<Vector3> BoxMaxProperty =
        AvaloniaProperty.Register<SceneView, Vector3>(nameof(BoxMax), Vector3.One);

    public static readonly StyledProperty<int> HoveredItemProperty =
        AvaloniaProperty.Register<SceneView, int>(nameof(HoveredItem), -1, defaultBindingMode: Avalonia.Data.BindingMode.TwoWay);

    public static readonly StyledProperty<int> HoveredTagProperty =
        AvaloniaProperty.Register<SceneView, int>(nameof(HoveredTag), -1, defaultBindingMode: Avalonia.Data.BindingMode.TwoWay);

    public static readonly StyledProperty<IReadOnlyList<SceneMarker>> MarkersProperty =
        AvaloniaProperty.Register<SceneView, IReadOnlyList<SceneMarker>>(nameof(Markers), []);

    // The axis triad in the bottom left corner (off in a thumbnail).
    public static readonly StyledProperty<bool> ShowsAxesProperty =
        AvaloniaProperty.Register<SceneView, bool>(nameof(ShowsAxes), true);

    public static readonly StyledProperty<ICommand?> PickCommandProperty =
        AvaloniaProperty.Register<SceneView, ICommand?>(nameof(PickCommand));

    private readonly SoftwareRenderer _renderer = new();
    private WriteableBitmap? _bitmap;
    private bool _dirty = true;
    private OrbitCamera _camera = OrbitCamera.Default;
    private Point? _pressedAt;
    private Point _last;
    private bool _dragging;
    private bool _panning;
    private double _renderScale = 1;

    static SceneView()
    {
        AffectsRender<SceneView>(TrianglesProperty, HighlightedProperty, FitMinProperty, FitMaxProperty, ShowCubeProperty, BoxMinProperty, BoxMaxProperty, MarkersProperty,
            PlaneProperty, ShowsPlaneHandleProperty, FillsPlaneProperty, ShowsAxesProperty);
    }

    // Tests: render at this many pixels per device-independent pixel when not dragging
    // (headless rendering is always at 1×, a Retina display at 2×).
    public static double? RenderScalingOverride { get; set; }

    // Pixel scale for saving an image (ImageExport): renders anew at this scale.
    public double? ExportScale { get; set; }

    public SceneView()
    {
        ClipToBounds = true;
        Focusable = true;
        Tessa.Design.Theme.TextSize.OnLookChanged(this, InvalidateVisual);
        DoubleTapped += (_, _) =>
        {
            if (_hoverPart != PlanePart.None) return; // a double click on the plane is not for the camera
            _camera = OrbitCamera.Default;
            Redraw();
        };
    }

    public IReadOnlyList<SceneTriangle> Triangles { get => GetValue(TrianglesProperty); set => SetValue(TrianglesProperty, value); }
    public bool[]? Highlighted { get => GetValue(HighlightedProperty); set => SetValue(HighlightedProperty, value); }
    public Vector3 FitMin { get => GetValue(FitMinProperty); set => SetValue(FitMinProperty, value); }
    public Vector3 FitMax { get => GetValue(FitMaxProperty); set => SetValue(FitMaxProperty, value); }
    public bool ShowCube { get => GetValue(ShowCubeProperty); set => SetValue(ShowCubeProperty, value); }
    public Vector3 BoxMin { get => GetValue(BoxMinProperty); set => SetValue(BoxMinProperty, value); }
    public Vector3 BoxMax { get => GetValue(BoxMaxProperty); set => SetValue(BoxMaxProperty, value); }
    public int HoveredItem { get => GetValue(HoveredItemProperty); set => SetValue(HoveredItemProperty, value); }
    public ICommand? PickCommand { get => GetValue(PickCommandProperty); set => SetValue(PickCommandProperty, value); }
    public int HoveredTag { get => GetValue(HoveredTagProperty); set => SetValue(HoveredTagProperty, value); }
    public IReadOnlyList<SceneMarker> Markers { get => GetValue(MarkersProperty); set => SetValue(MarkersProperty, value); }
    public bool ShowsAxes { get => GetValue(ShowsAxesProperty); set => SetValue(ShowsAxesProperty, value); }

    // The camera (for tests and for keeping the view between scenes).
    public OrbitCamera Camera
    {
        get => _camera;
        set { _camera = value; Redraw(); }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _bitmap?.Dispose();
        _bitmap = null;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == TrianglesProperty || change.Property == HighlightedProperty ||
            change.Property == FitMinProperty || change.Property == FitMaxProperty)
            _dirty = true;
        else if (change.Property == PlaneProperty)
            OnPlaneChanged(change);
    }

    private void Redraw()
    {
        _dirty = true;
        InvalidateVisual();
    }

    private (Vector3 Centre, float Radius) Fit() =>
        ((FitMin + FitMax) / 2, MathF.Max(Vector3.Distance(FitMin, FitMax) / 2, 1e-3f));

    public override void Render(DrawingContext context)
    {
        double scaling = ExportScale ?? (_dragging || _planeDrag != PlanePart.None ? 1 : RenderScalingOverride ?? TopLevel.GetTopLevel(this)?.RenderScaling ?? 1);
        int w = (int)Math.Ceiling(Bounds.Width * scaling), h = (int)Math.Ceiling(Bounds.Height * scaling);
        if (w <= 0 || h <= 0) return;
        if (_bitmap is null || _bitmap.PixelSize.Width != w || _bitmap.PixelSize.Height != h || scaling != _renderScale)
        {
            _bitmap?.Dispose();
            _bitmap = new WriteableBitmap(new PixelSize(w, h), new Avalonia.Vector(96 * scaling, 96 * scaling), PixelFormat.Bgra8888, AlphaFormat.Premul);
            _renderScale = scaling;
            _dirty = true;
        }
        var (centre, radius) = Fit();
        if (_dirty)
        {
            var accent = this.TryFindResource("SelectionBrush", ActualThemeVariant, out var value) && value is ISolidColorBrush b
                ? b.Color : Colors.Black;
            _renderer.Render(Triangles, _camera, centre, radius, w, h, (float)scaling, Highlighted, accent.ToUInt32());
            using var buffer = _bitmap.Lock();
            for (int y = 0; y < h; y++)
                Marshal.Copy(_renderer.Pixels, y * w, buffer.Address + y * buffer.RowBytes, w);
            _dirty = false;
        }
        // The source rectangle is in pixels (not the bitmap's DPI-scaled Size): at 2× the latter
        // drew only the top-left quarter, magnified, under a correctly sized cube outline.
        context.DrawImage(_bitmap, new Rect(0, 0, w, h), new Rect(Bounds.Size));

        var (d, r, u) = _camera.Basis;

        var secondary = this.TryFindResource("TextSecondaryBrush", ActualThemeVariant, out var s) && s is ISolidColorBrush sb
            ? sb.Color : Colors.Gray;
        if (ShowCube)
        {
            var pen = new Pen(new SolidColorBrush(secondary, 0.45), 1);
            var (lo, hi) = (BoxMin, BoxMax);
            Vector3 Corner(int i) => new((i & 1) == 0 ? lo.X : hi.X, (i >> 1 & 1) == 0 ? lo.Y : hi.Y, (i >> 2 & 1) == 0 ? lo.Z : hi.Z);
            for (int i = 0; i < 8; i++)
                for (int axis = 0; axis < 3; axis++)
                {
                    if ((i >> axis & 1) != 0) continue;
                    context.DrawLine(pen, Screen(Corner(i)), Screen(Corner(i | 1 << axis)));
                }
        }

        // Not in a saved image (the plane with its handle is a control, not part of the
        // picture), except in a thumbnail, where it shows where the section is.
        if (ExportScale is null || !ShowsPlaneHandle) RenderPlane(context);

        foreach (var marker in Markers)
        {
            var c = Color.FromUInt32(marker.Color);
            var at = Screen(marker.Position);
            context.DrawEllipse(null, new Pen(new SolidColorBrush(c), 1.2), at, 4.5, 4.5);
        }

        if (ShowsAxes) RenderAxes(context, d, r, u);
        if (ExportScale is null) RenderFocusRing(context);
    }

    // Axis triad, bottom left.
    private void RenderAxes(DrawingContext context, Vector3 d, Vector3 r, Vector3 u)
    {
        var origin = new Point(34, Bounds.Height - 34);
        (Vector3 Axis, string Label, Color Color)[] axes =
        [
            (Vector3.UnitX, "x", Color.Parse("#E5484D")),
            (Vector3.UnitY, "y", Color.Parse("#30A46C")),
            (Vector3.UnitZ, "z", Color.Parse("#3E63DD")),
        ];
        foreach (var (axis, label, color) in axes.OrderBy(a => Vector3.Dot(a.Axis, d)))
        {
            var tip = origin + new Point(Vector3.Dot(axis, r) * 22, -Vector3.Dot(axis, u) * 22);
            context.DrawLine(new Pen(new SolidColorBrush(color), 2, lineCap: PenLineCap.Round), origin, tip);
            var text = new FormattedText(label, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                Typeface.Default, Tessa.Design.Theme.TextSize.Of(11), new SolidColorBrush(color));
            var away = tip - origin;
            double len = Math.Max(1e-6, Math.Sqrt(away.X * away.X + away.Y * away.Y));
            context.DrawText(text, tip + new Point(away.X / len * 7 - 3, away.Y / len * 7 - 7));
        }
    }

    private int ItemAt(Point p) =>
        _renderer.ItemAt((int)(p.X * _renderScale), (int)(p.Y * _renderScale));

    private int TagAt(Point p) =>
        _renderer.TagAt((int)(p.X * _renderScale), (int)(p.Y * _renderScale));

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus(NavigationMethod.Pointer);
        if (BeginPlaneDrag(e)) return;
        var properties = e.GetCurrentPoint(this).Properties;
        if (!properties.IsLeftButtonPressed && !properties.IsRightButtonPressed) return;
        _panning = properties.IsRightButtonPressed || e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        _pressedAt = _last = e.GetPosition(this);
        _dragging = false;
        e.Pointer.Capture(this);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var p = e.GetPosition(this);
        if (_planeDrag != PlanePart.None)
        {
            DragPlane(p);
            return;
        }
        if (_pressedAt is { } start)
        {
            if (!_dragging && Math.Abs(p.X - start.X) + Math.Abs(p.Y - start.Y) > 3) _dragging = true;
            if (_dragging)
            {
                if (_panning)
                {
                    float scale = _camera.Scale(Bounds.Width, Bounds.Height, Fit().Radius);
                    _camera = _camera with
                    {
                        PanX = _camera.PanX + (p.X - _last.X) / scale,
                        PanY = _camera.PanY - (p.Y - _last.Y) / scale,
                    };
                }
                else
                    _camera = _camera with
                    {
                        Azimuth = _camera.Azimuth - (p.X - _last.X) * 0.4,
                        Elevation = Math.Clamp(_camera.Elevation + (p.Y - _last.Y) * 0.4, -89, 89),
                    };
                _last = p;
                Redraw();
            }
            return;
        }
        UpdatePlaneHover(p);
        HoveredItem = ItemAt(p);
        HoveredTag = TagAt(p);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_planeDrag != PlanePart.None)
        {
            EndPlaneDrag(e.Pointer);
            return;
        }
        if (_pressedAt is null) return;
        bool dragged = _dragging;
        _pressedAt = null;
        _dragging = false;
        e.Pointer.Capture(null);
        if (dragged)
            Redraw(); // at full resolution again
        else if (!_panning && PickCommand is { } command && command.CanExecute(ItemAt(e.GetPosition(this))))
            command.Execute(ItemAt(e.GetPosition(this)));
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        if (_pressedAt is null && _planeDrag == PlanePart.None)
        {
            HoveredItem = -1;
            HoveredTag = -1;
            if (_hoverPart != PlanePart.None)
            {
                _hoverPart = PlanePart.None;
                InvalidateVisual();
            }
        }
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        // Zoom towards the pointer: the point under it stays there.
        var p = e.GetPosition(this);
        var radius = Fit().Radius;
        float before = _camera.Scale(Bounds.Width, Bounds.Height, radius);
        var zoomed = _camera with { Zoom = Math.Clamp(_camera.Zoom * Math.Pow(1.1, e.Delta.Y), 0.2, 1000) };
        float after = zoomed.Scale(Bounds.Width, Bounds.Height, radius);
        double dx = p.X - Bounds.Width / 2, dy = Bounds.Height / 2 - p.Y;
        _camera = zoomed with
        {
            PanX = dx / after - (dx / before - _camera.PanX),
            PanY = dy / after - (dy / before - _camera.PanY),
        };
        Redraw();
        e.Handled = true;
    }
}
