using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Tessa.Analysis;
using Tessa.Infra;

namespace Tessa.Studies;

// One quantity summarized per grid point.
public sealed record StudyMetric(string Column, string Title, Func<RunData, JsonNode, double> Value, int Digits);

// The study's tables, from its finished runs:
//   study.csv    one row per planned run: grid values, realization, seed, status and the
//                run's quantities (empty for runs that aren't done)
//   summary.csv  one row per grid point and quantity: n, mean, sd and the 95% t interval
//   summary.md   the paper's layout: one table per quantity, the last grid key across,
//                the other keys down, cells "mean (SD)" over "(CI low, CI high)"
// Quantities are over the inner grains, as in the thesis tables (VL_from_results).
public static class StudySummary
{
    public const string RunsCsv = "study.csv";
    public const string SummaryCsv = "summary.csv";
    public const string SummaryMd = "summary.md";

    public static readonly string OutlierRule = string.Create(CultureInfo.InvariantCulture,
        $"A run is an outlier in a quantity when its value lies outside Tukey's fences of its grid point, " +
        $"[Q1 − {TukeyFences.K}·IQR, Q3 + {TukeyFences.K}·IQR], with R's default quartiles (type 7); " +
        $"grid points with fewer than {TukeyFences.MinCount} finished runs have no fences.");

    public static readonly IReadOnlyList<StudyMetric> Metrics =
    [
        new("vl", "Twinned volume fraction V_L (inner grains)",
            (run, _) => Statistics.LamellaVolumeFraction(run.Cells.Where(c => c.IsInner).ToList()), 4),
        new("twinned_share", "Share of inner grains with lamellae",
            (run, _) => Share(run.Cells.Count(c => c.IsInner && c.Lamellae.Count > 0), run.Cells.Count(c => c.IsInner)), 4),
        new("lamellae_per_twinned", "Lamellae per twinned inner grain",
            (run, _) => Share(run.Cells.Where(c => c.IsInner).Sum(c => c.Lamellae.Count),
                run.Cells.Count(c => c.IsInner && c.Lamellae.Count > 0)), 3),
        new("cube_fraction", "Twinned volume fraction of the cube (exact geometry)",
            (_, manifest) => Number(manifest["fraction_check"]?["cube"]?["exact_fraction"]), 4),
    ];

    private static double Share(int part, int whole) => whole == 0 ? double.NaN : (double)part / whole;

    private static double Number(JsonNode? node) =>
        node is JsonValue v && v.TryGetValue(out double d) ? d : double.NaN;

    // Reads the finished runs of a study and summarizes them per grid point.
    public static StudyResults Compute(StudyPlan plan)
    {
        var d = plan.Definition;
        var values = new Dictionary<string, double[]>();
        var states = StudyRunner.States(plan);
        var status = new Dictionary<string, string>();
        foreach (var run in plan.Runs)
        {
            var (state, _) = states[run.Id];
            var results = Path.Combine(StudyRunner.RunDirectory(d, run), "artifacts", "results.json");
            if (state == StudyRunState.Done && File.Exists(results))
            {
                var data = RunData.Load(results, run.Id);
                var manifest = data.Manifest ?? new JsonObject();
                values[run.Id] = Metrics.Select(m => m.Value(data, manifest)).ToArray();
                status[run.Id] = "done";
            }
            else status[run.Id] = state == StudyRunState.Failed ? "failed"
                : Directory.Exists(StudyRunner.RunDirectory(d, run)) ? "incomplete" : "pending";
        }
        var summaries = new Dictionary<(int, int), MeanSummary>();
        var fences = new Dictionary<(int, int), TukeyFences?>();
        var outliers = values.ToDictionary(kv => kv.Key, _ => new bool?[Metrics.Count]);
        foreach (var group in plan.Runs.GroupBy(r => r.Point))
        {
            var done = group.Where(r => values.ContainsKey(r.Id)).ToList();
            for (int m = 0; m < Metrics.Count; m++)
            {
                summaries[(group.Key, m)] = Statistics.Summarize(done.Select(r => values[r.Id][m]));
                var f = TukeyFences.Of(done.Select(r => values[r.Id][m]));
                fences[(group.Key, m)] = f;
                if (f is not null)
                    foreach (var run in done)
                        outliers[run.Id][m] = f.IsOutlier(values[run.Id][m]);
            }
        }
        return new StudyResults(plan, values, status, summaries, fences, outliers);
    }

    public static IReadOnlyList<string> Write(StudyPlan plan) => Write(Compute(plan));

    public static IReadOnlyList<string> Write(StudyResults results)
    {
        var d = results.Plan.Definition;
        return
        [
            Filesystem.WriteText(Path.Combine(d.Directory, RunsCsv), RunsTable(results)),
            Filesystem.WriteText(Path.Combine(d.Directory, SummaryCsv), SummaryTable(results)),
            Filesystem.WriteText(Path.Combine(d.Directory, SummaryMd), Markdown(results)),
        ];
    }

    private static string F(double v) => double.IsNaN(v) ? "" : v.ToString("R", CultureInfo.InvariantCulture);

    // CSV field: quoted when it holds a comma or quote (R's read.csv reads both).
    private static string Field(string text) =>
        text.Contains(',') || text.Contains('"') ? "\"" + text.Replace("\"", "\"\"") + "\"" : text;

    private static IEnumerable<string> GridColumns(StudyDefinition d) => d.Grid.Select(a => ColumnName(a.Key));

    // Column names usable in `tessa fit` formulas (model.x → model_x).
    public static string ColumnName(string key) => key.Replace('.', '_');

    private static string RunsTable(StudyResults results)
    {
        var (plan, values, status) = (results.Plan, results.Values, results.Status);
        var d = plan.Definition;
        var sb = new StringBuilder();
        sb.AppendJoin(',', ["run", "point", "realization", .. GridColumns(d), "seed", "status", .. Metrics.Select(m => m.Column),
                .. Metrics.Select(m => m.Column + "_outlier")])
            .Append('\n');
        foreach (var run in plan.Runs)
        {
            var row = new List<string> { run.Id, Str(run.Point + 1), Str(run.Realization + 1) };
            row.AddRange(run.Values.Select(v => Field(StudyDefinition.Display(v))));
            row.Add(Str(run.Seeds.Run));
            row.Add(status[run.Id]);
            row.AddRange(values.TryGetValue(run.Id, out var v) ? v.Select(F) : Metrics.Select(_ => ""));
            row.AddRange(results.Outliers.TryGetValue(run.Id, out var o)
                ? o.Select(flag => flag switch { true => "1", false => "0", null => "" })
                : Metrics.Select(_ => ""));
            sb.AppendJoin(',', row).Append('\n');
        }
        return sb.ToString();
    }

    private static string Str(int i) => i.ToString(CultureInfo.InvariantCulture);

    private static string SummaryTable(StudyResults results)
    {
        var d = results.Plan.Definition;
        var summaries = results.Summaries;
        var points = d.Points();
        var sb = new StringBuilder();
        sb.AppendJoin(',', ["point", .. GridColumns(d), "quantity", "n", "mean", "sd", "ci_low", "ci_high"]).Append('\n');
        for (int p = 0; p < points.Count; p++)
            for (int m = 0; m < Metrics.Count; m++)
            {
                var s = summaries[(p, m)];
                sb.AppendJoin(',', [Str(p + 1), .. points[p].Select(v => Field(StudyDefinition.Display(v))), Metrics[m].Column,
                    Str(s.N), F(s.Mean), F(s.StandardDeviation), F(s.Low), F(s.High)]).Append('\n');
            }
        return sb.ToString();
    }

    private static string Markdown(StudyResults results)
    {
        var plan = results.Plan;
        var d = plan.Definition;
        var layout = SummaryLayout.Of(d);
        var sb = new StringBuilder();
        sb.Append("# Study ").Append(d.Name).Append("\n\n");
        sb.Append(CultureInfo.InvariantCulture,
            $"{results.Values.Count} of {plan.Runs.Count} runs done ({plan.PointCount} grid points × {d.Realizations} realizations, " +
            $"study seed {plan.Seed}). Each cell: mean (SD) over the realizations, then the 95% confidence " +
            $"interval for the mean from Student's t with n − 1 degrees of freedom.\n");

        for (int m = 0; m < Metrics.Count; m++)
        {
            var metric = Metrics[m];
            sb.Append("\n## ").Append(metric.Title).Append("\n\n");
            sb.Append("| ").Append(layout.RowHeader).Append(" | ").AppendJoin(" | ", layout.ColumnLabels).Append(" |\n");
            sb.Append("|---|").Append(string.Concat(Enumerable.Repeat("---|", layout.Columns))).Append('\n');
            for (int r = 0; r < layout.Rows; r++)
            {
                sb.Append("| ").Append(layout.RowLabels[r]);
                for (int c = 0; c < layout.Columns; c++)
                    sb.Append(" | ").Append(Cell(results.Summaries[(layout.Point(r, c), m)], metric.Digits));
                sb.Append(" |\n");
            }
        }

        sb.Append("\n## Outliers\n\n").Append(OutlierRule).Append("\n\n");
        var flagged = plan.Runs.Where(r => results.Outliers.TryGetValue(r.Id, out var o) && o.Any(x => x == true)).ToList();
        if (flagged.Count == 0) sb.Append("None.\n");
        foreach (var run in flagged)
        {
            var o = results.Outliers[run.Id];
            var which = Metrics.Select((m, i) => (m, i)).Where(t => o[t.i] == true)
                .Select(t => $"{t.m.Column} = {results.Values[run.Id][t.i].ToString("F" + t.m.Digits.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture)}");
            sb.Append("- ").Append(run.Id).Append(": ").AppendJoin(", ", which).Append('\n');
        }
        return sb.ToString();
    }

    internal static string Cell(MeanSummary s, int digits)
    {
        string N(double v) => double.IsNaN(v) ? "–" : v.ToString("F" + digits.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
        if (s.N == 0) return "–";
        if (s.N == 1) return N(s.Mean) + " (n = 1)";
        return $"{N(s.Mean)} ({N(s.StandardDeviation)})<br>({N(s.Low)}, {N(s.High)})";
    }
}

// The finished runs' quantities (by run id), every run's status, the summary and Tukey's
// fences per (grid point, metric index), and the outlier flags per run and metric.
public sealed record StudyResults(
    StudyPlan Plan,
    IReadOnlyDictionary<string, double[]> Values,
    IReadOnlyDictionary<string, string> Status,
    IReadOnlyDictionary<(int Point, int Metric), MeanSummary> Summaries,
    IReadOnlyDictionary<(int Point, int Metric), TukeyFences?> Fences,
    // Per run and metric: true or false, or null when its grid point has no fences.
    IReadOnlyDictionary<string, bool?[]> Outliers);

// The paper's table layout: the combinations of all grid keys but the last down, the last
// key's values across (a single key goes down, with one column).
public sealed record SummaryLayout(
    string RowHeader, IReadOnlyList<string> RowLabels, IReadOnlyList<string> ColumnLabels, GridAxis? ColumnAxis)
{
    public int Rows => RowLabels.Count;
    public int Columns => ColumnLabels.Count;
    public int Point(int row, int column) => row * Columns + column;

    public static SummaryLayout Of(StudyDefinition d)
    {
        var points = d.Points();
        var columnAxis = d.Grid.Count >= 2 ? d.Grid[^1] : null;
        int columns = columnAxis?.Values.Count ?? 1;
        var rowAxes = columnAxis is null ? d.Grid.ToList() : d.Grid.Take(d.Grid.Count - 1).ToList();
        var rowLabels = Enumerable.Range(0, points.Count / columns)
            .Select(r => rowAxes.Count > 0
                ? string.Join(", ", points[r * columns].Take(rowAxes.Count).Select(StudyDefinition.Display))
                : "all")
            .ToList();
        var columnLabels = columnAxis is null
            ? ["mean (SD), 95% CI"]
            : columnAxis.Values.Select(v => $"{columnAxis.Key} = {StudyDefinition.Display(v)}").ToList();
        return new SummaryLayout(rowAxes.Count > 0 ? string.Join(", ", rowAxes.Select(a => a.Key)) : "runs",
            rowLabels, columnLabels, columnAxis);
    }
}
