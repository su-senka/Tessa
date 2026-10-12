using System.Globalization;
using System.Text;
using Tessa.Infra;

namespace Tessa.Analysis;

// Per-run labels joined onto every exported row, e.g. a study's realization number or
// outlier flag. The first CSV column is the run name; the others become columns.
public sealed class RunLabels
{
    public IReadOnlyList<string> Columns { get; }
    private readonly Dictionary<string, string[]> _rows;

    private RunLabels(IReadOnlyList<string> columns, Dictionary<string, string[]> rows)
    {
        Columns = columns;
        _rows = rows;
    }

    public static RunLabels None { get; } = new([], []);

    // Plain comma-separated values (no quoting), header row first.
    public static RunLabels Load(string path)
    {
        var lines = File.ReadAllLines(path).Where(l => l.Trim().Length > 0).ToList();
        if (lines.Count == 0) throw new FormatException($"{path} is empty.");
        var header = lines[0].Split(',').Select(h => h.Trim()).ToArray();
        var rows = new Dictionary<string, string[]>(StringComparer.Ordinal);
        foreach (var line in lines.Skip(1))
        {
            var values = line.Split(',').Select(v => v.Trim()).ToArray();
            if (values.Length != header.Length)
                throw new FormatException($"{path}: '{line}' has {values.Length} values, the header has {header.Length}.");
            rows[values[0]] = values[1..];
        }
        return new RunLabels(header[1..], rows);
    }

    public IReadOnlyList<string> For(string run) =>
        _rows.TryGetValue(run, out var values) ? values : Enumerable.Repeat("", Columns.Count).ToArray();
}

// The analysis tables of the thesis (formerly produced by Python scripts in uni/data):
//   runs.csv        one row per run, with VL_from_results (twinned volume fraction)
//   cells.csv       one row per grain
//   lamellae.csv    one row per lamella, with positions normalised by the Feret length
//   cells_local.csv local descriptors per grain (threshold margin, orientation, strain)
// Only inner grains are exported unless includeAllCells is set. Numbers and booleans are
// written as Python writes them, so the files match the earlier ones.
public static class TableExport
{
    public static IReadOnlyList<string> Write(
        IReadOnlyList<RunData> runs, string outputDirectory, RunLabels? labels = null, bool includeAllCells = false)
    {
        labels ??= RunLabels.None;
        string[] runColumns = ["run", "eps", "kappa", "seed", .. labels.Columns];

        var runsCsv = new CsvBuilder([.. runColumns, "n_cells", "n_twinned", "n_lamellae", "VL_from_results"]);
        var cellsCsv = new CsvBuilder([.. runColumns, "cid", "is_inner", "rho", "volume", "volume_fraction",
            "twinning_propensity", "n_lamellae"]);
        var lamellaeCsv = new CsvBuilder([.. runColumns, "cid", "is_inner", "rho", "k", "center", "width", "volume",
            "center_norm", "width_norm"]);
        var localCsv = new CsvBuilder([.. runColumns, "cid", "is_inner", "volume", "volume_fraction",
            "twinning_propensity", "twinning_threshold", "prop_margin", "ori1", "ori2", "ori3",
            "exx", "eyy", "ezz", "exy", "eyz", "ezx"]);

        foreach (var run in runs)
        {
            object?[] meta = [run.Name, run.MacroscopicStrain, run.Kappa, run.Seed, .. labels.For(run.Name)];
            var cells = run.Cells.Where(c => includeAllCells || c.IsInner).ToList();

            runsCsv.Add([.. meta, cells.Count, cells.Count(c => c.Lamellae.Count > 0),
                cells.Sum(c => c.Lamellae.Count), Statistics.LamellaVolumeFraction(cells)]);

            foreach (var c in cells)
            {
                cellsCsv.Add([.. meta, c.Cid, c.IsInner, c.Rho, c.Volume, c.VolumeFraction,
                    c.TwinningPropensity, c.Lamellae.Count]);

                for (int k = 0; k < c.Lamellae.Count; k++)
                {
                    var l = c.Lamellae[k];
                    lamellaeCsv.Add([.. meta, c.Cid, c.IsInner, c.Rho, k + 1, l.Center, l.Width, l.Volume,
                        (l.Center - c.A) / c.Rho, l.Width / c.Rho]);
                }

                var o = c.Orientation;
                var e = c.TwinningStrain;
                localCsv.Add([.. meta, c.Cid, c.IsInner, c.Volume, c.VolumeFraction, c.TwinningPropensity,
                    c.TwinningThreshold, c.TwinningPropensity - c.TwinningThreshold,
                    o.ElementAtOrDefault(0), o.ElementAtOrDefault(1), o.ElementAtOrDefault(2),
                    e.GetValueOrDefault("xx"), e.GetValueOrDefault("yy"), e.GetValueOrDefault("zz"),
                    e.GetValueOrDefault("xy"), e.GetValueOrDefault("yz"), e.GetValueOrDefault("zx")]);
            }
        }

        Directory.CreateDirectory(outputDirectory);
        return
        [
            runsCsv.Save(Path.Combine(outputDirectory, "runs.csv")),
            cellsCsv.Save(Path.Combine(outputDirectory, "cells.csv")),
            lamellaeCsv.Save(Path.Combine(outputDirectory, "lamellae.csv")),
            localCsv.Save(Path.Combine(outputDirectory, "cells_local.csv")),
        ];
    }

    private sealed class CsvBuilder(string[] header)
    {
        private readonly StringBuilder _sb = new StringBuilder().AppendJoin(',', header).Append("\r\n");

        // Python's csv module ends rows with \r\n; values as str() would print them.
        public void Add(object?[] values) => _sb.AppendJoin(',', values.Select(Format)).Append("\r\n");

        public string Save(string path) => Filesystem.WriteText(path, _sb.ToString());

        private static string Format(object? value) => value switch
        {
            null => "",
            bool b => b ? "True" : "False",
            double d => PythonFloat.Repr(d),
            int i => i.ToString(CultureInfo.InvariantCulture),
            string s => s,
            _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? "",
        };
    }
}
