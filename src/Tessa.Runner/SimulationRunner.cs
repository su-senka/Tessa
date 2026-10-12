using Tessa.Config;
using Tessa.Infra;

namespace Tessa.Runner;

public static class SimulationRunner
{
    // Mirrors run_simulation(): resolves the seed, creates the run workspace, sets up the
    // run log and runs the pipeline.
    public static RunResult RunSimulation(
        AppConfig config,
        string? runIdOverride = null,
        IProgress<PipelineProgress>? progress = null,
        bool runNeper = true,
        Tessa.Neper.INeperRunner? neper = null,
        CancellationToken cancellationToken = default)
    {
        var seed = config.Seed ?? Random.Shared.Next();

        var workspace = Filesystem.CreateRunWorkspace(
            targetPath: config.TargetPath,
            runsInSubdir: config.RunWorkdirPolicy == RunWorkdirPolicy.RunsSubdir,
            configRunId: config.RunId,
            runIdOverride: runIdOverride);

        using var runLogger = RunLogger.SetupRunLogger(workspace.LogFile);
        var logger = runLogger.Logger;

        RunnerLog.RunStarting(logger, workspace.RunId);
        try
        {
            var result = Pipeline.Run(new PipelineRequest
            {
                Config = config,
                Workspace = workspace,
                Seed = seed,
                Logger = logger,
                RunNeper = runNeper,
                Neper = neper,
            }, progress, cancellationToken);

            RunnerLog.RunFinished(logger, result.Duration.TotalSeconds, result.CellCount, result.LamellaCount);
            return result;
        }
        catch (OperationCanceledException)
        {
            RunnerLog.RunCancelled(logger);
            throw;
        }
    }
}
