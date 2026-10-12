using Tessa.Config;

namespace Tessa.Cli.Commands;

internal static class ValidateConfigCommand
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

        AppConfig config;
        try
        {
            config = ConfigLoader.ValidateConfigFile(configPath);
        }
        catch (ConfigException ex)
        {
            Console.Error.WriteLine($"ERROR: {ex.Message}");
            return 2;
        }

        Console.WriteLine("Config validation passed.");
        Console.WriteLine($"  config:               {configPath}");
        Console.WriteLine($"  target_path:          {config.TargetPath}");
        Console.WriteLine($"  seed:                 {config.Seed?.ToString() ?? "null"}");
        Console.WriteLine($"  solver_backend:       {SolverBackendLabel(config.SolverBackend)}");
        Console.WriteLine($"  run_workdir_policy:   {WorkdirPolicyLabel(config.RunWorkdirPolicy)}");
        Console.WriteLine($"  run_id:               {config.RunId ?? "null"}");

        if (config.DeprecationNotices.Count > 0)
        {
            Console.WriteLine("Deprecation notices:");
            foreach (var notice in config.DeprecationNotices)
                Console.WriteLine($"  - {notice}");
        }

        return 0;
    }

    internal static string SolverBackendLabel(SolverBackend backend) => backend switch
    {
        SolverBackend.Deterministic => "deterministic",
        SolverBackend.Annealing     => "annealing",
        _                           => backend.ToString().ToLowerInvariant(),
    };

    internal static string WorkdirPolicyLabel(RunWorkdirPolicy policy) => policy switch
    {
        RunWorkdirPolicy.RunsSubdir   => "runs_subdir",
        RunWorkdirPolicy.TargetSubdir => "target_subdir",
        _                             => policy.ToString().ToLowerInvariant(),
    };

    private static void PrintHelp()
    {
        Console.WriteLine("Usage: tessa validate-config --config <path>");
        Console.WriteLine();
        Console.WriteLine("Options:");
        Console.WriteLine("  --config <path>  Path to JSON config file (required).");
    }
}
