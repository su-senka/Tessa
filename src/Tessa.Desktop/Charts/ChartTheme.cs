using ScottPlot;

namespace Tessa.Desktop.Charts;

// Chart colours by role (dataviz reference palette; both appearances validated with the
// palette validator: categorical slots 1–2 pass CVD and contrast checks on these surfaces).
public sealed record ChartTheme(
    Color Surface, Color TextPrimary, Color TextSecondary, Color Grid, Color Axis,
    Color Series1, Color Series2, Color Reference, Color[] Sequential, Color[] Categorical)
{
    public static ChartTheme Light { get; } = new(
        Surface: Color.FromHex("#FFFFFF"),
        TextPrimary: Color.FromHex("#1D1D1F"),
        TextSecondary: Color.FromHex("#646469"),
        Grid: Color.FromHex("#EDEDF0"),
        Axis: Color.FromHex("#C7C7CC"),
        Series1: Color.FromHex("#2a78d6"),
        Series2: Color.FromHex("#eb6834"),
        Reference: Color.FromHex("#8E8E93"),
        // Sequential blue 100 → 700: near-zero recedes toward the light surface.
        Sequential: new[] { "#FFFFFF", "#cde2fb", "#9ec5f4", "#6da7ec", "#3987e5", "#256abf", "#184f95", "#0d366b" }
            .Select(Color.FromHex).ToArray(),
        // Six categorical slots in fixed order (validated: CVD and normal-vision separation
        // pass; slots 3–5 are below 3:1 on white, so charts using them carry a legend and a
        // table of the same numbers).
        Categorical: new[] { "#2a78d6", "#eb6834", "#00b894", "#f2a600", "#ee7fac", "#008a17" }
            .Select(Color.FromHex).ToArray());

    public static ChartTheme Dark { get; } = new(
        Surface: Color.FromHex("#2A2A2D"),
        TextPrimary: Color.FromHex("#F5F5F7"),
        TextSecondary: Color.FromHex("#A8A8AD"),
        Grid: Color.FromHex("#38383B"),
        Axis: Color.FromHex("#55555A"),
        Series1: Color.FromHex("#3987e5"),
        Series2: Color.FromHex("#d95926"),
        Reference: Color.FromHex("#8E8E93"),
        // Same blue hue stepped for the dark surface: near-zero recedes toward the surface.
        Sequential: new[] { "#2A2A2D", "#104281", "#184f95", "#1c5cab", "#2a78d6", "#5598e7", "#86b6ef", "#cde2fb" }
            .Select(Color.FromHex).ToArray(),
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
            axis.Label.FontSize = 12;
            axis.Label.Bold = false;
            axis.Label.ForeColor = TextSecondary;
            axis.TickLabelStyle.FontSize = 11;
            axis.TickLabelStyle.ForeColor = TextSecondary;
        }
        plot.Axes.Top.IsVisible = false;
        plot.Axes.Right.IsVisible = false;
        plot.Legend.BackgroundColor = Surface;
        plot.Legend.FontColor = TextPrimary;
        plot.Legend.OutlineColor = Axis;
    }

    public IColormap SequentialColormap => new ScottPlot.Colormaps.CustomInterpolated(Sequential);
}
