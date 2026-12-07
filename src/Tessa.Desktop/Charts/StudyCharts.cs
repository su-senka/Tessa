using System.Globalization;
using System.Text.Json;
using ScottPlot;
using Tessa.Studies;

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
                    ? $"{where}: mean {f(summary.Mean)} (SD {f(summary.StandardDeviation)}), 95% CI ({f(summary.Low)}, {f(summary.High)}), n = {summary.N}"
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

        plot.XLabel(xAxis?.Key ?? "grid point");
        plot.YLabel(m.Title);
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
}
