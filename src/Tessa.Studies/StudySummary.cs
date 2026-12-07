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

    public static IReadOnlyList<string> Write(StudyPlan plan)
    {
        var d = plan.Definition;
        var values = new Dictionary<string, double[]>();
        var status = new Dictionary<string, string>();
        foreach (var run in plan.Runs)
        {
            var dir = StudyRunner.RunDirectory(d, run);
            var results = Path.Combine(dir, "artifacts", "results.json");
            if (StudyRunner.StateOf(d, run) != StudyRunState.Done || !File.Exists(results))
            {
                status[run.Id] = Directory.Exists(dir) ? "incomplete" : "pending";
                continue;
            }
            var data = RunData.Load(results, run.Id);
            var manifest = data.Manifest ?? new JsonObject();
            values[run.Id] = Metrics.Select(m => m.Value(data, manifest)).ToArray();
            status[run.Id] = "done";
        }
        // Failed runs recorded by the runner.
        if (StudyRunner.ReadManifest(d)?["runs"] is JsonArray recorded)
            foreach (var entry in recorded.OfType<JsonObject>())
                if (entry["id"]?.GetValue<string>() is { } id && status.TryGetValue(id, out var s) && s != "done" &&
                    entry["status"]?.GetValue<string>() == "failed")
                    status[id] = "failed";

        var files = new List<string>
        {
            Filesystem.WriteText(Path.Combine(d.Directory, RunsCsv), RunsTable(plan, values, status)),
            Filesystem.WriteText(Path.Combine(d.Directory, SummaryCsv), SummaryTable(plan, values)),
            Filesystem.WriteText(Path.Combine(d.Directory, SummaryMd), Markdown(plan, values)),
        };
        return files;
    }

    private static string F(double v) => double.IsNaN(v) ? "" : v.ToString("R", CultureInfo.InvariantCulture);

    // CSV field: quoted when it holds a comma or quote (R's read.csv reads both).
    private static string Field(string text) =>
        text.Contains(',') || text.Contains('"') ? "\"" + text.Replace("\"", "\"\"") + "\"" : text;

    private static IEnumerable<string> GridColumns(StudyDefinition d) => d.Grid.Select(a => ColumnName(a.Key));

    // Column names usable in `tessa fit` formulas (model.x → model_x).
    internal static string ColumnName(string key) => key.Replace('.', '_');

    private static string RunsTable(StudyPlan plan, Dictionary<string, double[]> values, Dictionary<string, string> status)
    {
        var d = plan.Definition;
        var sb = new StringBuilder();
        sb.AppendJoin(',', ["run", "point", "realization", .. GridColumns(d), "seed", "status", .. Metrics.Select(m => m.Column)])
            .Append('\n');
        foreach (var run in plan.Runs)
        {
            var row = new List<string> { run.Id, Str(run.Point + 1), Str(run.Realization + 1) };
            row.AddRange(run.Values.Select(v => Field(StudyDefinition.Display(v))));
            row.Add(Str(run.Seeds.Run));
            row.Add(status[run.Id]);
            row.AddRange(values.TryGetValue(run.Id, out var v) ? v.Select(F) : Metrics.Select(_ => ""));
            sb.AppendJoin(',', row).Append('\n');
        }
        return sb.ToString();
    }

    private static string Str(int i) => i.ToString(CultureInfo.InvariantCulture);

    // Per grid point and metric, over its done runs.
    private static Dictionary<(int Point, int Metric), MeanSummary> Summaries(StudyPlan plan, Dictionary<string, double[]> values)
    {
        var result = new Dictionary<(int, int), MeanSummary>();
        foreach (var group in plan.Runs.GroupBy(r => r.Point))
            for (int m = 0; m < Metrics.Count; m++)
                result[(group.Key, m)] = Statistics.Summarize(group
                    .Where(r => values.ContainsKey(r.Id))
                    .Select(r => values[r.Id][m]));
        return result;
    }

    private static string SummaryTable(StudyPlan plan, Dictionary<string, double[]> values)
    {
        var d = plan.Definition;
        var summaries = Summaries(plan, values);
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

    private static string Markdown(StudyPlan plan, Dictionary<string, double[]> values)
    {
        var d = plan.Definition;
        var summaries = Summaries(plan, values);
        var points = d.Points();
        int done = values.Count;
        var sb = new StringBuilder();
        sb.Append("# Study ").Append(d.Name).Append("\n\n");
        sb.Append(CultureInfo.InvariantCulture,
            $"{done} of {plan.Runs.Count} runs done ({points.Count} grid points × {d.Realizations} realizations, " +
            $"study seed {plan.Seed}). Each cell: mean (SD) over the realizations, then the 95% confidence " +
            $"interval for the mean from Student's t with n − 1 degrees of freedom.\n");

        // Rows: the combinations of all keys but the last; columns: the last key's values. A
        // single key goes down the rows.
        var columnAxis = d.Grid.Count >= 2 ? d.Grid[^1] : null;
        int columns = columnAxis?.Values.Count ?? 1;
        int rows = points.Count / columns;
        var rowAxes = columnAxis is null ? d.Grid.ToList() : d.Grid.Take(d.Grid.Count - 1).ToList();

        for (int m = 0; m < Metrics.Count; m++)
        {
            var metric = Metrics[m];
            sb.Append("\n## ").Append(metric.Title).Append("\n\n");
            var header = rowAxes.Count > 0 ? string.Join(", ", rowAxes.Select(a => a.Key)) : "runs";
            var cols = columnAxis is null ? ["mean (SD), 95% CI"] : columnAxis.Values.Select(v => $"{columnAxis.Key} = {StudyDefinition.Display(v)}").ToList();
            sb.Append("| ").Append(header).Append(" | ").AppendJoin(" | ", cols).Append(" |\n");
            sb.Append("|---|").Append(string.Concat(Enumerable.Repeat("---|", cols.Count))).Append('\n');
            for (int r = 0; r < rows; r++)
            {
                var label = rowAxes.Count > 0
                    ? string.Join(", ", points[r * columns].Take(rowAxes.Count).Select(StudyDefinition.Display))
                    : "all";
                sb.Append("| ").Append(label);
                for (int c = 0; c < columns; c++)
                    sb.Append(" | ").Append(Cell(summaries[(r * columns + c, m)], metric.Digits));
                sb.Append(" |\n");
            }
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
