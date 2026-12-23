using ScottPlot;
using Tessa.Analysis;
using Tessa.Design.Localization;

namespace Tessa.Desktop.Charts;

// The charts of a run. Each method draws into a plot and returns a hover function that
// describes the data under the pointer (null when nothing is there).
public static class RunCharts
{
    public static Func<Coordinates, string?> PropensityHistogram(Plot plot, RunData run, ChartTheme theme) =>
        HistogramChart(plot, run.Cells.Select(c => c.TwinningPropensity).ToList(), 0, 0.5, 25,
            L.T("Twinning propensity (Schmid factor)"), theme);

    public static Func<Coordinates, string?> VolumeFractionHistogram(Plot plot, RunData run, ChartTheme theme) =>
        HistogramChart(plot, run.Cells.Select(c => c.VolumeFraction).ToList(), 0, 1, 25,
            L.T("Twin volume fraction"), theme);

    // Inner grains: twinning propensity against the Hall–Petch threshold. Grains above
    // the diagonal can twin; the solver gives them lamellae.
    public static ChartContent PropensityVsThreshold(Plot plot, RunData run, ChartTheme theme)
    {
        theme.Apply(plot);
        var inner = run.Cells.Where(c => c.IsInner && !double.IsNaN(c.TwinningThreshold)).ToList();
        if (inner.Count == 0) return Empty(plot, L.T("No inner grains"), theme);

        double lo = Math.Min(inner.Min(c => c.TwinningThreshold), inner.Min(c => c.TwinningPropensity));
        double hi = Math.Max(inner.Max(c => c.TwinningThreshold), inner.Max(c => c.TwinningPropensity));
        double pad = (hi - lo) * 0.08 + 1e-6;

        var diagonal = plot.Add.Line(lo - pad, lo - pad, hi + pad, hi + pad);
        diagonal.Color = theme.Reference;
        diagonal.LineWidth = 1;

        void Series(IEnumerable<CellRecord> cells, Color color, string label)
        {
            var list = cells.ToList();
            if (list.Count == 0) return;
            var m = plot.Add.Markers(list.Select(c => c.TwinningThreshold).ToArray(),
                list.Select(c => c.TwinningPropensity).ToArray(), MarkerShape.FilledCircle, 9, color);
            // 2 px surface ring separates overlapping markers.
            m.MarkerStyle.OutlineColor = theme.Surface;
            m.MarkerStyle.OutlineWidth = 2;
        }
        Series(inner.Where(c => c.Lamellae.Count > 0), theme.Series1, L.T("Twinned"));
        Series(inner.Where(c => c.Lamellae.Count == 0), theme.Series2, L.T("Not twinned"));

        plot.XLabel(L.T("Hall–Petch threshold"));
        plot.YLabel(L.T("Twinning propensity"));
        plot.Axes.SetLimits(lo - pad, hi + pad, lo - pad, hi + pad);

        var legend = new LegendEntry[]
        {
            new(L.T("Twinned"), theme.Series1),
            new(L.T("Not twinned"), theme.Series2),
            new(L.T("Propensity = threshold"), theme.Reference, IsLine: true),
        };
        return new ChartContent(p =>
        {
            var nearest = inner.MinBy(c => Math.Pow(c.TwinningThreshold - p.X, 2) + Math.Pow(c.TwinningPropensity - p.Y, 2))!;
            double tolerance = (hi - lo + 2 * pad) * 0.025;
            return Math.Abs(nearest.TwinningThreshold - p.X) < tolerance && Math.Abs(nearest.TwinningPropensity - p.Y) < tolerance
                ? L.F("Grain {0} · propensity {1:0.000} · threshold {2:0.000} · ", nearest.Cid, nearest.TwinningPropensity, nearest.TwinningThreshold) +
                  (nearest.Lamellae.Count > 0 ? L.P(nearest.Lamellae.Count, "{0} lamella|{0} lamellae") : L.T("not twinned"))
                : null;
        }, legend);
    }

    // Grains with one lamella: density of its position and half-width, both as fractions
    // of the grain's Feret length.
    public static Func<Coordinates, string?> LamellaDensity(Plot plot, RunData run, ChartTheme theme)
    {
        theme.Apply(plot);
        var points = run.Cells.Where(c => c.Rho > 0 && c.Lamellae.Count == 1)
            .Select(c => (X: Math.Abs(c.Lamellae[0].Center - c.A) / c.Rho, Y: c.Lamellae[0].Width / c.Rho))
            .ToList();
        if (points.Count < 3) return Empty(plot, L.T("Needs at least 3 grains with one lamella"), theme);

        double yMax = Math.Max(0.1, points.Max(p => p.Y) * 1.1);
        GaussianKde2D? kde = null;
        try
        {
            kde = new GaussianKde2D(points.Select(p => p.X).ToList(), points.Select(p => p.Y).ToList());
            var heatmap = plot.Add.Heatmap(kde.Grid(0, 1, 0, yMax, 120));
            heatmap.Colormap = ChartTheme.SequentialColormap;
            heatmap.Extent = new CoordinateRect(0, 1, 0, yMax);
            heatmap.FlipVertically = true;
            heatmap.Smooth = true;
            var bar = plot.Add.ColorBar(heatmap);
            bar.Label = L.T("Density");
            bar.Axis.Label.ForeColor = theme.TextSecondary;
            bar.Axis.Label.Bold = false;
            bar.Axis.Label.FontSize = (float)Tessa.Design.Theme.TextSize.Of(12);
            bar.Axis.TickLabelStyle.ForeColor = theme.TextSecondary;
        }
        catch (ArgumentException)
        {
            // Degenerate data: points only.
        }

        var markers = plot.Add.Markers(points.Select(p => p.X).ToArray(), points.Select(p => p.Y).ToArray(),
            MarkerShape.FilledCircle, 6, theme.TextPrimary.WithAlpha(0.55));
        markers.MarkerStyle.OutlineColor = theme.Surface;
        markers.MarkerStyle.OutlineWidth = 1;
        plot.XLabel(L.T("Lamella centre (fraction of Feret length)"));
        plot.YLabel(L.T("Half-width (fraction of Feret length)"));
        plot.Axes.SetLimits(0, 1, 0, yMax);

        return p => p.X is >= 0 and <= 1 && p.Y >= 0 && p.Y <= yMax && kde is not null
            ? L.F("centre {0:0.00} · half-width {1:0.000} · density {2:0.0}", p.X, p.Y, kde.Evaluate(p.X, p.Y))
            : null;
    }

    private static Func<Coordinates, string?> HistogramChart(
        Plot plot, IReadOnlyList<double> values, double lo, double hi, int bins, string xLabel, ChartTheme theme)
    {
        theme.Apply(plot);
        var histogram = Histogram.Compute(values, bins, lo, hi);
        var bars = histogram.Counts.Select((count, i) => new Bar
        {
            Position = (histogram.Edges[i] + histogram.Edges[i + 1]) / 2,
            Value = count,
            // Narrower than the bin: a surface-coloured gap separates adjacent bars.
            Size = (histogram.Edges[i + 1] - histogram.Edges[i]) * 0.88,
            FillColor = theme.Series1,
            LineWidth = 0,
        }).ToList();
        plot.Add.Bars(bars);
        plot.XLabel(xLabel);
        plot.YLabel(L.T("Grains"));
        // Small padding so the end tick labels and the tallest bar's label aren't clipped.
        double pad = (hi - lo) * 0.03;
        plot.Axes.SetLimits(lo - pad, hi + pad, 0, (histogram.Counts.Length == 0 ? 1 : histogram.Counts.Max()) * 1.15);

        return p =>
        {
            if (p.X < lo || p.X > hi) return null;
            int i = Math.Min(bins - 1, (int)((p.X - lo) / (hi - lo) * bins));
            return L.P((long)histogram.Counts[i], "{0:0.000}–{1:0.000}: {2:0} grain|{0:0.000}–{1:0.000}: {2:0} grains",
                histogram.Edges[i], histogram.Edges[i + 1], histogram.Counts[i]);
        };
    }

    private static Func<Coordinates, string?> Empty(Plot plot, string message, ChartTheme theme)
    {
        var text = plot.Add.Annotation(message);
        text.LabelFontColor = theme.TextSecondary;
        text.LabelBackgroundColor = theme.Surface;
        text.LabelBorderColor = theme.Surface;
        plot.Axes.Frameless();
        return _ => null;
    }
}
