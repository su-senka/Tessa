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
            if (ArgParser.GetString(flags, "--interaction") is { } theta)
                return Interaction(flags, theta, outPath);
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

    // The pairwise interaction model (Karafiátová et al. 2023) on a tessellation: one
    // orientation per cell, f_s the texture's independent marking; writes <out>.json with the
    // model and the diagnostics.
    private static int Interaction(IReadOnlyDictionary<string, string?> flags, string thetaText, string outPath)
    {
        var inv = CultureInfo.InvariantCulture;
        if (!double.TryParse(thetaText, NumberStyles.Float, inv, out double theta) || !double.IsFinite(theta))
            throw new ArgumentException($"--interaction must be a number (θ), got '{thetaText}'.");
        if (ArgParser.HasFlag(flags, "--moving-average") || ArgParser.GetString(flags, "--input") is not null)
            throw new ArgumentException("--interaction can't be combined with the moving average.");
        AppConfig? config = ArgParser.GetString(flags, "--config") is { } configPath ? ConfigLoader.LoadConfig(configPath) : null;
        if (config?.UseMovingAverage == true)
            throw new ArgumentException("--interaction can't be combined with the moving average (use_moving_average in the config).");
        var tessellation = ArgParser.GetString(flags, "--tessellation") ?? config?.TessellationPath
            ?? throw new ArgumentException("--interaction needs --tessellation (or --config with tessellation_path).");
        var weighting = Tessa.Microstructure.InteractionWeights.Parse(ArgParser.GetString(flags, "--weights") ?? "w0");
        int sweeps = 1000;
        if (ArgParser.GetString(flags, "--sweeps") is { } sweepText &&
            (!int.TryParse(sweepText, NumberStyles.Integer, inv, out sweeps) || sweeps < 0))
            throw new ArgumentException($"--sweeps must be a non-negative integer, got '{sweepText}'.");
        uint seed = 42;
        if (ArgParser.GetString(flags, "--seed") is { } seedText && !uint.TryParse(seedText, NumberStyles.Integer, inv, out seed))
            throw new ArgumentException($"--seed must be a non-negative integer, got '{seedText}'.");
        var components = ArgParser.HasFlag(flags, "--kappa")
            ? ParseComponents(ArgParser.GetString(flags, "--kappa"), ArgParser.GetString(flags, "--u") ?? "0 0 1", ArgParser.GetString(flags, "--v") ?? "1 1 1")
            : config is not null
                ? [new TextureComponent(config.Kappa, [.. config.Us], [.. config.Vs])]
                : [new TextureComponent(0, [0, 0, 1], [1, 1, 1])];

        var (generators, radii) = Tessa.Runner.Pipeline.ReadTessellation(tessellation);
        var cells = Tessa.Voronoi.CellPolyhedra.Compute(generators, radii);
        var pairs = Tessa.Microstructure.InteractionWeights.Compute(cells, weighting);
        var model = new InteractionModel(theta, pairs) { Sweeps = sweeps };
        var result = InteractionSampler.Sample(components, radii.Count, model, new NumpyRandom(seed),
            new Progress<int>(s => { if (s % 100 == 0) Console.Error.WriteLine($"sweep {s}/{sweeps}"); }));

        Filesystem.WriteText(outPath, OrientationSampling.Format(result.Orientations));
        var trace = result.MeanInnerProduct;
        var record = new System.Text.Json.Nodes.JsonObject
        {
            ["model"] = "interaction (Karafiátová et al. 2023, Eq. 11)",
            ["theta"] = theta,
            ["weights"] = Tessa.Microstructure.InteractionWeights.Name(weighting),
            ["sweeps"] = sweeps,
            ["seed"] = seed,
            ["tessellation_path"] = Path.GetFullPath(tessellation),
            ["single_grain_density"] = new System.Text.Json.Nodes.JsonArray(components.Select(c => (System.Text.Json.Nodes.JsonNode)new System.Text.Json.Nodes.JsonObject
            {
                ["kappa"] = c.Kappa,
                ["u"] = new System.Text.Json.Nodes.JsonArray(c.U.Select(x => (System.Text.Json.Nodes.JsonNode)x).ToArray()),
                ["v"] = new System.Text.Json.Nodes.JsonArray(c.V.Select(x => (System.Text.Json.Nodes.JsonNode)x).ToArray()),
            }).ToArray()),
            ["pairs"] = pairs.Count,
            ["acceptance_rate"] = result.AcceptanceRate,
            ["mean_inn_initial"] = trace[0],
            ["mean_inn_final"] = trace[^1],
            // Every 10th sweep, to check convergence.
            ["mean_inn_trace"] = new System.Text.Json.Nodes.JsonArray(trace.Where((_, k) => k % 10 == 0 || k == trace.Length - 1)
                .Select(x => (System.Text.Json.Nodes.JsonNode)Math.Round(x, 6)).ToArray()),
        };
        Filesystem.WriteText(outPath + ".json", record.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }) + "\n");
        Console.WriteLine(string.Create(inv,
            $"Wrote {result.Orientations.Count} orientations to {Path.GetFullPath(outPath)} (θ = {theta}, {Tessa.Microstructure.InteractionWeights.Name(weighting)}, {pairs.Count} pairs, acceptance {result.AcceptanceRate:0.000}, mean inn {trace[0]:0.000} → {trace[^1]:0.000})"));
        return 0;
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
        Console.WriteLine();
        Console.WriteLine("Interaction model (Karafiátová et al. 2023): one orientation per cell of a tessellation,");
        Console.WriteLine("f ∝ Π f_s(g_i) exp{θ Σ_{i~j} w_ij inn(g_i, g_j)}, f_s the texture above (uniform for kappa 0):");
        Console.WriteLine("  --interaction <θ>       Interaction strength (> 0: similar neighbours, < 0: dissimilar).");
        Console.WriteLine("  --tessellation <path>   Tessellation file (or tessellation_path from --config).");
        Console.WriteLine("  --weights w0|w1|w2      Pair weights: 1, volume ratio, shared area / smaller surface (default w0).");
        Console.WriteLine("  --sweeps <n>            Metropolis-within-Gibbs sweeps (default 1000).");
    }
}
