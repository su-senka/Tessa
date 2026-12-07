using System.Globalization;
using Tessa.Config;
using Tessa.Infra;
using Tessa.Texture;

namespace Tessa.Cli.Commands;

// Port of utils/osamp.py: writes one orientation per grain (Bunge Euler angles, radians),
// sampled with a preferential texture and optionally averaged over grain neighbours.
internal static class SampleOrientationsCommand
{
    internal static int Handle(string[] args)
    {
        var flags = ArgParser.Parse(args);
        if (ArgParser.HasFlag(flags, "--help"))
        {
            PrintHelp();
            return 0;
        }

        var outPath = ArgParser.GetString(flags, "--out");
        if (outPath is null)
        {
            Console.Error.WriteLine("ERROR: --out is required.");
            PrintHelp();
            return 2;
        }

        try
        {
            var request = BuildRequest(flags);
            var sample = OrientationSampling.Run(request);
            Filesystem.WriteText(outPath, OrientationSampling.Format(sample));
            Console.WriteLine($"Wrote {sample.Count} orientations to {Path.GetFullPath(outPath)}");
            return 0;
        }
        catch (Exception ex) when (ex is ConfigException or FormatException or ArgumentException
                                       or IOException or InvalidOperationException)
        {
            Console.Error.WriteLine($"ERROR: {ex.Message}");
            return 2;
        }
    }

    internal static SamplingRequest BuildRequest(IReadOnlyDictionary<string, string?> flags)
    {
        AppConfig? config = ArgParser.GetString(flags, "--config") is { } configPath
            ? ConfigLoader.LoadConfig(configPath)
            : null;

        var neighborsPath = ArgParser.GetString(flags, "--neighbors") ?? config?.NeighborMatrixPath
            ?? throw new ArgumentException("--neighbors (or --config with neighbor_matrix_path) is required.");

        var components = ArgParser.HasFlag(flags, "--kappa")
            ? ParseComponents(
                ArgParser.GetString(flags, "--kappa"),
                ArgParser.GetString(flags, "--u") ?? "0 0 1",
                ArgParser.GetString(flags, "--v") ?? "1 1 1")
            : config is not null
                ? [new TextureComponent(config.Kappa, [.. config.Us], [.. config.Vs])]
                : [new TextureComponent(0, [0, 0, 1], [1, 1, 1])];

        uint seed = 42;
        if (ArgParser.GetString(flags, "--seed") is { } seedText &&
            !uint.TryParse(seedText, NumberStyles.Integer, CultureInfo.InvariantCulture, out seed))
            throw new ArgumentException($"--seed must be a non-negative integer, got '{seedText}'.");

        var inputPath = ArgParser.GetString(flags, "--input");
        return new SamplingRequest
        {
            Components = components,
            Neighbors = OrientationSampling.ReadNeighborMatrix(neighborsPath),
            MovingAverage = ArgParser.HasFlag(flags, "--moving-average") || (config?.UseMovingAverage ?? false)
                            || inputPath is not null,
            InputSample = inputPath is null ? null : OrientationSampling.ReadSample(inputPath),
            Seed = seed,
        };
    }

    // --kappa "20,10" --u "0 0 1;1 0 0" --v "1 1 1;1 1 0"
    internal static List<TextureComponent> ParseComponents(string? kappas, string us, string vs)
    {
        var k = (kappas ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(v => double.Parse(v, CultureInfo.InvariantCulture)).ToList();
        var u = ParseVectors(us, "--u");
        var v = ParseVectors(vs, "--v");
        if (k.Count == 0 || u.Count != k.Count || v.Count != k.Count)
            throw new ArgumentException($"--kappa, --u and --v must list the same number of components ({k.Count}, {u.Count}, {v.Count}).");
        return k.Select((kappa, i) => new TextureComponent(kappa, u[i], v[i])).ToList();
    }

    internal static double[] ParseVector(string text, string option) =>
        ParseVectors(text, option) is [var only] ? only : throw new ArgumentException($"{option}: one vector of 3 numbers, got '{text}'.");

    private static List<double[]> ParseVectors(string text, string option) =>
        text.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(part =>
            {
                var values = part.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                    .Select(x => double.Parse(x, CultureInfo.InvariantCulture)).ToArray();
                return values.Length == 3 ? values : throw new ArgumentException($"{option}: each vector needs 3 numbers, got '{part}'.");
            })
            .ToList();

    private static void PrintHelp()
    {
        Console.WriteLine("Usage: tessa sample-orientations --out <path> [--neighbors <M> | --config <path>] [options]");
        Console.WriteLine();
        Console.WriteLine("Writes one orientation per grain (the size of the neighbour matrix M).");
        Console.WriteLine();
        Console.WriteLine("Options:");
        Console.WriteLine("  --out <path>            Output orientation file (required).");
        Console.WriteLine("  --neighbors <path>      Grain neighbour matrix M (n x n integers).");
        Console.WriteLine("  --config <path>         Take kappa, us, vs, use_moving_average and neighbor_matrix_path from a config.");
        Console.WriteLine("  --kappa <k1,k2,...>     Texture concentrations (default 0: uniform random).");
        Console.WriteLine("  --u \"x y z;...\"         Crystal directions, one per component (default 0 0 1).");
        Console.WriteLine("  --v \"x y z;...\"         Sample directions, one per component (default 1 1 1).");
        Console.WriteLine("  --moving-average        Average each orientation over its neighbours.");
        Console.WriteLine("  --input <path>          Moving average of an existing orientation file.");
        Console.WriteLine("  --seed <n>              NumPy seed (default 42, as in the original osamp.py).");
    }
}
