using System.Globalization;
using Tessa.Analysis;
using Tessa.Plotting;
using Tessa.Runner;
using Tessa.Studies;
using Tessa.Texture;
using Tessa.Voronoi;

namespace Tessa.Cli.Commands;

// The thesis figures (formerly uni/article/hist.py, lam_kde.py and model.py).
internal static class PlotCommand
{
    private static readonly double[] AlongZ = [0.0, 0.0, 1.0];

    internal static int Handle(string[] args)
    {
        if (args.Length == 0 || args[0] is "--help" or "-h")
        {
            PrintHelp();
            return args.Length == 0 ? 2 : 0;
        }

        var flags = ArgParser.Parse(args[1..]);
        var outPrefix = ArgParser.GetString(flags, "--out");
        if (outPrefix is null)
        {
            Console.Error.WriteLine("ERROR: --out <path prefix> is required.");
            return 2;
        }

        try
        {
            var study = StudyArgs.Parse(args[1..], flags);
            var written = args[0] switch
            {
                "distributions" => Distributions(args[1..], outPrefix, study),
                "lamellae" => Lamellae(flags, outPrefix, study),
                "lamella-counts" => LamellaCounts(flags, outPrefix, study),
                "grains" => Grains(flags, outPrefix),
                var other => throw new ArgumentException($"Unknown figure '{other}'. Use distributions, lamellae, lamella-counts or grains."),
            };
            if (study is not null && written.Count > 0)
            {
                // Which runs (by hash) the figures were made from.
                var path = $"{outPrefix}-{args[0]}-provenance.json";
                var provenance = StudySelection.Provenance(study.Plan, study.Used, ["tessa", "plot", .. args], written);
                File.WriteAllText(path, provenance.ToJsonString(new System.Text.Json.JsonSerializerOptions
                {
                    WriteIndented = true,
                    Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
                }) + "\n");
                written.Add(path);
            }
            foreach (var path in written)
                Console.WriteLine($"Wrote {path}");
            return 0;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or FormatException
                                       or System.Text.Json.JsonException or GeometryException or StudyException)
        {
            Console.Error.WriteLine($"ERROR: {ex.Message}");
            return 2;
        }
    }

    // --study <dir> [--where key=value]... [--by key]... [--labels a,b,...]: finished runs of a
    // study, pooled per group (see StudySelection).
    private sealed class StudyArgs
    {
        public required StudyPlan Plan { get; init; }
        public required IReadOnlyList<(string Key, string Value)> Where { get; init; }
        public required IReadOnlyList<string> By { get; init; }
        public IReadOnlyList<string>? Labels { get; init; }
        public List<PlannedRun> Used { get; } = [];

        public static StudyArgs? Parse(string[] args, IReadOnlyDictionary<string, string?> flags)
        {
            if (ArgParser.GetString(flags, "--study") is not { } path) return null;
            return new StudyArgs
            {
                Plan = StudySelection.LoadPlan(path),
                Where = ArgParser.GetAll(args, "--where").Select(w =>
                {
                    int eq = w.IndexOf('=', StringComparison.Ordinal);
                    if (eq <= 0) throw new ArgumentException($"--where takes key=value, not '{w}'.");
                    return (w[..eq].Trim(), w[(eq + 1)..].Trim());
                }).ToList(),
                By = ArgParser.GetAll(args, "--by"),
                Labels = ArgParser.GetString(flags, "--labels")?.Split(',').Select(l => l.Trim()).ToList(),
            };
        }

        // The selected groups, each pooled into one RunData; extraBy groups further.
        public List<(string Label, StudySelection.Group Group)> Groups(IReadOnlyList<string>? by = null)
        {
            var groups = StudySelection.Select(Plan, Where, by ?? By);
            if (groups.Count == 0) throw new ArgumentException("No finished run of the study matches the selection.");
            if (Labels is not null && Labels.Count != groups.Count)
                throw new ArgumentException($"--labels gives {Labels.Count} labels for {groups.Count} groups ({string.Join("; ", groups.Select(g => g.Label))}).");
            foreach (var g in groups) Used.AddRange(g.Runs);
            return groups.Select((g, i) => (Labels?[i] ?? g.Label, g)).ToList();
        }

        public RunData Load(PlannedRun run) => RunData.Load(
            Path.Combine(StudyRunner.RunDirectory(Plan.Definition, run), "artifacts", "results.json"), run.Id);

        public RunData Pool(string label, StudySelection.Group group) => RunData.Pool(label, group.Runs.Select(Load));
    }

    // --run "κ = 0=path/to/run" (label=path; without a label the run name is used), or a study
    // selection: one panel per --by group, its realizations pooled.
    private static List<string> Distributions(string[] args, string outPrefix, StudyArgs? study)
    {
        var runs = study is not null
            ? study.Groups().Select(g => (g.Label, study.Pool(g.Label, g.Group))).ToList()
            : ArgParser.GetAll(args, "--run").Select(spec =>
        {
            int eq = spec.LastIndexOf('=');
            var (label, path) = eq > 0 && (File.Exists(spec[(eq + 1)..]) || Directory.Exists(spec[(eq + 1)..]))
                ? (spec[..eq], spec[(eq + 1)..])
                : (null, spec);
            var run = RunDiscovery.Find([path]).FirstOrDefault()
                ?? throw new ArgumentException($"No results.json under {path}.");
            return (label ?? run.Name, run);
        }).ToList();
        if (runs.Count == 0) throw new ArgumentException("Give at least one --run.");

        return
        [
            Figures.Distributions(runs, DistributionMetric.Propensity, outPrefix + "-propensity.png"),
            Figures.Distributions(runs, DistributionMetric.VolumeFraction, outPrefix + "-volume-fraction.png"),
        ];
    }

    private static List<string> Lamellae(IReadOnlyDictionary<string, string?> flags, string outPrefix, StudyArgs? study)
    {
        RunData run;
        if (study is not null)
        {
            if (study.By.Count > 0) throw new ArgumentException("lamellae pools one selection; use --where, not --by.");
            var (label, group) = study.Groups().Single();
            run = study.Pool(label, group);
        }
        else
        {
            var runPath = ArgParser.GetString(flags, "--run") ?? throw new ArgumentException("--run <run dir> or --study is required.");
            run = RunDiscovery.Find([runPath]).FirstOrDefault() ?? throw new ArgumentException($"No results.json under {runPath}.");
        }
        var written = Figures.LamellaDensity(run, outPrefix);
        if (written.Count == 0)
            Console.WriteLine("No grain has enough lamellae for a density plot (at least 3 grains with 1 or 2 lamellae).");
        return written;
    }

    // Fig. 7: share of inner grains with k lamellae against --x, one panel per --by group,
    // mean and 95% interval over the realizations.
    private static List<string> LamellaCounts(IReadOnlyDictionary<string, string?> flags, string outPrefix, StudyArgs? study)
    {
        if (study is null) throw new ArgumentException("lamella-counts needs --study.");
        var x = ArgParser.GetString(flags, "--x") ?? throw new ArgumentException("--x <grid key> is required.");
        var d = study.Plan.Definition;
        var xAxis = d.Grid[StudySelection.AxisIndex(d, x)];
        if (xAxis.Values.Any(v => v.GetValueKind() != System.Text.Json.JsonValueKind.Number))
            throw new ArgumentException($"--x {x}: its values must be numbers.");
        int xIndex = d.Grid.ToList().IndexOf(xAxis);
        int kMax = ArgParser.GetInt(flags, "--k-max")
                   ?? d.BaseConfig["max_lamellae_per_cell"]?.GetValue<int>() ?? 3;

        var panels = study.Groups().Select(g =>
        {
            var points = g.Group.Runs
                .GroupBy(r => r.Values[xIndex].GetValue<double>())
                .OrderBy(p => p.Key)
                .Select(p => (p.Key, (IReadOnlyList<double[]>)p.Select(r => study.Load(r).LamellaCountShares(kMax)).ToList()))
                .ToList();
            return (g.Label, (IReadOnlyList<(double, IReadOnlyList<double[]>)>)points);
        }).ToList();
        return [Figures.LamellaCounts(panels, xAxis.Key, outPrefix + "-lamella-counts.png")];
    }

    private static List<string> Grains(IReadOnlyDictionary<string, string?> flags, string outPrefix)
    {
        var tessellation = ArgParser.GetString(flags, "--tessellation") ?? throw new ArgumentException("--tessellation is required.");
        var innerPath = ArgParser.GetString(flags, "--inner-cells") ?? throw new ArgumentException("--inner-cells is required.");
        var inner = Pipeline.ReadInnerCells(innerPath).Order().ToList(); // 0-based
        var written = new List<string>();

        if (ArgParser.GetString(flags, "--neighbors") is { } neighborsPath)
        {
            var m = OrientationSampling.ReadNeighborMatrix(neighborsPath);
            var counts = inner.Select(i => inner.Sum(j => m[i, j])).ToList();
            written.Add(Figures.NeighborCounts(counts, outPrefix + "-neighbors.png"));
        }

        var volumes = ArgParser.GetString(flags, "--volumes") is { } stcell
            ? ReadStcell(stcell, inner)
            : ExactVolumes(tessellation, inner);
        written.Add(Figures.GrainVolumes(volumes, outPrefix + "-volumes.png"));
        return written;
    }

    // Exact voro++ cell volumes (inner grains do not touch the domain, so they equal the
    // volumes Neper reports for the clipped tessellation).
    private static List<double> ExactVolumes(string tessellation, IReadOnlyList<int> inner)
    {
        var (generators, radii) = Pipeline.ReadTessellation(tessellation);
        var anyDirection = generators.Select(_ => (IReadOnlyList<double>)AlongZ).ToList();
        var result = FeretGeometry.ComputeClippedToUnitCube(generators, radii, anyDirection);
        return inner.Select(i => result.CellVolumes[i]).ToList();
    }

    // Neper -statcell vol output: "id volume" per line (model.py's tessellation.stcell).
    private static List<double> ReadStcell(string path, IReadOnlyList<int> inner)
    {
        var volumes = File.ReadLines(path)
            .Select(l => l.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            .Where(p => p.Length == 2)
            .ToDictionary(p => int.Parse(p[0], CultureInfo.InvariantCulture) - 1,
                          p => double.Parse(p[1], CultureInfo.InvariantCulture));
        return inner.Where(volumes.ContainsKey).Select(i => volumes[i]).ToList();
    }

    private static void PrintHelp()
    {
        Console.WriteLine("Usage: tessa plot <figure> --out <path prefix> [options]");
        Console.WriteLine();
        Console.WriteLine("Figures:");
        Console.WriteLine("  distributions --run [label=]<run> ...   Propensity and volume-fraction histograms per run.");
        Console.WriteLine("  lamellae --run <run>                    Density of lamella positions and semi-widths.");
        Console.WriteLine("  lamella-counts --study <s> --x <key> [--k-max <n>]");
        Console.WriteLine("                                          Share of inner grains with 1, 2, … lamellae against a");
        Console.WriteLine("                                          grid key, mean and 95% CI over the realizations.");
        Console.WriteLine("  grains --tessellation <t> --inner-cells <f> [--neighbors <M>] [--volumes <stcell>]");
        Console.WriteLine("                                          Neighbour counts and volumes of the inner grains.");
        Console.WriteLine();
        Console.WriteLine("From a study (instead of --run): --study <study.json | dir>");
        Console.WriteLine("  --where <key>=<value>   keep runs with this grid value (repeatable; keys or eps, zeta1, lmax, …)");
        Console.WriteLine("  --by <key>              one panel per value of this key (repeatable)");
        Console.WriteLine("  --labels a,b,…          panel titles instead of key = value");
        Console.WriteLine("Finished runs only; each panel pools its realizations. Writes <out>-<figure>-provenance.json with the");
        Console.WriteLine("study manifest's and every run's run.json and results.json SHA-256.");
    }
}
