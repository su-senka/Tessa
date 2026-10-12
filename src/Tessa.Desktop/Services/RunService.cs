using Tessa.Config;
using Tessa.Runner;

namespace Tessa.Desktop.Services;

public sealed class RunService
{
    public static AppConfig Load(string configPath, ConfigOverrides overrides) =>
        ConfigLoader.LoadConfig(configPath, overrides);

    // Runs the simulation on a worker thread; stage changes are reported as log lines.
    public static Task<RunResult> RunAsync(
        string configPath,
        ConfigOverrides overrides,
        IProgress<string> log,
        CancellationToken cancellationToken = default)
    {
        var config = ConfigLoader.LoadConfig(configPath, overrides);
        PipelineStage? lastStage = null;
        var progress = new SyncProgress<PipelineProgress>(p =>
        {
            if (p.Stage == lastStage) return;
            lastStage = p.Stage;
            log.Report($"[{p.StageNumber}/{PipelineProgress.StageCount}] {p.Message}");
        });

        return Task.Run(
            () => SimulationRunner.RunSimulation(
                config: config,
                runIdOverride: overrides.RunId,
                progress: progress,
                cancellationToken: cancellationToken),
            cancellationToken);
    }

    private sealed class SyncProgress<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }
}
