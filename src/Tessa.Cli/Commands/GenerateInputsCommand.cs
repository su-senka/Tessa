using System.Globalization;
using Tessa.Config;
using Tessa.Microstructure;
using Tessa.Texture;
using Tessa.Voronoi;

namespace Tessa.Cli.Commands;

// Generates the simulation inputs from the thesis model: a Poisson–Gaussian Laguerre
// tessellation (generators and fitted radii), its inner cells, the neighbour matrix M and
// the grain orientations.
internal static class GenerateInputsCommand
{
    internal static int Handle(string[] args)
    {
        var flags = ArgParser.Parse(args);
        if (ArgParser.HasFlag(flags, "--help"))
        {
            PrintHelp();
            return 0;
        }

        try
        {
            AppConfig? config = ArgParser.GetString(flags, "--config") is { } configPath
                ? ConfigLoader.LoadConfig(configPath, inputsMustExist: false)
                : null;
            var outDir = ArgParser.GetString(flags, "--out");
            if ((config is null) == (outDir is null))
            {
                Console.Error.WriteLine("ERROR: give either --config or --out.");
                PrintHelp();
                return 2;
            }

            var paths = config is null
                ? InputPaths.In(outDir!)
                : new InputPaths(config.TessellationPath, config.InnerCellsPath, config.NeighborMatrixPath, config.OrientationSamplePath);
            var existing = new[] { paths.Tessellation, paths.InnerCells, paths.NeighborMatrix, paths.Orientations }
                .Where(File.Exists).ToList();
            if (existing.Count > 0 && !ArgParser.HasFlag(flags, "--force"))
            {
                Console.Error.WriteLine("ERROR: these inputs already exist (use --force to replace them):");
                foreach (var path in existing) Console.Error.WriteLine($"  {path}");
                return 2;
            }

            var parameters = new PglParameters
            {
                Intensity = Number(flags, "--intensity") ?? 100,
                Mu = Number(flags, "--mu") ?? 5.1,
                Sigma = Number(flags, "--sigma") ?? 1.3,
                VolumeTolerance = Number(flags, "--tolerance") ?? 0.01,
                Aspect = Number(flags, "--aspect") ?? 1,
                Axis = ArgParser.GetString(flags, "--axis") is { } axisText
                    ? SampleOrientationsCommand.ParseVector(axisText, "--axis")
                    : [0, 0, 1],
            };
            var errors = parameters.Validate();
            if (errors.Count > 0)
                throw new ArgumentException(string.Join("; ", errors));

            int seed = Seed(flags, "--seed") ?? config?.Seed ?? Random.Shared.Next();
            var orientations = new OrientationSettings(
                ArgParser.HasFlag(flags, "--kappa")
                    ? SampleOrientationsCommand.ParseComponents(
                        ArgParser.GetString(flags, "--kappa"),
                        ArgParser.GetString(flags, "--u") ?? "0 0 1",
                        ArgParser.GetString(flags, "--v") ?? "1 1 1")
                    : config is not null
                        ? [new TextureComponent(config.Kappa, [.. config.Us], [.. config.Vs])]
                        : [new TextureComponent(0, [0, 0, 1], [1, 1, 1])],
                ArgParser.HasFlag(flags, "--moving-average") || (config?.UseMovingAverage ?? false),
                (uint)(Seed(flags, "--orientation-seed") ?? seed),
                Number(flags, "--size-correlation") ?? 0);
            if (orientations.SizeCorrelation is < -1 or > 1)
                throw new ArgumentException("--size-correlation must be in [-1, 1].");

            Console.Error.WriteLine($"Poisson–Gaussian Laguerre tessellation: λ0 = {parameters.Intensity}, " +
                                    $"µ0 = {parameters.Mu}, σ0 = {parameters.Sigma}, seed {seed}");
            var grains = PglTessellation.Generate(parameters, seed, new Printer());
            InputFiles.Write(grains, parameters, seed, orientations, paths);

            Console.WriteLine($"cells:        {grains.Count} ({grains.InnerCells.Count} inner)");
            if (grains.Stretch is { } stretch)
                Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                    $"stretch:      a = {stretch.Aspect:g4} along ({string.Join(", ", stretch.Axis.Select(v => v.ToString("0.###", CultureInfo.InvariantCulture)))}), max relative volume change {grains.StretchVolumeError:g3}"));
            Console.WriteLine($"radii fit:    {grains.Fit.Iterations} iterations, max relative volume error {grains.Fit.MaxRelativeError:g3}");
            Console.WriteLine($"tessellation: {Path.GetFullPath(paths.Tessellation)}");
            Console.WriteLine($"inner_cells:  {Path.GetFullPath(paths.InnerCells)}");
            Console.WriteLine($"M:            {Path.GetFullPath(paths.NeighborMatrix)}");
            Console.WriteLine($"orientations: {Path.GetFullPath(paths.Orientations)}");
            Console.WriteLine($"record:       {paths.Manifest}");
            return 0;
        }
        catch (Exception ex) when (ex is ConfigException or FormatException or ArgumentException or IOException
                                       or MicrostructureException or GeometryException or InvalidOperationException)
        {
            Console.Error.WriteLine($"ERROR: {ex.Message}");
            return ex is MicrostructureException or GeometryException ? 1 : 2;
        }
    }

    private static double? Number(IReadOnlyDictionary<string, string?> flags, string key)
    {
        if (ArgParser.GetString(flags, key) is not { } text) return null;
        return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
            ? value
            : throw new ArgumentException($"{key} must be a number, got '{text}'.");
    }

    private static int? Seed(IReadOnlyDictionary<string, string?> flags, string key)
    {
        if (ArgParser.GetString(flags, key) is not { } text) return null;
        return int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) && value >= 0
            ? value
            : throw new ArgumentException($"{key} must be a non-negative integer, got '{text}'.");
    }

    private sealed class Printer : IProgress<PglProgress>
    {
        public void Report(PglProgress value) => Console.Error.WriteLine(double.IsNaN(value.MaxRelativeError)
            ? value.Message
            : string.Create(CultureInfo.InvariantCulture,
                $"  iteration {value.Iteration}: max relative volume error {value.MaxRelativeError:g3}"));
    }

    private static void PrintHelp()
    {
        Console.WriteLine("Usage: tessa generate-inputs (--config <path> | --out <dir>) [options]");
        Console.WriteLine();
        Console.WriteLine("Generates simulation inputs from the thesis model (Sections 1.2.2, 1.2.3, 2.2.1): a");
        Console.WriteLine("Poisson–Gaussian Laguerre tessellation of [-0.5, 1.5]^3 whose radii are fitted to");
        Console.WriteLine("truncated-Gaussian cell volumes, its inner cells, the neighbour matrix M and the");
        Console.WriteLine("grain orientations. Also writes microstructure.json next to the tessellation.");
        Console.WriteLine();
        Console.WriteLine("Options:");
        Console.WriteLine("  --config <path>         Write to the config's input paths; texture and seed from the config.");
        Console.WriteLine("  --out <dir>             Write tessellation, inner_cells, M and orientations into <dir>.");
        Console.WriteLine("  --seed <n>              Seed of the tessellation (default: the config's seed, else random).");
        Console.WriteLine("  --intensity <λ0>        Poisson intensity of generators per unit volume (default 100).");
        Console.WriteLine("  --mu <µ0>               Truncated Gaussian mean (default 5.1).");
        Console.WriteLine("  --sigma <σ0>            Truncated Gaussian standard deviation (default 1.3).");
        Console.WriteLine("  --tolerance <t>         Max relative cell-volume error of the radii fit (default 0.01).");
        Console.WriteLine("  --kappa, --u, --v       Texture components, as for sample-orientations (default uniform).");
        Console.WriteLine("  --moving-average        Average each orientation over its neighbours.");
        Console.WriteLine("  --orientation-seed <n>  Seed of the orientation sampler (default: --seed).");
        Console.WriteLine("  --aspect <a>            Elongate the grains by a along --axis (volume-preserving affine");
        Console.WriteLine("                          stretch; default 1 = isotropic).");
        Console.WriteLine("  --axis \"x y z\"          Sample direction of the elongation (default \"0 0 1\").");
        Console.WriteLine("  --size-correlation <ρ>  Correlate grain size with alignment of the first texture component");
        Console.WriteLine("                          (Gaussian copula, ρ in [-1, 1]; > 0: larger grains better aligned).");
        Console.WriteLine("                          Keeps the ODF and the volumes; not with --moving-average.");
        Console.WriteLine("  --force                 Replace existing input files.");
    }
}
