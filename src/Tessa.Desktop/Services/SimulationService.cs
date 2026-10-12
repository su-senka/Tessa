using Tessa.Config;
using Tessa.Neper;
using Tessa.Runner;

namespace Tessa.Desktop.Services;

public sealed class SimulationService(SettingsStore settings)
{
    // Runs a simulation on a worker thread. Progress is reported on the calling (UI)
    // thread through `progress`; cancelling the token stops the run between steps.
    public Task<RunResult> RunAsync(
        AppConfig config, string? runId, bool runNeper, IProgress<PipelineProgress> progress,
        CancellationToken cancellationToken)
    {
        INeperRunner? neper = null;
        if (runNeper && settings.Current.NeperPath is { Length: > 0 } path)
            neper = new NeperProcessRunner(path);

        return Task.Run(() => SimulationRunner.RunSimulation(
            config,
            runIdOverride: runId,
            progress: progress,
            runNeper: runNeper,
            neper: neper,
            cancellationToken: cancellationToken), cancellationToken);
    }
}
