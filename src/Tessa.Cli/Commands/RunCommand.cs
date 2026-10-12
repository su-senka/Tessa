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

        if (!config.Model.IsReferenceModel)
            Console.WriteLine("Model options differ from the reference model; see run.json.");

        // Ctrl+C stops the run between steps instead of killing the process.
        using var cancellation = new CancellationTokenSource();
        ConsoleCancelEventHandler onCancel = (_, e) =>
        {
            e.Cancel = true;
            cancellation.Cancel();
        };
        Console.CancelKeyPress += onCancel;

        RunResult result;
        try
        {
            result = SimulationRunner.RunSimulation(
                config: config,
                runIdOverride: runId,
                progress: new StageProgressPrinter(),
                runNeper: !ArgParser.HasFlag(flags, "--no-neper"),
                cancellationToken: cancellation.Token);
        }
        catch (OperationCanceledException)
        {
            Console.Error.WriteLine("Run cancelled.");
            return 130;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"ERROR: Run failed: {ex.Message}");
            return 1;
        }
        finally
        {
            Console.CancelKeyPress -= onCancel;
        }

        var ws = result.Workspace;
        Console.WriteLine("Run completed.");
        Console.WriteLine($"  run_id:          {result.RunId}");
        Console.WriteLine($"  seed:            {result.Seed}");
        Console.WriteLine($"  solver_backend:  {ValidateConfigCommand.SolverBackendLabel(result.Solver.Backend)}");
        Console.WriteLine($"  solver_status:   {result.Solver.Status}");
        Console.WriteLine($"  cells:           {result.CellCount}");
        Console.WriteLine($"  lamellae:        {result.LamellaCount}");
        Console.WriteLine($"  duration:        {result.Duration.TotalSeconds.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)} s");
        Console.WriteLine($"  workspace_dir:   {ws.WorkspaceDir}");
        Console.WriteLine($"  results_file:    {result.ResultsFile}");
        Console.WriteLine($"  two_scale_tess:  {result.TwoScaleTess ?? "(Neper not run; inputs in artifacts/neper)"}");
        Console.WriteLine($"  manifest_file:   {result.ManifestFile}");
        Console.WriteLine($"  log_file:        {ws.LogFile}");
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

    // Prints one line per pipeline stage to stderr (stdout stays the result summary).
    private sealed class StageProgressPrinter : IProgress<PipelineProgress>
    {
        private PipelineStage? _last;

        public void Report(PipelineProgress value)
        {
            if (_last == value.Stage) return;
            _last = value.Stage;
            Console.Error.WriteLine($"[{value.StageNumber}/{PipelineProgress.StageCount}] {value.Message}");
        }
    }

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
        Console.WriteLine("  --no-neper                       Write the Neper input files but don't run Neper.");
    }
}
