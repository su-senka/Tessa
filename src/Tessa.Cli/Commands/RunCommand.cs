using Tessa.Config;
using Tessa.Runner;

namespace Tessa.Cli.Commands;

internal static class RunCommand
{
    internal static int Handle(string[] args)
    {
        var flags = ArgParser.Parse(args);

        if (ArgParser.HasFlag(flags, "--help"))
        {
            PrintHelp();
            return 0;
        }

        var configPath = ArgParser.GetString(flags, "--config");
        if (configPath is null)
        {
            Console.Error.WriteLine("ERROR: --config is required.");
            PrintHelp();
            return 2;
        }

        var seedText = ArgParser.GetString(flags, "--seed");
        int? seed = ArgParser.GetInt(flags, "--seed");
        if (ArgParser.HasFlag(flags, "--seed") && seed is null)
        {
            Console.Error.WriteLine($"ERROR: --seed must be an integer, got '{seedText}'.");
            return 2;
        }

        var runId = ArgParser.GetString(flags, "--run-id");
        RunWorkdirPolicy? workdirPolicy;
        SolverBackend? solverBackend;
        try
        {
            workdirPolicy = ParseWorkdirPolicy(ArgParser.GetString(flags, "--run-workdir-policy"));
            solverBackend = ParseSolverBackend(ArgParser.GetString(flags, "--solver-backend"));
        }
        catch (ArgumentException ex)
        {
            Console.Error.WriteLine($"ERROR: {ex.Message}");
            return 2;
        }

        AppConfig config;
        try
        {
            var overrides = new ConfigOverrides
            {
                Seed = seed,
                RunId = runId,
                RunWorkdirPolicy = workdirPolicy,
                SolverBackend = solverBackend,
            };
            config = ConfigLoader.LoadConfig(configPath, overrides);
        }
        catch (ConfigException ex)
        {
            Console.Error.WriteLine($"ERROR: {ex.Message}");
            return 2;
        }

        Console.WriteLine("Starting run with validated config.");
        if (config.DeprecationNotices.Count > 0)
        {
            Console.WriteLine("Deprecation notices:");
            foreach (var notice in config.DeprecationNotices)
                Console.WriteLine($"  - {notice}");
        }

        Dictionary<string, string> result;
        try
        {
            result = SimulationRunner.RunSimulation(
                config: config,
                projectRoot: Environment.CurrentDirectory,
                runIdOverride: runId);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"ERROR: Run failed: {ex.Message}");
            return 1;
        }

        Console.WriteLine("Run completed.");
        Console.WriteLine($"  status:          {result["status"]}");
        Console.WriteLine($"  run_id:          {result["run_id"]}");
        Console.WriteLine($"  seed:            {result["seed"]}");
        Console.WriteLine($"  solver_backend:  {result["solver_backend"]}");
        Console.WriteLine($"  solver_status:   {result["solver_status"]}");
        Console.WriteLine($"  target_root:     {result["target_root"]}");
        Console.WriteLine($"  workspace_dir:   {result["workspace_dir"]}");
        Console.WriteLine($"  artifacts_dir:   {result["artifacts_dir"]}");
        Console.WriteLine($"  marker_file:     {result["marker_file"]}");
        Console.WriteLine($"  log_file:        {result["log_file"]}");
        return 0;
    }

    internal static RunWorkdirPolicy? ParseWorkdirPolicy(string? value) => value switch
    {
        "runs_subdir"   => RunWorkdirPolicy.RunsSubdir,
        "target_subdir" => RunWorkdirPolicy.TargetSubdir,
        null            => null,
        var v           => throw new ArgumentException($"Invalid --run-workdir-policy: '{v}'"),
    };

    internal static SolverBackend? ParseSolverBackend(string? value) => value switch
    {
        "deterministic" => SolverBackend.Deterministic,
        "annealing"     => SolverBackend.Annealing,
        null            => null,
        var v           => throw new ArgumentException($"Invalid --solver-backend: '{v}'"),
    };

    private static void PrintHelp()
    {
        Console.WriteLine("Usage: tessa run --config <path> [options]");
        Console.WriteLine();
        Console.WriteLine("Options:");
        Console.WriteLine("  --config <path>                  Path to JSON config file (required).");
        Console.WriteLine("  --seed <int>                     Optional RNG seed override.");
        Console.WriteLine("  --run-id <string>                Optional explicit run ID for workspace naming.");
        Console.WriteLine("  --run-workdir-policy <policy>    Override workspace policy (runs_subdir|target_subdir).");
        Console.WriteLine("  --solver-backend <backend>       Override solver backend (deterministic|annealing).");
    }
}
