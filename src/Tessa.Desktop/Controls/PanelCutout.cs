using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Tessa.Desktop.Controls;

// Fills its bounds with Fill except a rounded rectangle inset by HoleMargin, so a panel placed
// over the hole shows the window's own material (the blurred desktop on macOS and Windows)
// while everything around it stays the opaque content colour.
public sealed class PanelCutout : Control
{
    public static readonly StyledProperty<IBrush?> FillProperty =
        AvaloniaProperty.Register<PanelCutout, IBrush?>(nameof(Fill));
    public static readonly StyledProperty<Thickness> HoleMarginProperty =
        AvaloniaProperty.Register<PanelCutout, Thickness>(nameof(HoleMargin));
    public static readonly StyledProperty<double> HoleRadiusProperty =
        AvaloniaProperty.Register<PanelCutout, double>(nameof(HoleRadius));

    static PanelCutout() => AffectsRender<PanelCutout>(FillProperty, HoleMarginProperty, HoleRadiusProperty);

    public IBrush? Fill { get => GetValue(FillProperty); set => SetValue(FillProperty, value); }
    public Thickness HoleMargin { get => GetValue(HoleMarginProperty); set => SetValue(HoleMarginProperty, value); }
    public double HoleRadius { get => GetValue(HoleRadiusProperty); set => SetValue(HoleRadiusProperty, value); }

    public override void Render(DrawingContext context)
    {
        if (Fill is not { } fill) return;
        var outer = new Rect(Bounds.Size);
        var hole = outer.Deflate(HoleMargin);
        if (hole.Width <= 0 || hole.Height <= 0)
        {
            context.FillRectangle(fill, outer);
            return;
        }
        var geometry = new GeometryGroup { FillRule = FillRule.EvenOdd };
        geometry.Children.Add(new RectangleGeometry(outer));
        geometry.Children.Add(new RectangleGeometry(hole, HoleRadius, HoleRadius));
        context.DrawGeometry(fill, null, geometry);
    }
}
