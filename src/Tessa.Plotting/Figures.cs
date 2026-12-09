using MathNet.Numerics.Distributions;
using ScottPlot;
using SkiaSharp;
using Tessa.Analysis;

namespace Tessa.Plotting;

// The thesis figures, formerly drawn with matplotlib/seaborn (uni/article/*.py) and R
// (linreg.R). Numbers come from Tessa.Analysis (NumPy-style histograms, SciPy-style KDE,
// R-style regression); this class only draws. Single-panel figures can be .png or .svg;
// multi-panel figures are written as PNG.
public static class Figures
{
    public const int Width = 1000;

    private static readonly AsyncLocal<double?> ScaleSlot = new();

    // The pixel scale of PNG figures written in this scope (and the async flow it starts):
    // 2 doubles the pixels with the same layout, for slides and print. SVG is unaffected.
    public static IDisposable Scaled(double scale)
    {
        if (!(scale > 0) || scale > 8) throw new ArgumentOutOfRangeException(nameof(scale));
        var previous = ScaleSlot.Value;
        ScaleSlot.Value = scale;
        return new Restore(() => ScaleSlot.Value = previous);
    }

    private static double PixelScale => ScaleSlot.Value ?? 1;

    private sealed class Restore(Action undo) : IDisposable
    {
        public void Dispose() => undo();
    }

    // hist.py: one density histogram per run, stacked, sharing the x axis.
    public static string Distributions(
        IReadOnlyList<(string Label, RunData Run)> runs, DistributionMetric metric, string path)
    {
        var (bins, lo, hi, xMin, xMax, yMax, xLabel) = metric == DistributionMetric.Propensity
            ? (40, 0.0, 0.5, 0.15, 0.52, 35.0, "Propensity")
            : (40, 0.2, 0.7, 0.2, 0.7, 40.0, "Volume Fraction");

        var plots = runs.Select((r, i) =>
        {
            var values = r.Run.Cells.Select(c => metric == DistributionMetric.Propensity
                ? c.TwinningPropensity : c.VolumeFraction).ToList();
            var plot = new Plot();
            AddHistogram(plot, Histogram.Compute(values, bins, lo, hi, density: true), Colors.Black.WithAlpha(0.9));
            plot.Title(r.Label, 15);
            plot.YLabel("Frequency", 15);
            if (i == runs.Count - 1) plot.XLabel(xLabel, 15);
            plot.Axes.SetLimits(xMin, xMax, 0, yMax);
            return plot;
        }).ToList();

        return SaveRows(plots, path, Width, 240 * plots.Count);
    }

    // lam_kde.py: KDE of normalised (centre, semi-width) for grains with one lamella, and
    // per lamella for grains with two. Returns the written paths.
    public static List<string> LamellaDensity(RunData run, string pathPrefix)
    {
        // load_json_data(): every grain with 1–3 lamellae, positions relative to the Feret interval.
        var byCount = run.Cells
            .Where(c => c.Rho > 0 && c.Lamellae.Count is >= 1 and <= 3)
            .GroupBy(c => c.Lamellae.Count)
            .ToDictionary(g => g.Key, g => g.Select(c => c.Lamellae
                .Select(l => (Center: Math.Abs(l.Center - c.A) / c.Rho, Width: l.Width / c.Rho)).ToArray()).ToList());

        var written = new List<string>();
        if (byCount.TryGetValue(1, out var one) && one.Count >= 3)
        {
            var plot = DensityPanel(one.Select(r => r[0]).ToList(), 0.1, Colormap.Greens, "Center", "Semiwidth");
            var path = pathPrefix + "-1-lamella.png";
            written.Add(Save(plot, path, 600, 400));
        }
        if (byCount.TryGetValue(2, out var two) && two.Count >= 3)
        {
            var first = DensityPanel(two.Select(r => r[0]).ToList(), 0.25, Colormap.Greys, "d₁", "Semi-width");
            var second = DensityPanel(two.Select(r => r[1]).ToList(), 0.25, Colormap.Greys, "d₂", null);
            written.Add(SaveColumns([first, second], pathPrefix + "-2-lamellae.png", 1200, 400));
        }
        return written;
    }

    // model.py: number of inner neighbours per inner grain (row sums of the inner block of M).
    public static string NeighborCounts(IReadOnlyList<int> counts, string path)
    {
        var plot = new Plot();
        int max = counts.Count == 0 ? 0 : counts.Max();
        var bars = Enumerable.Range(0, max + 1)
            .Select(k => new Bar { Position = k, Value = counts.Count(c => c == k), Size = 1, FillColor = Colors.Black, LineColor = Colors.Black })
            .ToList();
        plot.Add.Bars(bars);
        plot.XLabel("Number of Neighbors", 20);
        plot.YLabel("Number of Cells", 20);
        plot.Axes.Margins(bottom: 0);
        return Save(plot, path, 800, 500);
    }

    // model.py: volumes of the inner grains, 40 bins.
    public static string GrainVolumes(IReadOnlyList<double> volumes, string path)
    {
        var plot = new Plot();
        AddHistogram(plot, Histogram.Compute(volumes, 40), Colors.Black);
        plot.XLabel("Cell Volume", 20);
        plot.YLabel("Number of Cells", 20);
        plot.Axes.Margins(bottom: 0);
        return Save(plot, path, 800, 500);
    }

    // linreg.R diagnostics: normal QQ plot with qqline, and residuals against fitted values.
    public static string RegressionDiagnostics(LinearModel model, string path)
    {
        var residuals = model.Residuals;
        int n = residuals.Length;
        var order = Enumerable.Range(0, n).OrderBy(i => residuals[i]).ToArray();
        var theoretical = PPoints(n).Select(p => Normal.InvCDF(0, 1, p)).ToArray();
        var sample = order.Select(i => residuals[i]).ToArray();

        var qq = new Plot();
        qq.Add.Markers(theoretical, sample, MarkerShape.FilledCircle, 5, Colors.Black);
        // qqline: through the first and third quartiles of the sample and of N(0, 1).
        double y1 = Quantile(sample, 0.25), y3 = Quantile(sample, 0.75);
        double x1 = Normal.InvCDF(0, 1, 0.25), x3 = Normal.InvCDF(0, 1, 0.75);
        double slope = (y3 - y1) / (x3 - x1), intercept = y1 - slope * x1;
        var line = qq.Add.Function(x => intercept + slope * x);
        line.LineColor = Colors.Black;
        double pad = 0.05 * (sample[^1] - sample[0] + 1e-12);
        qq.Axes.SetLimits(theoretical[0] - 0.2, theoretical[^1] + 0.2, sample[0] - pad, sample[^1] + pad);
        qq.Title("Normal Q-Q Plot");
        qq.XLabel("Theoretical Quantiles");
        qq.YLabel("Sample Quantiles");

        var rf = new Plot();
        rf.Add.Markers(model.Fitted, residuals, MarkerShape.FilledCircle, 5, Colors.Gray);
        rf.Add.HorizontalLine(0, 1, Colors.Gray, LinePattern.Dashed);
        rf.XLabel("Fitted Values");
        rf.YLabel("Residuals");

        return SaveColumns([qq, rf], path, 1200, 500);
    }

    // Lamellae across grain boundaries, one row per group: left, the angle between the two
    // twin planes' traces on the shared face (pairs of twinned grains, weighted by face area)
    // with the uniform distribution of independent isotropic planes; right, per pair the
    // overlap ratio (log₂; 0 = lamellae meet as often as independent covering gives; pairs whose
    // lamellae don't meet at all are drawn at −4).
    public static string BoundaryLamellae(
        IReadOnlyList<(string Label, double[] Angles, double[] AngleWeights, double[] Log2Overlap, double Pooled)> panels,
        string path)
    {
        var palette = new ScottPlot.Palettes.Category10();
        var plots = new List<Plot>();
        foreach (var (label, angles, weights, overlap, pooled) in panels)
        {
            const int bins = 18;
            double width = 90.0 / bins, total = weights.Sum();
            var density = new double[bins];
            for (int i = 0; i < angles.Length; i++)
                density[Math.Clamp((int)(angles[i] / width), 0, bins - 1)] += weights[i];
            var left = new Plot();
            var bars = left.Add.Bars(Enumerable.Range(0, bins).Select(i => (i + 0.5) * width).ToArray(),
                density.Select(d => total > 0 ? d / (total * width) : 0).ToArray());
            foreach (var b in bars.Bars) { b.Size = width * 0.9; b.FillColor = palette.GetColor(0).WithAlpha(0.5); b.LineWidth = 0; }
            bars.LegendText = $"twinned neighbours ({angles.Length} pairs, area-weighted)";
            var uniform = left.Add.HorizontalLine(1.0 / 90, 1.5f, Colors.Black, LinePattern.Dashed);
            uniform.LegendText = "independent isotropic planes";
            left.Title(label, 14);
            left.XLabel("Angle between twin-plane traces (°)", 13);
            left.YLabel("Density (1/°)", 13);
            left.Axes.Margins(bottom: 0);
            left.Axes.SetLimitsX(0, 90);
            left.ShowLegend(Alignment.UpperLeft);

            var right = new Plot();
            var finite = overlap.Where(double.IsFinite).ToArray();
            if (finite.Length > 0)
            {
                var h = Histogram.Compute(finite, 30, -4, 4, density: true);
                AddHistogram(right, h, palette.GetColor(1).WithAlpha(0.8));
            }
            var zero = right.Add.VerticalLine(0, 1.5f, Colors.Black, LinePattern.Dashed);
            zero.LegendText = "independent covering";
            right.Title(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"{label}: pooled overlap {pooled:F3} ({finite.Length} pairs)"), 14);
            right.XLabel("log₂ overlap ratio on the shared face", 13);
            right.YLabel("Density", 13);
            right.Axes.SetLimitsX(-4, 4);
            right.HideLegend();
            plots.Add(left);
            plots.Add(right);
        }
        return SaveGrid(plots, 2, path, 1300, 380 * panels.Count);
    }

    // Pawlas, Karafiátová & Heller (2020), Fig. 8, centred: the weighted disorientation
    // distribution F̄(β) of neighbouring grains minus its mean under the permutation null
    // model, with the 95 % global ERL envelope of the permuted functions. The test rejects
    // independent marking at 5 % about where the curve leaves the band. One panel per run.
    public static string MarkingEnvelopes(
        IReadOnlyList<(string Label, double[] Beta, double[] Observed, double[] NullMean, double[] Lower, double[] Upper, double PAvg, double PErl, int Permutations)> panels,
        string path)
    {
        var accent = Color.FromHex("#257de0");
        var band = Color.FromHex("#8a9199").WithAlpha(0.28);
        double extent = 1e-3;
        foreach (var p in panels)
            for (int r = 0; r < p.Beta.Length; r++)
                extent = Math.Max(extent, Math.Max(Math.Abs(p.Observed[r] - p.NullMean[r]),
                    Math.Max(Math.Abs(p.Lower[r] - p.NullMean[r]), Math.Abs(p.Upper[r] - p.NullMean[r]))));
        extent *= 1.1;

        var plots = panels.Select((p, i) =>
        {
            var plot = new Plot();
            var lower = p.Lower.Select((v, r) => v - p.NullMean[r]).ToArray();
            var upper = p.Upper.Select((v, r) => v - p.NullMean[r]).ToArray();
            var fill = plot.Add.FillY(p.Beta, lower, upper);
            fill.FillColor = band;
            fill.LineWidth = 0;
            fill.LegendText = string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"95 % global envelope, {p.Permutations} permutations");
            plot.Add.HorizontalLine(0, 1, Colors.Black.WithAlpha(0.35), LinePattern.Dotted);
            var observed = plot.Add.ScatterLine(p.Beta, p.Observed.Select((v, r) => v - p.NullMean[r]).ToArray(), accent);
            observed.LineWidth = 2;
            observed.LegendText = "observed";
            plot.Title(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"{p.Label}   p(avg) = {p.PAvg:0.###}, p(erl) = {p.PErl:0.####}"), 13);
            plot.YLabel("F̄(β) − permutation mean", 13);
            if (i == panels.Count - 1) plot.XLabel("Disorientation angle β (°)", 13);
            plot.Axes.SetLimits(0, p.Beta[^1], -extent, extent);
            plot.Grid.MajorLineColor = Colors.Black.WithAlpha(0.06);
            plot.Axes.Bottom.TickGenerator = new ScottPlot.TickGenerators.NumericFixedInterval(10);
            plot.Axes.Left.TickGenerator = new ScottPlot.TickGenerators.NumericFixedInterval(0.05);
            plot.Legend.ShadowColor = Colors.Transparent;
            plot.Legend.OutlineColor = Colors.Black.WithAlpha(0.15);
            if (i == 0) plot.ShowLegend(Alignment.UpperLeft); else plot.HideLegend();
            return plot;
        }).ToList();
        return SaveRows(plots, path, Width, 260 * plots.Count);
    }

    // Disorientation angles (degrees) between neighbouring grains as a density histogram,
    // with the same grains' random pairs (the texture's uncorrelated distribution) and
    // Mackenzie's distribution for uniform orientations as outlines; one panel per group.
    public static string Disorientations(
        IReadOnlyList<(string Label, double[] Neighbors, double[] RandomPairs)> panels, double[] mackenzie, string path)
    {
        const double lo = 0, hi = 65;
        const int bins = 26;
        double width = (hi - lo) / bins;
        double[] Density(double[] v)
        {
            var counts = new double[bins];
            foreach (var x in v)
            {
                int b = (int)Math.Floor((x - lo) / width);
                if (b >= 0 && b < bins) counts[b]++;
            }
            return counts.Select(c => v.Length == 0 ? 0 : c / (v.Length * width)).ToArray();
        }
        (double[] X, double[] Y) Steps(double[] density)
        {
            var xs = new List<double>(); var ys = new List<double>();
            for (int i = 0; i < bins; i++)
            {
                xs.Add(lo + i * width); ys.Add(density[i]);
                xs.Add(lo + (i + 1) * width); ys.Add(density[i]);
            }
            return (xs.ToArray(), ys.ToArray());
        }
        var palette = new ScottPlot.Palettes.Category10();
        var centers = Enumerable.Range(0, bins).Select(i => lo + (i + 0.5) * width).ToArray();
        var mk = Steps(Density(mackenzie));
        var plots = panels.Select((panel, index) =>
        {
            var plot = new Plot();
            var bars = plot.Add.Bars(centers, Density(panel.Neighbors));
            foreach (var b in bars.Bars)
            {
                b.Size = width * 0.9;
                b.FillColor = palette.GetColor(0).WithAlpha(0.45);
                b.LineWidth = 0;
            }
            bars.LegendText = $"neighbouring grains ({panel.Neighbors.Length} pairs)";
            var random = Steps(Density(panel.RandomPairs));
            var r = plot.Add.ScatterLine(random.X, random.Y, palette.GetColor(1));
            r.LineWidth = 2;
            r.LegendText = "random pairs of the same grains";
            var m = plot.Add.ScatterLine(mk.X, mk.Y, Colors.Black);
            m.LineWidth = 1.5f;
            m.LinePattern = LinePattern.Dashed;
            m.LegendText = "Mackenzie (uniform)";
            plot.Title(panel.Label, 15);
            plot.YLabel("Density (1/°)", 15);
            plot.XLabel("Disorientation angle (°)", 15);
            plot.Axes.Margins(bottom: 0);
            plot.Axes.SetLimitsX(lo, hi);
            if (index == 0) plot.ShowLegend(Alignment.UpperLeft);
            else plot.HideLegend();
            return plot;
        }).ToList();
        return SaveRows(plots, path, 800, 340 * plots.Count);
    }

    // Fig. 7 of the paper: the share of inner grains with k = 1 … k_max lamellae against a
    // swept parameter, one panel per group; per x the mean over the realizations with its
    // 95% t interval. Line styles as the paper's (k = 1 solid, 2 dashed, 3 dotted where the
    // paper dash-dots), also coloured.
    public static string LamellaCounts(
        IReadOnlyList<(string Label, IReadOnlyList<(double X, IReadOnlyList<double[]> Shares)> Points)> panels,
        string xLabel, string path)
    {
        var palette = new ScottPlot.Palettes.Category10();
        LinePattern[] patterns = [LinePattern.Solid, LinePattern.Dashed, LinePattern.Dotted, LinePattern.DenselyDashed];
        int kMax = panels.SelectMany(p => p.Points).SelectMany(p => p.Shares).Select(s => s.Length).DefaultIfEmpty(0).Max();
        var plots = panels.Select((panel, index) =>
        {
            var plot = new Plot();
            var xs = panel.Points.Select(p => p.X).ToArray();
            double span = xs.Length > 1 ? xs.Max() - xs.Min() : 1;
            for (int k = 1; k <= kMax; k++)
            {
                var color = palette.GetColor(k - 1);
                var summaries = panel.Points
                    .Select(p => Statistics.Summarize(p.Shares.Select(s => k <= s.Length ? s[k - 1] : 0)))
                    .ToList();
                var line = plot.Add.ScatterLine(xs, summaries.Select(s => s.Mean).ToArray(), color);
                line.LinePattern = patterns[(k - 1) % patterns.Length];
                line.LineWidth = 2;
                line.MarkerSize = 6;
                line.MarkerShape = MarkerShape.FilledCircle;
                line.LegendText = k == 1 ? "1 lamella" : $"{k} lamellae";
                for (int i = 0; i < xs.Length; i++)
                {
                    if (double.IsNaN(summaries[i].Low)) continue;
                    var bar = plot.Add.Line(xs[i], summaries[i].Low, xs[i], summaries[i].High);
                    bar.Color = color;
                    bar.LineWidth = 1.5f;
                    foreach (var y in new[] { summaries[i].Low, summaries[i].High })
                    {
                        var cap = plot.Add.Line(xs[i] - span * 0.01, y, xs[i] + span * 0.01, y);
                        cap.Color = color;
                        cap.LineWidth = 1.5f;
                    }
                }
            }
            plot.Title(panel.Label, 15);
            plot.YLabel("Relative frequency", 15);
            plot.XLabel(xLabel, 15);
            plot.Axes.SetLimitsY(0, 1);
            if (xs.Length > 0) plot.Axes.SetLimitsX(xs.Min() - span * 0.05, xs.Max() + span * 0.05);
            if (index == 0) plot.ShowLegend(Alignment.UpperRight);
            else plot.HideLegend();
            return plot;
        }).ToList();
        return SaveRows(plots, path, 800, 360 * plots.Count);
    }

    // linreg.R: data points of y against one variable, grouped by a categorical column,
    // with the fitted curve of each group.
    public static string RegressionCurves(
        LinearModel model, DataTable data, string variable, string? group, double from, double to, string path)
    {
        var plot = new Plot();
        var levels = group is null ? [""] : data.Levels(group);
        var palette = new ScottPlot.Palettes.Category10();
        var y = Formula.Evaluate(model.Formula.Response, data);
        var x = data.Numeric(variable);

        for (int g = 0; g < levels.Length; g++)
        {
            var color = palette.GetColor(g);
            var rows = Enumerable.Range(0, data.RowCount)
                .Where(i => group is null || data.Categorical(group)[i] == levels[g]).ToArray();
            var markers = plot.Add.Markers(rows.Select(i => x[i]).ToArray(), rows.Select(i => y[i]).ToArray(),
                g == 0 ? MarkerShape.OpenCircle : MarkerShape.OpenTriangleUp, 8, color);
            markers.LegendText = levels[g];

            const int points = 200;
            var curveColumns = new Dictionary<string, string[]>
            {
                [variable] = Enumerable.Range(0, points)
                    .Select(i => (from + (to - from) * i / (points - 1)).ToString("R", System.Globalization.CultureInfo.InvariantCulture))
                    .ToArray(),
            };
            if (group is not null) curveColumns[group] = Enumerable.Repeat(levels[g], points).ToArray();
            var curveData = new DataTable(curveColumns);
            var curve = plot.Add.ScatterLine(curveData.Numeric(variable), model.Predict(curveData), color);
            curve.LinePattern = LinePattern.Dashed;
            curve.LineWidth = 2;
        }

        plot.XLabel(variable, 15);
        plot.YLabel(model.Formula.Response, 15);
        if (group is not null) plot.ShowLegend(Alignment.UpperLeft);
        return Save(plot, path, 800, 600);
    }

    // linreg.R: predictions over a two-variable grid (ggplot geom_tile, plasma colours).
    public static string RegressionHeatmap(
        double[] xValues, double[] yValues, Func<double, double, double> predict, string xLabel, string yLabel,
        string zLabel, string path)
    {
        var z = new double[yValues.Length, xValues.Length];
        for (int r = 0; r < yValues.Length; r++)
        for (int c = 0; c < xValues.Length; c++)
            z[r, c] = predict(xValues[c], yValues[r]);

        var plot = new Plot();
        var heatmap = plot.Add.Heatmap(z);
        heatmap.Colormap = new ScottPlot.Colormaps.Plasma();
        heatmap.Extent = new CoordinateRect(xValues[0], xValues[^1], yValues[0], yValues[^1]);
        heatmap.FlipVertically = true;
        var bar = plot.Add.ColorBar(heatmap);
        bar.Label = zLabel;
        plot.XLabel(xLabel, 16);
        plot.YLabel(yLabel, 16);
        plot.Axes.Margins(0, 0);
        return Save(plot, path, 800, 600);
    }

    // ── helpers ─────────────────────────────────────────────────────────────

    private static Plot DensityPanel(List<(double Center, double Width)> points, double yMax, Colormap colormap,
        string xLabel, string? yLabel)
    {
        var plot = new Plot();
        var cx = points.Select(p => p.Center).ToArray();
        var cy = points.Select(p => p.Width).ToArray();
        // The article's limits (0.1 / 0.25), extended when the data reach beyond them.
        yMax = Math.Max(yMax, cy.Max() * 1.05);

        const int size = 200;
        try
        {
            var kde = new GaussianKde2D(cx, cy);
            var grid = kde.Grid(0, 1, 0, yMax, size);
            var heatmap = plot.Add.Heatmap(grid);
            heatmap.Colormap = colormap == Colormap.Greens
                ? new ScottPlot.Colormaps.Greens()
                : new ScottPlot.Colormaps.GrayscaleReversed();
            heatmap.Extent = new CoordinateRect(0, 1, 0, yMax);
            heatmap.FlipVertically = true;
            heatmap.Smooth = true;
            var bar = plot.Add.ColorBar(heatmap);
            bar.Label = "Density";
        }
        catch (ArgumentException)
        {
            // Degenerate data (e.g. identical widths): show the points only.
        }

        plot.Add.Markers(cx, cy, MarkerShape.FilledCircle, 4, Colors.Black.WithAlpha(0.5));
        plot.Axes.SetLimits(0, 1, 0, yMax);
        plot.XLabel(xLabel, 15);
        if (yLabel is not null) plot.YLabel(yLabel, 15);
        return plot;
    }

    private enum Colormap { Greens, Greys }

    private static void AddHistogram(Plot plot, Histogram histogram, Color color)
    {
        var bars = histogram.Counts.Select((count, i) => new Bar
        {
            Position = (histogram.Edges[i] + histogram.Edges[i + 1]) / 2,
            Value = count,
            Size = histogram.Edges[i + 1] - histogram.Edges[i],
            FillColor = color,
            LineWidth = 0,
        }).ToList();
        plot.Add.Bars(bars);
    }

    // R's ppoints(n): (i − a)/(n + 1 − 2a), a = 3/8 for n ≤ 10, else 1/2.
    internal static double[] PPoints(int n)
    {
        double a = n <= 10 ? 3.0 / 8 : 0.5;
        return Enumerable.Range(1, n).Select(i => (i - a) / (n + 1 - 2 * a)).ToArray();
    }

    // R's default quantile (type 7) of sorted values.
    internal static double Quantile(double[] sorted, double p)
    {
        double h = (sorted.Length - 1) * p;
        int lo = (int)Math.Floor(h);
        int hi = Math.Min(lo + 1, sorted.Length - 1);
        return sorted[lo] + (h - lo) * (sorted[hi] - sorted[lo]);
    }

    private static string Save(Plot plot, string path, int width, int height)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        if (path.EndsWith(".svg", StringComparison.OrdinalIgnoreCase)) plot.SaveSvg(path, width, height);
        else
        {
            plot.ScaleFactor = PixelScale;
            plot.SavePng(path, (int)Math.Round(width * PixelScale), (int)Math.Round(height * PixelScale));
        }
        return Path.GetFullPath(path);
    }

    private static string SaveRows(IReadOnlyList<Plot> plots, string path, int width, int height) =>
        SaveMultiplot(plots, new ScottPlot.MultiplotLayouts.Rows(), path, width, height);

    // Row by row, `columns` plots per row.
    private static string SaveGrid(IReadOnlyList<Plot> plots, int columns, string path, int width, int height) =>
        SaveMultiplot(plots, new ScottPlot.MultiplotLayouts.Grid((plots.Count + columns - 1) / columns, columns), path, width, height);

    private static string SaveColumns(IReadOnlyList<Plot> plots, string path, int width, int height) =>
        SaveMultiplot(plots, new ScottPlot.MultiplotLayouts.Columns(), path, width, height);

    private static string SaveMultiplot(IReadOnlyList<Plot> plots, IMultiplotLayout layout, string path, int width, int height)
    {
        // Multiplot(first) avoids the empty default subplot of the parameterless constructor.
        var multiplot = new Multiplot(plots[0]) { Layout = layout };
        foreach (var plot in plots.Skip(1)) multiplot.Subplots.Add(plot);

        double scale = PixelScale;
        using var surface = SKSurface.Create(new SKImageInfo((int)Math.Round(width * scale), (int)Math.Round(height * scale)));
        surface.Canvas.Clear(SKColors.White);
        surface.Canvas.Scale((float)scale);
        multiplot.Render(surface.Canvas, new PixelRect(0, width, height, 0));
        using var image = surface.Snapshot();
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);

        var full = Path.GetFullPath(Path.ChangeExtension(path, ".png"));
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        using var file = File.Create(full);
        data.SaveTo(file);
        return full;
    }
}

public enum DistributionMetric { Propensity, VolumeFraction }
