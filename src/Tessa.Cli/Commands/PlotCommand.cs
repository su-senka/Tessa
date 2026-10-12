using System.Globalization;
using Tessa.Analysis;
using Tessa.Plotting;
using Tessa.Runner;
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
            var written = args[0] switch
            {
                "distributions" => Distributions(args[1..], outPrefix),
                "lamellae" => Lamellae(flags, outPrefix),
                "grains" => Grains(flags, outPrefix),
                var other => throw new ArgumentException($"Unknown figure '{other}'. Use distributions, lamellae or grains."),
            };
            foreach (var path in written)
                Console.WriteLine($"Wrote {path}");
            return 0;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or FormatException
                                       or System.Text.Json.JsonException or GeometryException)
        {
            Console.Error.WriteLine($"ERROR: {ex.Message}");
            return 2;
        }
    }

    // --run "κ = 0=path/to/run" (label=path; without a label the run name is used)
    private static List<string> Distributions(string[] args, string outPrefix)
    {
        var runs = ArgParser.GetAll(args, "--run").Select(spec =>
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

    private static List<string> Lamellae(IReadOnlyDictionary<string, string?> flags, string outPrefix)
    {
        var runPath = ArgParser.GetString(flags, "--run") ?? throw new ArgumentException("--run <run dir> is required.");
        var run = RunDiscovery.Find([runPath]).FirstOrDefault() ?? throw new ArgumentException($"No results.json under {runPath}.");
        var written = Figures.LamellaDensity(run, outPrefix);
        if (written.Count == 0)
            Console.WriteLine("No grain has enough lamellae for a density plot (at least 3 grains with 1 or 2 lamellae).");
        return written;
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
        Console.WriteLine("  grains --tessellation <t> --inner-cells <f> [--neighbors <M>] [--volumes <stcell>]");
        Console.WriteLine("                                          Neighbour counts and volumes of the inner grains.");
    }
}
