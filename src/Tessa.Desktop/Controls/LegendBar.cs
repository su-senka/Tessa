using Tessa.Design.Controls;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Tessa.Desktop.Rendering;
using Tessa.Desktop.ViewModels;

namespace Tessa.Desktop.Controls;

// A colour map's bar with its ticks underneath, drawn from the same stops the picture is
// coloured with (Colormaps). Tick labels use tabular figures; the first and last are kept
// inside the bar's ends.
public sealed class LegendBar : Control
{
    public static readonly StyledProperty<IReadOnlyList<ColorStop>> StopsProperty =
        AvaloniaProperty.Register<LegendBar, IReadOnlyList<ColorStop>>(nameof(Stops), []);

    public static readonly StyledProperty<IReadOnlyList<LegendTick>> TicksProperty =
        AvaloniaProperty.Register<LegendBar, IReadOnlyList<LegendTick>>(nameof(Ticks), []);

    private const double BarHeight = 8, Gap = 4;
    private static double LabelSize => Tessa.Design.Theme.TextSize.Of(11);

    static LegendBar()
    {
        AffectsRender<LegendBar>(StopsProperty, TicksProperty);
        AffectsMeasure<LegendBar>(TicksProperty);
    }

    public LegendBar()
    {
        Tessa.Design.Theme.TextSize.OnLookChanged(this, () => { InvalidateMeasure(); InvalidateVisual(); });
    }

    public IReadOnlyList<ColorStop> Stops { get => GetValue(StopsProperty); set => SetValue(StopsProperty, value); }
    public IReadOnlyList<LegendTick> Ticks { get => GetValue(TicksProperty); set => SetValue(TicksProperty, value); }

    protected override Size MeasureOverride(Size availableSize)
    {
        double width = double.IsInfinity(availableSize.Width) ? 200 : availableSize.Width;
        return new Size(width, BarHeight + (Ticks.Count > 0 ? Gap + LabelSize * 1.3 : 0));
    }

    public override void Render(DrawingContext context)
    {
        if (Stops.Count == 0 || Bounds.Width <= 0) return;
        var bar = new Rect(0, 0, Bounds.Width, BarHeight);
        context.DrawRectangle(Colormaps.Brush(Stops), null, bar, BarHeight / 2, BarHeight / 2);

        var ink = this.TryFindResource("TextSecondaryBrush", ActualThemeVariant, out var value) && value is IBrush b
            ? b : Brushes.Gray;
        foreach (var tick in Ticks)
        {
            var text = TabularText.Create(tick.Label, this, LabelSize, ink);
            double x = Math.Clamp(tick.Offset * Bounds.Width - text.Width / 2, 0, Math.Max(0, Bounds.Width - text.Width));
            context.DrawText(text, new Point(x, BarHeight + Gap));
        }
    }
}
