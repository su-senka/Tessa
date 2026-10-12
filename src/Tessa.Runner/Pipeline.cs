using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Tessa.Config;
using Tessa.Crystallography;
using Tessa.Infra;
using Tessa.Solver;
using Tessa.Voronoi;

namespace Tessa.Runner;

public static class Pipeline
{
    // Number of volume-function samples per cell the model uses. voro++ produces
    // FeretGeometry.DefaultSamples + 1 = 101 values (k = 0..100); like the original code
    // (FERET_PARTITION_NUMBER), the model keeps the first 100, so a cell's "volume" is the
    // sample at k = 99.
    private const int FeretPartitionNumber = 100;

    private static readonly JsonSerializerOptions IndentedJson = new() { WriteIndented = true };

    public static Dictionary<string, string> RunPipeline(
        AppConfig config,
        RunWorkspace workspace,
        ILogger logger,
        string projectRoot,
        Xoshiro256StarStar rng,
        int effectiveSeed,
        ITessellationProvider? tessellationProvider = null)
    {
        tessellationProvider ??= NeperTessellationProvider.Create();

        RunnerLog.PipelineStarting(logger);

        var dataDir = Path.Combine(workspace.ArtifactsDir, "data");
        Directory.CreateDirectory(dataDir);

        var (generators, radii) = ReadTessellation(config.TessellationPath);
        var innerCells = ReadInnerCells(config.InnerCellsPath);
        var orientations = ReadOrientation(config.OrientationSamplePath);

        if (orientations.Count < generators.Count)
            throw new InvalidOperationException(
                "Orientation sample has fewer rows than tessellation cells");

        var twinning = TwinningService.GenerateTwinParameters(
            config.MacroscopicStrain,
            orientations,
            config.Strain,
            msg => RunnerLog.Stage(logger, msg));

        WriteIndexedRows(
            Path.Combine(dataDir, "normals"),
            twinning.Normals);
        WriteIndexedRows(
            Path.Combine(dataDir, "volume_fractions"),
            twinning.VolumeFractions.Select(v => (IReadOnlyList<double>)new[] { v }).ToList());
        WriteIndexedRows(
            Path.Combine(dataDir, "propensities"),
            twinning.Propensities.Select(v => (IReadOnlyList<double>)new[] { v }).ToList());

        // Feret intervals and volume functions along each grain's twinning normal (voro++).
        // The model has always used these values rounded to 6 significant digits, as written
        // by the former Feret tool; the files below are byte-identical to its output.
        var feret = FeretGeometry
            .Compute(generators, radii, twinning.Normals)
            .RoundedToLegacyPrecision();
        Filesystem.WriteText(Path.Combine(dataDir, "feret"), LegacyText.FormatIntervals(feret));
        Filesystem.WriteText(Path.Combine(dataDir, "volume_function"), LegacyText.FormatVolumeFunctions(feret));

        var aValues = feret.A;
        var bValues = feret.B;
        var volumeFunctions = feret.VolumeFunctions!
            .Select(row => row[..FeretPartitionNumber])
            .ToList();

        var cells = BuildCells(
            config, generators, radii, innerCells, orientations, twinning,
            aValues, bValues, volumeFunctions);

        var solver = SolverFactory.Build(config.SolverBackend);
        // Decision #3: always pass real cells to both backends (fixes Python annealing no-op bug).
        var solverResult = solver.Solve(new SolverRequest
        {
            Config = config,
            Workspace = workspace,
            ProjectRoot = projectRoot,
            Rng = rng,
            Cells = cells,
        });
        var backendLabel = solverResult.Backend.ToString().ToLowerInvariant();
        RunnerLog.SolverSelected(logger, backendLabel);

        var resultsJson = JsonSerializer.Serialize(
            CellsToSerializable(cells),
            IndentedJson) + "\n";
        var resultsPath = Filesystem.WriteText(
            Path.Combine(workspace.ArtifactsDir, "results.json"),
            resultsJson);

        var resultTessPrefix = Path.Combine(workspace.ArtifactsDir, "result");
        var auxiliaryTessPrefix = Path.Combine(workspace.ArtifactsDir, "auxiliary");

        // Decision #5: Neper failures surface as exceptions — no silent placeholder fallback.
        tessellationProvider.Generate(resultTessPrefix, cells.Count);
        tessellationProvider.Generate(auxiliaryTessPrefix, cells.Count);

        var resultTess = resultTessPrefix + ".tess";
        var auxiliaryTess = auxiliaryTessPrefix + ".tess";

        var markerPath = Filesystem.WriteText(
            Path.Combine(workspace.ArtifactsDir, "stage2_stub_run.txt"),
            string.Join("\n", [
                "tessa stagec run",
                $"timestamp_utc={DateTime.UtcNow:O}",
                $"run_id={workspace.RunId}",
                $"workspace_dir={workspace.WorkspaceDir}",
                $"config_tessellation={config.TessellationPath}",
                $"config_orientation={config.OrientationSamplePath}",
                $"seed={effectiveSeed}",
                $"cells={cells.Count}",
                $"solver_backend={backendLabel}",
                $"solver_status={solverResult.Status}",
                $"solver_details={solverResult.Details}",
                $"feret_source=libtessa_voro",
                $"neper_source=neper",
                $"results_file={resultsPath}",
                $"dotnet_version={Environment.Version}",
                "status=ok",
            ]) + "\n");

        RunnerLog.MarkerWritten(logger, markerPath);

        return new Dictionary<string, string>
        {
            ["status"] = "ok",
            ["run_id"] = workspace.RunId,
            ["workspace_dir"] = workspace.WorkspaceDir,
            ["artifacts_dir"] = workspace.ArtifactsDir,
            ["solver_backend"] = backendLabel,
            ["solver_status"] = solverResult.Status,
            ["marker_file"] = markerPath,
            ["results_file"] = resultsPath,
            ["result_tess"] = Path.GetFullPath(resultTess),
            ["auxiliary_tess"] = Path.GetFullPath(auxiliaryTess),
            ["small_tess"] = Path.GetFullPath(resultTess),
            ["twoscale_tess"] = Path.GetFullPath(auxiliaryTess),
        };
    }

    // Mirrors initialize_cells() + twinning_threshold(): assembles cells from the
    // twinning parameters and Feret output, scaling the geometric constraints by
    // each cell's Feret interval length.
    internal static List<Cell> BuildCells(
        AppConfig config,
        IReadOnlyList<double[]> generators,
        IReadOnlyList<double> radii,
        IReadOnlySet<int> innerCells,
        IReadOnlyList<IReadOnlyList<double>> orientations,
        TwinningParameters twinning,
        IReadOnlyList<double> aValues,
        IReadOnlyList<double> bValues,
        IReadOnlyList<double[]> volumeFunctions)
    {
        var cells = new List<Cell>(generators.Count);
        for (int index = 0; index < generators.Count; index++)
        {
            var cell = new Cell(
                cid: index + 1,
                generator: generators[index],
                radius: radii[index],
                a: aValues[index],
                b: bValues[index],
                volumeFraction: twinning.VolumeFractions[index],
                twinningNormal: twinning.Normals[index],
                twinningPropensity: twinning.Propensities[index],
                volumeFunction: volumeFunctions[index],
                twinningStrain: twinning.Strains[index].ToDictionary(kv => kv.Key, kv => kv.Value));

            double scale = Math.Abs(cell.B - cell.A);
            cell.MinDistanceFromEndpoints = scale * config.MinDistanceFromEndpoints;
            cell.MinDistanceAmongLamellae = scale * config.MinDistanceAmongLamellae;
            cell.MinLamellaWidth = scale * config.MinLamellaWidth;
            cell.MaxLamellaWidth = scale * config.MaxLamellaWidth;
            cell.GrowthRates = config.GrowthRates.ToList();
            cell.Orientation = orientations[index];
            cell.LamellaOrientation = twinning.LamellaOrientations[index];
            cell.IsInner = innerCells.Contains(index);
            cells.Add(cell);
        }

        ComputeTwinningThresholds(cells);
        return cells;
    }

    // ── File-format helpers ──────────────────────────────────────────────────

    // Mirrors _read_tessellation(): 5-column whitespace-delimited text.
    // Column 0 is ignored; 1-3 are x/y/z; 4 is radius.
    internal static (List<double[]> generators, List<double> radii) ReadTessellation(string path)
    {
        var generators = new List<double[]>();
        var radii = new List<double>();
        foreach (var line in File.ReadLines(path, Encoding.UTF8))
        {
            var parts = line.Split(default(char[]), StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 5) continue;
            generators.Add([
                double.Parse(parts[1], CultureInfo.InvariantCulture),
                double.Parse(parts[2], CultureInfo.InvariantCulture),
                double.Parse(parts[3], CultureInfo.InvariantCulture),
            ]);
            radii.Add(double.Parse(parts[4], CultureInfo.InvariantCulture));
        }
        return (generators, radii);
    }

    // Mirrors _read_orientation(): 3-column whitespace-delimited (phi1, phi, phi2).
    internal static List<IReadOnlyList<double>> ReadOrientation(string path)
    {
        var result = new List<IReadOnlyList<double>>();
        foreach (var line in File.ReadLines(path, Encoding.UTF8))
        {
            var parts = line.Split(default(char[]), StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 3) continue;
            result.Add(new double[]
            {
                double.Parse(parts[0], CultureInfo.InvariantCulture),
                double.Parse(parts[1], CultureInfo.InvariantCulture),
                double.Parse(parts[2], CultureInfo.InvariantCulture),
            });
        }
        return result;
    }

    // Mirrors _read_inner_cells(): one index per line, 1-based in file → 0-based in set.
    internal static HashSet<int> ReadInnerCells(string path)
    {
        var inner = new HashSet<int>();
        foreach (var line in File.ReadLines(path, Encoding.UTF8))
        {
            var parts = line.Split(default(char[]), StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) continue;
            inner.Add(int.Parse(parts[0], CultureInfo.InvariantCulture) - 1);
        }
        return inner;
    }

    // Mirrors _write_indexed_rows(): "1 v1 v2...\n2 v1...\n" with 1-based indices.
    internal static string WriteIndexedRows(string path, IReadOnlyList<IReadOnlyList<double>> rows)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < rows.Count; i++)
        {
            sb.Append(i + 1);
            foreach (var v in rows[i])
            {
                sb.Append(' ');
                sb.Append(v.ToString(CultureInfo.InvariantCulture));
            }
            sb.Append('\n');
        }
        return Filesystem.WriteText(path, sb.ToString());
    }

    // Mirrors _read_feret(): 2-column whitespace-delimited (a, b).
    internal static (List<double> aValues, List<double> bValues) ReadFeret(string path)
    {
        var aValues = new List<double>();
        var bValues = new List<double>();
        foreach (var line in File.ReadLines(path, Encoding.UTF8))
        {
            var parts = line.Split(default(char[]), StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2) continue;
            aValues.Add(double.Parse(parts[0], CultureInfo.InvariantCulture));
            bValues.Add(double.Parse(parts[1], CultureInfo.InvariantCulture));
        }
        return (aValues, bValues);
    }

    // Mirrors _read_volume_function(): each row has FeretPartitionNumber values.
    // Short rows are zero-padded; short matrices are extended with zero rows.
    internal static List<double[]> ReadVolumeFunction(string path, int numCells)
    {
        var matrix = new List<double[]>();
        foreach (var line in File.ReadLines(path, Encoding.UTF8))
        {
            var parts = line.Split(default(char[]), StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) continue;
            var row = new double[FeretPartitionNumber];
            int count = Math.Min(parts.Length, FeretPartitionNumber);
            for (int i = 0; i < count; i++)
                row[i] = double.Parse(parts[i], CultureInfo.InvariantCulture);
            matrix.Add(row);
        }
        while (matrix.Count < numCells)
            matrix.Add(new double[FeretPartitionNumber]);
        if (matrix.Count > numCells)
            matrix.RemoveRange(numCells, matrix.Count - numCells);
        return matrix;
    }

    // Mirrors _compute_twinning_thresholds(): Hall-Petch relation, linear interpolation.
    // minLoc is the threshold for the smallest cell; maxLoc for the largest.
    internal static void ComputeTwinningThresholds(
        IReadOnlyList<Cell> cells,
        double minLoc = 0.4,
        double maxLoc = 0.2)
    {
        if (cells.Count == 0) return;

        static double HallPetch(double volume) =>
            1.0 / Math.Pow(6.0 * volume / Math.PI, 1.0 / 6.0);

        double vmin = cells.Min(c => c.Volume);
        double vmax = cells.Max(c => c.Volume);

        if (Math.Abs(vmax - vmin) < 1e-12)
        {
            foreach (var cell in cells)
                cell.TwinningThreshold = minLoc;
            return;
        }

        double hpMin = HallPetch(vmin);
        double hpMax = HallPetch(vmax);
        double denom = hpMax - hpMin;

        if (Math.Abs(denom) < 1e-12)
        {
            foreach (var cell in cells)
                cell.TwinningThreshold = minLoc;
            return;
        }

        foreach (var cell in cells)
            cell.TwinningThreshold = minLoc +
                (HallPetch(cell.Volume) - hpMin) / denom * (maxLoc - minLoc);
    }

    // Mirrors _cells_to_serializable(): builds list of plain-dict representations for JSON output.
    // Field names match the Python source for results.json compatibility.
    internal static List<Dictionary<string, object?>> CellsToSerializable(IReadOnlyList<Cell> cells) =>
        cells.Select(cell => new Dictionary<string, object?>
        {
            ["cid"] = cell.Cid,
            ["generator"] = cell.Generator,
            ["radius"] = cell.Radius,
            ["a"] = cell.A,
            ["b"] = cell.B,
            ["volume_fraction"] = cell.VolumeFraction,
            ["twinning_normal"] = cell.TwinningNormal,
            ["twinning_strain"] = cell.TwinningStrain,
            ["twinning_propensity"] = cell.TwinningPropensity,
            ["volume_function_approximation"] = cell.VolumeFunction,
            ["volume"] = cell.Volume,
            ["is_inner"] = cell.IsInner,
            ["twinning_threshold"] = cell.TwinningThreshold,
            ["min_distance_among_lamellae"] = cell.MinDistanceAmongLamellae,
            ["min_distance_from_endpoints"] = cell.MinDistanceFromEndpoints,
            ["min_lamellae_width"] = cell.MinLamellaWidth,
            ["max_lamellae_width"] = cell.MaxLamellaWidth,
            ["growth_rates"] = cell.GrowthRates,
            ["orientation"] = cell.Orientation,
            ["lamella_orientation"] = cell.LamellaOrientation,
            ["lamellae"] = cell.Lamellae
                .Select(lam => new Dictionary<string, double>
                {
                    ["center"] = lam.Center,
                    ["width"] = lam.Width,
                    ["volume"] = lam.Volume,
                })
                .ToList(),
        }).ToList();

    // Mirrors _write_placeholder_tess(): minimal Neper .tess stub.
    // Used in tests; production code surfaces Neper failures as exceptions (decision #5).
    internal static string WritePlaceholderTess(string path, int numCells)
    {
        var content = "***tess\n**format\n2.0\n**cell\n" + numCells + "\n";
        return Filesystem.WriteText(path, content);
    }
}
