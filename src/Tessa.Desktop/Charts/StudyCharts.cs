using System.Globalization;
using System.Text.Json;
using ScottPlot;
using Tessa.Studies;
using Tessa.Desktop.Localization;

namespace Tessa.Desktop.Charts;

// Charts of a study's summary.
public static class StudyCharts
{
    public const int MaxSeries = 6;

    // Mean and 95% t interval per grid point: the table's columns (the last grid parameter)
    // along x, one series per table row. A single parameter goes along x with one series.
    public static ChartContent MeansWithIntervals(Plot plot, StudyResults results, SummaryLayout layout, int metric, ChartTheme theme)
    {
        theme.Apply(plot);
        var d = results.Plan.Definition;
        var m = StudySummary.Metrics[metric];

        // x positions: the swept parameter's values when they are numbers, else 1, 2, …
        bool single = layout.ColumnAxis is null;
        var xAxis = single ? (d.Grid.Count == 1 ? d.Grid[0] : null) : layout.ColumnAxis;
        int count = single ? layout.Rows : layout.Columns;
        int seriesCount = single ? 1 : layout.Rows;
        var labels = xAxis?.Values.Select(StudyDefinition.Display).ToList()
                     ?? Enumerable.Range(1, count).Select(i => i.ToString(CultureInfo.InvariantCulture)).ToList();
        bool numeric = xAxis is not null && xAxis.Values.All(v => v.GetValueKind() == JsonValueKind.Number);
        var xs = Enumerable.Range(0, count)
            .Select(i => numeric ? xAxis!.Values[i].GetValue<double>() : i + 1.0).ToArray();
        double span = xs.Length > 1 ? xs.Max() - xs.Min() : 1;
        // Dodge the series a little so their intervals don't overlap.
        double dodge = span * 0.012;

        var points = new List<(double X, double Y, string Text)>();
        var legend = new List<LegendEntry>();
        for (int s = 0; s < Math.Min(seriesCount, MaxSeries); s++)
        {
            var color = theme.Categorical[s];
            double offset = (s - (Math.Min(seriesCount, MaxSeries) - 1) / 2.0) * dodge;
            var means = new List<(double X, double Y)>();
            for (int i = 0; i < count; i++)
            {
                int point = single ? layout.Point(i, 0) : layout.Point(s, i);
                var summary = results.Summaries[(point, metric)];
                if (summary.N == 0 || double.IsNaN(summary.Mean)) continue;
                double x = xs[i] + offset;
                means.Add((x, summary.Mean));
                if (!double.IsNaN(summary.Low))
                {
                    var bar = plot.Add.Line(x, summary.Low, x, summary.High);
                    bar.Color = color;
                    bar.LineWidth = 1.5f;
                    foreach (var y in new[] { summary.Low, summary.High })
                    {
                        var cap = plot.Add.Line(x - dodge * 0.6, y, x + dodge * 0.6, y);
                        cap.Color = color;
                        cap.LineWidth = 1.5f;
                    }
                }
                string where = single ? layout.RowLabels[i] : $"{layout.RowLabels[s]}, {layout.ColumnLabels[i]}";
                string f(double v) => v.ToString("F" + m.Digits.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
                points.Add((x, summary.Mean, summary.N > 1
                    ? L.F("{0}: mean {1} (SD {2}), 95% CI ({3}, {4}), n = {5}", where, f(summary.Mean), f(summary.StandardDeviation), f(summary.Low), f(summary.High), summary.N)
                    : $"{where}: {f(summary.Mean)}, n = 1"));
            }
            if (means.Count == 0) continue;
            var line = plot.Add.ScatterLine(means.Select(p => p.X).ToArray(), means.Select(p => p.Y).ToArray(), color);
            line.LineWidth = 2;
            line.MarkerSize = 9;
            line.MarkerShape = MarkerShape.FilledCircle;
            line.MarkerStyle.OutlineColor = theme.Surface;
            line.MarkerStyle.OutlineWidth = 2;
            if (!single) legend.Add(new LegendEntry($"{layout.RowHeader} = {layout.RowLabels[s]}", color));
        }

        plot.XLabel(xAxis?.Key ?? L.T("grid point"));
        plot.YLabel(L.T(m.Title));
        if (!numeric)
            plot.Axes.Bottom.TickGenerator = new ScottPlot.TickGenerators.NumericManual(xs, labels.ToArray());
        double pad = span * 0.08 + (xs.Length > 1 ? 0 : 0.5);
        plot.Axes.SetLimitsX(xs.Min() - pad, xs.Max() + pad);

        return new ChartContent(c =>
        {
            if (points.Count == 0) return null;
            var limits = plot.Axes.GetLimits();
            var nearest = points.MinBy(p => Math.Pow((p.X - c.X) / limits.HorizontalSpan, 2) + Math.Pow((p.Y - c.Y) / limits.VerticalSpan, 2));
            return Math.Abs(nearest.X - c.X) < limits.HorizontalSpan * 0.05 ? nearest.Text : null;
        }, legend);
    }

    // Every realization per grid point over a Tukey box plot: the box from Q1 to Q3 with the
    // median, whiskers to the most extreme values inside the fences (Q1 − 1.5·IQR, Q3 + 1.5·IQR),
    // and the runs outside them as hollow rings (study.csv's outlier flags). Grid points with
    // fewer than four finished runs show their dots only. Grouping and colours as in
    // MeansWithIntervals.
    public static ChartContent Distribution(Plot plot, StudyResults results, SummaryLayout layout, int metric, ChartTheme theme)
    {
        theme.Apply(plot);
        var d = results.Plan.Definition;
        var m = StudySummary.Metrics[metric];
        bool single = layout.ColumnAxis is null;
        int count = single ? layout.Rows : layout.Columns;
        int seriesCount = Math.Min(single ? 1 : layout.Rows, MaxSeries);
        var xAxis = single ? (d.Grid.Count == 1 ? d.Grid[0] : null) : layout.ColumnAxis;
        var labels = xAxis?.Values.Select(StudyDefinition.Display).ToList()
                     ?? (single ? layout.RowLabels : layout.ColumnLabels).ToList();

        // Categorical x: groups at 1, 2, …; the series side by side inside a group.
        double groupWidth = 0.8, slot = groupWidth / seriesCount, boxHalf = Math.Min(slot * 0.36, 0.16);
        string f(double v) => v.ToString("F" + m.Digits.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
        var points = new List<(double X, double Y, string Text)>();
        var legend = new List<LegendEntry>();
        for (int s = 0; s < seriesCount; s++)
        {
            var color = theme.Categorical[s];
            for (int i = 0; i < count; i++)
            {
                int point = single ? layout.Point(i, 0) : layout.Point(s, i);
                double x = i + 1 - groupWidth / 2 + slot * (s + 0.5);
                var runs = results.Plan.Runs.Where(r => r.Point == point && results.Values.ContainsKey(r.Id)).ToList();
                if (runs.Count == 0) continue;
                var fences = results.Fences[(point, metric)];
                string where = single ? layout.RowLabels[i] : $"{layout.RowLabels[s]}, {layout.ColumnLabels[i]}";

                if (fences is not null)
                {
                    var inside = runs.Select(r => results.Values[r.Id][metric]).Where(v => !fences.IsOutlier(v)).ToList();
                    double lo = inside.Min(), hi = inside.Max();
                    var box = plot.Add.Rectangle(x - boxHalf, x + boxHalf, fences.Q1, fences.Q3);
                    box.FillStyle.Color = color.WithAlpha(0.18);
                    box.LineStyle.Color = color;
                    box.LineStyle.Width = 1.5f;
                    var median = plot.Add.Line(x - boxHalf, fences.Median, x + boxHalf, fences.Median);
                    median.Color = color;
                    median.LineWidth = 2.5f;
                    foreach (var (from, to) in new[] { (fences.Q1, lo), (fences.Q3, hi) })
                    {
                        var whisker = plot.Add.Line(x, from, x, to);
                        whisker.Color = color;
                        whisker.LineWidth = 1.5f;
                        var cap = plot.Add.Line(x - boxHalf * 0.5, to, x + boxHalf * 0.5, to);
                        cap.Color = color;
                        cap.LineWidth = 1.5f;
                    }
                    points.Add((x, fences.Median, L.F("{0}: median {1}, quartiles {2}–{3}, ", where, f(fences.Median), f(fences.Q1), f(fences.Q3)) +
                        L.F("fences {0}–{1}, n = {2}", f(fences.Lower), f(fences.Upper), runs.Count)));
                }

                // The realizations, spread evenly across the box so equal values stay visible.
                for (int k = 0; k < runs.Count; k++)
                {
                    var run = runs[k];
                    double v = results.Values[run.Id][metric];
                    bool outlier = results.Outliers[run.Id][metric] == true;
                    double jitter = outlier || runs.Count < 2 ? 0 : (k / (runs.Count - 1.0) - 0.5) * boxHalf * 1.2;
                    var dot = plot.Add.Marker(x + jitter, v, outlier ? MarkerShape.OpenCircle : MarkerShape.FilledCircle,
                        outlier ? 12 : 6, color);
                    if (outlier) dot.MarkerStyle.LineWidth = 2.5f;
                    else
                    {
                        dot.MarkerStyle.OutlineColor = theme.Surface;
                        dot.MarkerStyle.OutlineWidth = 1;
                    }
                    points.Add((x + jitter, v, $"{run.Id}: {f(v)}" + (outlier ? L.T(" — outside Tukey's fences (outlier)") : "")));
                }
            }
            if (!single) legend.Add(new LegendEntry($"{layout.RowHeader} = {layout.RowLabels[s]}", color));
        }

        var xs = Enumerable.Range(1, count).Select(i => (double)i).ToArray();
        plot.Axes.Bottom.TickGenerator = new ScottPlot.TickGenerators.NumericManual(xs, labels.ToArray());
        plot.XLabel(xAxis?.Key ?? layout.RowHeader);
        plot.YLabel(L.T(m.Title));
        plot.Axes.SetLimitsX(0.5, count + 0.5);

        return new ChartContent(c =>
        {
            if (points.Count == 0) return null;
            var limits = plot.Axes.GetLimits();
            var nearest = points.MinBy(p => Math.Pow((p.X - c.X) / limits.HorizontalSpan, 2) + Math.Pow((p.Y - c.Y) / limits.VerticalSpan, 2));
            return Math.Abs(nearest.X - c.X) < limits.HorizontalSpan * 0.03 && Math.Abs(nearest.Y - c.Y) < limits.VerticalSpan * 0.06
                ? nearest.Text : null;
        }, legend);
    }
}
