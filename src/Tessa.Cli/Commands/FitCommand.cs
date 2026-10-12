using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Tessa.Analysis;
using Tessa.Infra;

namespace Tessa.Cli.Commands;

// Port of the regressions in uni/article/linreg.R: fits an R-style formula by least
// squares and prints R's summary; optionally compares with a nested model (anova) and
// writes predictions on an expand.grid-style grid.
internal static class FitCommand
{
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    internal static int Handle(string[] args)
    {
        var flags = ArgParser.Parse(args);
        if (ArgParser.HasFlag(flags, "--help"))
        {
            PrintHelp();
            return 0;
        }

        var dataPath = ArgParser.GetString(flags, "--data");
        var formula = ArgParser.GetString(flags, "--formula");
        if (dataPath is null || formula is null)
        {
            Console.Error.WriteLine("ERROR: --data and --formula are required.");
            PrintHelp();
            return 2;
        }

        try
        {
            var data = DataTable.LoadCsv(dataPath);
            var model = LinearModel.Fit(formula, data);
            Console.WriteLine(model.Summary());

            AnovaComparison? comparison = null;
            if (ArgParser.GetString(flags, "--compare") is { } reducedFormula)
            {
                comparison = LinearModel.Compare(LinearModel.Fit(reducedFormula, data), model);
                Console.WriteLine(comparison);
            }

            if (ArgParser.GetString(flags, "--json") is { } jsonPath)
                Filesystem.WriteText(jsonPath, ToJson(model, comparison).ToJsonString(Indented) + "\n");

            if (ArgParser.GetString(flags, "--plot") is { } plotPrefix)
            {
                Console.WriteLine($"Wrote {Tessa.Plotting.Figures.RegressionDiagnostics(model, plotPrefix + "-diagnostics.png")}");
                if (ArgParser.GetString(flags, "--curve") is { } curve)
                {
                    var (variable, range) = (curve.Split('=')[0], curve.Split('=')[1].Split(':'));
                    var group = model.Formula.Terms.SelectMany(t => t).FirstOrDefault(data.IsCategorical);
                    Console.WriteLine("Wrote " + Tessa.Plotting.Figures.RegressionCurves(model, data, variable, group,
                        double.Parse(range[0], CultureInfo.InvariantCulture), double.Parse(range[1], CultureInfo.InvariantCulture),
                        plotPrefix + "-curves.png"));
                }
            }

            if (ArgParser.GetString(flags, "--grid") is { } grid)
            {
                var gridOut = ArgParser.GetString(flags, "--grid-out")
                    ?? throw new ArgumentException("--grid needs --grid-out <path>.");
                var table = ExpandGrid(grid, data);
                var predictions = model.Predict(table);
                var sb = new StringBuilder().AppendJoin(',', [.. table.Columns, model.Formula.Response]).Append('\n');
                for (int i = 0; i < table.RowCount; i++)
                {
                    sb.AppendJoin(',', table.Columns.Select(c => R(table.Numeric(c)[i])))
                      .Append(',').Append(R(predictions[i])).Append('\n');
                }
                Filesystem.WriteText(gridOut, sb.ToString());
                Console.WriteLine($"Wrote {table.RowCount} predictions to {Path.GetFullPath(gridOut)}");

                if (ArgParser.GetString(flags, "--plot") is { } heatmapPrefix && table.Columns.Count == 2)
                {
                    var (xName, yName) = (table.Columns[0], table.Columns[1]);
                    var xs = table.Numeric(xName).Distinct().ToArray();
                    var ys = table.Numeric(yName).Distinct().ToArray();
                    Console.WriteLine("Wrote " + Tessa.Plotting.Figures.RegressionHeatmap(xs, ys, (x, y) =>
                        model.Predict(new DataTable(new Dictionary<string, double[]> { [xName] = [x], [yName] = [y] }))[0],
                        xName, yName, model.Formula.Response, heatmapPrefix + "-grid.png"));
                }
            }
            return 0;
        }
        catch (Exception ex) when (ex is FormatException or ArgumentException or KeyNotFoundException
                                       or NotSupportedException or IOException)
        {
            Console.Error.WriteLine($"ERROR: {ex.Message}");
            return 2;
        }
    }

    // "epsilon=0.05:0.2:100,kappa=0:30:100" (an empty range "epsilon=::100" uses the data's
    // min and max, as linreg.R does), crossed like R's expand.grid (first variable fastest).
    internal static DataTable ExpandGrid(string spec, DataTable data)
    {
        var axes = spec.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(part =>
            {
                var (name, range) = (part.Split('=')[0].Trim(), part.Split('=')[1].Split(':'));
                double lo = range[0].Length > 0 ? double.Parse(range[0], CultureInfo.InvariantCulture) : data.Numeric(name).Min();
                double hi = range[1].Length > 0 ? double.Parse(range[1], CultureInfo.InvariantCulture) : data.Numeric(name).Max();
                int n = int.Parse(range[2], CultureInfo.InvariantCulture);
                // R's seq(from, to, length.out = n)
                var values = Enumerable.Range(0, n).Select(i => n == 1 ? lo : lo + i * ((hi - lo) / (n - 1))).ToArray();
                if (n > 1) values[^1] = hi;
                return (name, values);
            })
            .ToList();

        int total = axes.Aggregate(1, (acc, a) => acc * a.values.Length);
        var columns = axes.ToDictionary(a => a.name, _ => new double[total]);
        for (int row = 0; row < total; row++)
        {
            int stride = 1;
            foreach (var (name, values) in axes)
            {
                columns[name][row] = values[row / stride % values.Length];
                stride *= values.Length;
            }
        }
        return new DataTable(columns);
    }

    private static JsonObject ToJson(LinearModel model, AnovaComparison? comparison)
    {
        var json = new JsonObject
        {
            ["formula"] = model.Formula.Text,
            ["observations"] = model.Observations,
            ["coefficients"] = new JsonArray(model.Coefficients.Select(c => (JsonNode)new JsonObject
            {
                ["name"] = c.Name,
                ["estimate"] = c.Estimate,
                ["std_error"] = c.StdError,
                ["t_value"] = c.TValue,
                ["p_value"] = c.PValue,
            }).ToArray()),
            ["residual_std_error"] = model.ResidualStdError,
            ["residual_df"] = model.ResidualDf,
            ["r_squared"] = model.RSquared,
            ["adj_r_squared"] = model.AdjustedRSquared,
            ["f_statistic"] = model.FStatistic,
            ["f_df"] = new JsonArray(model.FNumeratorDf, model.ResidualDf),
            ["f_p_value"] = model.FPValue,
        };
        if (comparison is not null)
        {
            json["anova"] = new JsonObject
            {
                ["reduced"] = comparison.Reduced.Formula.Text,
                ["df"] = comparison.Df,
                ["sum_of_squares"] = comparison.SumOfSquares,
                ["f"] = comparison.F,
                ["p_value"] = comparison.PValue,
            };
        }
        return json;
    }

    private static string R(double v) => v.ToString("R", CultureInfo.InvariantCulture);

    private static void PrintHelp()
    {
        Console.WriteLine("Usage: tessa fit --data <csv> --formula \"y ~ terms\" [options]");
        Console.WriteLine();
        Console.WriteLine("Least-squares fit of an R-style formula, printed like R's summary(lm(...)).");
        Console.WriteLine("Terms: '0 +' for no intercept, a:b interactions, I(expr) with + - * / ^, categorical columns.");
        Console.WriteLine();
        Console.WriteLine("Options:");
        Console.WriteLine("  --compare \"y ~ …\"       F-test against a nested (reduced) model, like anova(reduced, full).");
        Console.WriteLine("  --json <path>          Write coefficients and statistics as JSON.");
        Console.WriteLine("  --grid \"x=lo:hi:n,…\"   Predict on a grid (empty lo/hi: data range), with --grid-out <csv>.");
        Console.WriteLine("  --plot <prefix>        Diagnostics (QQ, residuals vs fitted) and, with a 2-variable --grid, a heatmap.");
        Console.WriteLine("  --curve \"x=lo:hi\"      With --plot: data and fitted curves against x, per categorical level.");
    }
}
