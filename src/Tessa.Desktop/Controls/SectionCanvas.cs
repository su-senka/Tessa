using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Tessa.Desktop.ViewModels;

namespace Tessa.Desktop.Controls;

// Draws a section of the nested tessellation: the sub-cell polygons (plane coordinates, V up)
// scaled to fit, the cube's outline, and the selected grain outlined in the accent colour.
// Hovering reports the polygon under the pointer; clicking selects its grain (clicking
// outside clears the selection).
public sealed class SectionCanvas : Control
{
    public static readonly StyledProperty<IReadOnlyList<SectionShape>> ShapesProperty =
        AvaloniaProperty.Register<SectionCanvas, IReadOnlyList<SectionShape>>(nameof(Shapes), []);

    public static readonly StyledProperty<Point[]> OutlineProperty =
        AvaloniaProperty.Register<SectionCanvas, Point[]>(nameof(Outline), []);

    public static readonly StyledProperty<int?> SelectedCidProperty =
        AvaloniaProperty.Register<SectionCanvas, int?>(nameof(SelectedCid), defaultBindingMode: Avalonia.Data.BindingMode.TwoWay);

    public static readonly StyledProperty<SectionShape?> HoveredProperty =
        AvaloniaProperty.Register<SectionCanvas, SectionShape?>(nameof(Hovered), defaultBindingMode: Avalonia.Data.BindingMode.TwoWay);

    static SectionCanvas()
    {
        AffectsRender<SectionCanvas>(ShapesProperty, OutlineProperty, SelectedCidProperty);
    }

    public SectionCanvas()
    {
        ClipToBounds = true;
        Tessa.Design.Theme.TextSize.OnLookChanged(this, InvalidateVisual);
    }

    public IReadOnlyList<SectionShape> Shapes { get => GetValue(ShapesProperty); set => SetValue(ShapesProperty, value); }
    public Point[] Outline { get => GetValue(OutlineProperty); set => SetValue(OutlineProperty, value); }
    public int? SelectedCid { get => GetValue(SelectedCidProperty); set => SetValue(SelectedCidProperty, value); }
    public SectionShape? Hovered { get => GetValue(HoveredProperty); set => SetValue(HoveredProperty, value); }

    // Plane → screen: uniform scale, centred, V up.
    private (double Scale, double Cx, double Cy, double Mu, double Mv) Transform()
    {
        var outline = Outline;
        if (outline.Length == 0) return (1, 0, 0, 0, 0);
        double minU = outline.Min(p => p.X), maxU = outline.Max(p => p.X);
        double minV = outline.Min(p => p.Y), maxV = outline.Max(p => p.Y);
        double w = Math.Max(maxU - minU, 1e-9), h = Math.Max(maxV - minV, 1e-9);
        double scale = 0.94 * Math.Min(Bounds.Width / w, Bounds.Height / h);
        return (scale, Bounds.Width / 2, Bounds.Height / 2, (minU + maxU) / 2, (minV + maxV) / 2);
    }

    private Point ToScreen(Point p, (double Scale, double Cx, double Cy, double Mu, double Mv) t) =>
        new(t.Cx + (p.X - t.Mu) * t.Scale, t.Cy - (p.Y - t.Mv) * t.Scale);

    private Point ToPlane(Point s, (double Scale, double Cx, double Cy, double Mu, double Mv) t) =>
        new(t.Mu + (s.X - t.Cx) / t.Scale, t.Mv - (s.Y - t.Cy) / t.Scale);

    private Color ThemeColor(string key, Color fallback) =>
        this.TryFindResource(key, ActualThemeVariant, out var value) && value is ISolidColorBrush b ? b.Color : fallback;

    public override void Render(DrawingContext context)
    {
        var t = Transform();
        bool dark = ActualThemeVariant == Avalonia.Styling.ThemeVariant.Dark;
        var edge = new Pen(new SolidColorBrush(dark ? Color.FromArgb(70, 0, 0, 0) : Color.FromArgb(60, 0, 0, 0)), 0.6);
        // Faded grains blend towards the viewport behind them.
        var background = ThemeColor("ViewportBrush", ThemeColor("ContentBrush", Colors.White));

        foreach (var shape in Shapes)
        {
            var fill = shape.Fill;
            if (shape.Dimmed)
                fill = Color.FromRgb(Blend(fill.R, background.R), Blend(fill.G, background.G), Blend(fill.B, background.B));
            context.DrawGeometry(new SolidColorBrush(fill), edge, Polygon(shape.Points, t));
        }

        if (Outline.Length > 2)
            context.DrawGeometry(null, new Pen(new SolidColorBrush(ThemeColor("TextSecondaryBrush", Colors.Gray)), 1), Polygon(Outline, t));

        if (SelectedCid is { } cid)
        {
            var halo = new Pen(new SolidColorBrush(ThemeColor("SelectionHaloBrush", Colors.White)), 4.6);
            var line = new Pen(new SolidColorBrush(ThemeColor("SelectionBrush", Colors.Black)), 2.2);
            foreach (var shape in Shapes.Where(s => s.Cid == cid))
            {
                var polygon = Polygon(shape.Points, t);
                context.DrawGeometry(null, halo, polygon);
                context.DrawGeometry(null, line, polygon);
            }
        }
    }

    private static byte Blend(byte a, byte background) => (byte)(0.25 * a + 0.75 * background);

    private StreamGeometry Polygon(Point[] points, (double Scale, double Cx, double Cy, double Mu, double Mv) t)
    {
        var geometry = new StreamGeometry();
        using var g = geometry.Open();
        g.BeginFigure(ToScreen(points[0], t), true);
        for (int i = 1; i < points.Length; i++) g.LineTo(ToScreen(points[i], t));
        g.EndFigure(true);
        return geometry;
    }

    private SectionShape? HitTest(Point screen)
    {
        var p = ToPlane(screen, Transform());
        return Shapes.FirstOrDefault(s => Contains(s.Points, p));
    }

    // Point in a convex counter-clockwise polygon.
    private static bool Contains(Point[] polygon, Point p)
    {
        for (int i = 0; i < polygon.Length; i++)
        {
            var a = polygon[i];
            var b = polygon[(i + 1) % polygon.Length];
            if ((b.X - a.X) * (p.Y - a.Y) - (b.Y - a.Y) * (p.X - a.X) < 0) return false;
        }
        return true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        Hovered = HitTest(e.GetPosition(this));
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        Hovered = null;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        SelectedCid = HitTest(e.GetPosition(this))?.Cid;
    }
}
