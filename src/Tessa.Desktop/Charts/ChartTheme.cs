using ScottPlot;

namespace Tessa.Desktop.Charts;

// Chart colours by role (dataviz reference palette; both appearances validated with the
// palette validator: categorical slots 1–2 pass CVD and contrast checks on these surfaces).
// Densities and other scalars use the app's scalar colour map (viridis, or cividis: a
// setting), the same as the sections, in both appearances.
public sealed record ChartTheme(
    Color Surface, Color TextPrimary, Color TextSecondary, Color Grid, Color Axis,
    Color Series1, Color Series2, Color Reference, Color[] Categorical)
{
    public static ChartTheme Light { get; } = new(
        Surface: Color.FromHex("#FFFFFF"),
        TextPrimary: Color.FromHex("#1C1C1C"),
        TextSecondary: Color.FromHex("#5E5E5E"),
        Grid: Color.FromHex("#EEEEEE"),
        Axis: Color.FromHex("#C8C8C8"),
        Series1: Color.FromHex("#2a78d6"),
        Series2: Color.FromHex("#eb6834"),
        Reference: Color.FromHex("#8A8A8A"),
        // Six categorical slots in fixed order (validated: CVD and normal-vision separation
        // pass; slots 3–5 are below 3:1 on white, so charts using them carry a legend and a
        // table of the same numbers).
        Categorical: new[] { "#2a78d6", "#eb6834", "#00b894", "#f2a600", "#ee7fac", "#008a17" }
            .Select(Color.FromHex).ToArray());

    public static ChartTheme Dark { get; } = new(
        Surface: Color.FromHex("#1C1C1C"),
        TextPrimary: Color.FromHex("#F8F8F8"),
        TextSecondary: Color.FromHex("#A8A8A8"),
        Grid: Color.FromHex("#2F2F2F"),
        Axis: Color.FromHex("#464646"),
        Series1: Color.FromHex("#3987e5"),
        Series2: Color.FromHex("#d95926"),
        Reference: Color.FromHex("#8A8A8A"),
        Categorical: new[] { "#3987e5", "#d95926", "#00a888", "#d28e05", "#e24d8b", "#0aac23" }
            .Select(Color.FromHex).ToArray());

    // Recessive chrome: thin axes, light solid grid, secondary-ink labels.
    public void Apply(Plot plot)
    {
        plot.FigureBackground.Color = Surface;
        plot.DataBackground.Color = Surface;
        plot.Axes.Color(TextSecondary);
        plot.Axes.FrameColor(Axis);
        plot.Grid.MajorLineColor = Grid;
        plot.Grid.MajorLineWidth = 1;
        foreach (var axis in new IAxis[] { plot.Axes.Bottom, plot.Axes.Left })
        {
            axis.Label.FontSize = (float)Tessa.Design.Theme.TextSize.Of(12);
            axis.Label.Bold = false;
            axis.Label.ForeColor = TextSecondary;
            axis.TickLabelStyle.FontSize = (float)Tessa.Design.Theme.TextSize.Of(11);
            axis.TickLabelStyle.ForeColor = TextSecondary;
        }
        plot.Axes.Top.IsVisible = false;
        plot.Axes.Right.IsVisible = false;
        plot.Legend.BackgroundColor = Surface;
        plot.Legend.FontColor = TextPrimary;
        plot.Legend.FontSize = (float)Tessa.Design.Theme.TextSize.Of(12);
        plot.Legend.OutlineColor = Axis;
    }

    // The scalar colour map in use (Rendering.Colormaps), from its stops.
    public static IColormap SequentialColormap => Colormap(Rendering.Colormaps.ScalarStops);

    public static IColormap Colormap(IReadOnlyList<Rendering.ColorStop> stops) =>
        new ScottPlot.Colormaps.CustomInterpolated(stops.Select(s => new Color(s.Color.R, s.Color.G, s.Color.B)).ToArray());
}
