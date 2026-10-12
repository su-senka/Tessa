using Microsoft.Extensions.Logging;
using Tessa.Config;
using Tessa.Infra;
using Tessa.Solver;

namespace Tessa.Runner;

public static class SimulationRunner
{
    // Mirrors run_simulation(): seeds RNG, creates workspace, sets up logging, delegates to pipeline.
    public static Dictionary<string, string> RunSimulation(
        AppConfig config,
        string projectRoot,
        string? runIdOverride = null)
    {
        var effectiveSeed = config.Seed ?? Random.Shared.Next();
        var rng = new Xoshiro256StarStar(effectiveSeed);

        var workspace = Filesystem.CreateRunWorkspace(
            projectRoot: projectRoot,
            targetPath: config.TargetPath,
            runsInSubdir: config.RunWorkdirPolicy == RunWorkdirPolicy.RunsSubdir,
            configRunId: config.RunId,
            runIdOverride: runIdOverride);

        using var runLogger = RunLogger.SetupRunLogger(
            Path.Combine(workspace.LogsDir, "run.log"));
        var logger = runLogger.Logger;

        logger.LogInformation("Starting run_id={RunId}", workspace.RunId);

        var result = Pipeline.RunPipeline(config, workspace, logger, projectRoot, rng, effectiveSeed);

        result["log_file"] = Path.GetFullPath(Path.Combine(workspace.LogsDir, "run.log"));
        result["target_root"] = workspace.TargetRoot;
        result["seed"] = effectiveSeed.ToString();

        return result;
    }
}
