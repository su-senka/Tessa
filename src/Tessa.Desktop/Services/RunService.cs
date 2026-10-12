using System.Diagnostics;
using Tessa.Config;
using Tessa.Runner;

namespace Tessa.Desktop.Services;

public sealed record RunOutcome(
    IReadOnlyDictionary<string, string> Result,
    TimeSpan Duration);

public sealed class RunService
{
    public static AppConfig Load(string configPath, ConfigOverrides overrides) =>
        ConfigLoader.LoadConfig(configPath, overrides);

    public static async Task<RunOutcome> RunAsync(
        string configPath,
        ConfigOverrides overrides,
        string projectRoot,
        IProgress<string> log)
    {
        var config = ConfigLoader.LoadConfig(configPath, overrides);

        // The workspace (and its run.log) is created inside RunSimulation, so the tail
        // watches the target root rather than duplicating the workspace naming rules.
        Directory.CreateDirectory(config.TargetPath);
        var since = DateTime.UtcNow.AddSeconds(-2);

        using var tailStop = new CancellationTokenSource();
        var tail = Task.Run(() => TailRunLogAsync(config.TargetPath, since, log, tailStop.Token));

        var stopwatch = Stopwatch.StartNew();
        try
        {
            var result = await Task.Run(() => SimulationRunner.RunSimulation(
                config: config,
                projectRoot: projectRoot,
                runIdOverride: overrides.RunId));

            stopwatch.Stop();
            return new RunOutcome(result, stopwatch.Elapsed);
        }
        finally
        {
            await Task.Delay(250);
            tailStop.Cancel();
            await tail;
        }
    }

    private static async Task TailRunLogAsync(
        string targetPath,
        DateTime since,
        IProgress<string> log,
        CancellationToken stop)
    {
        string? logPath = null;
        while (logPath is null)
        {
            if (stop.IsCancellationRequested) return;
            logPath = NewestRunLog(targetPath, since);
            if (logPath is null) await Task.Delay(120, CancellationToken.None);
        }

        using var stream = new FileStream(
            logPath, FileMode.Open, FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream, detectEncodingFromByteOrderMarks: true);

        while (true)
        {
            if (await reader.ReadLineAsync(CancellationToken.None) is { } line)
            {
                log.Report(line);
                continue;
            }

            if (stop.IsCancellationRequested) break;
            await Task.Delay(100, CancellationToken.None);
        }

        while (await reader.ReadLineAsync(CancellationToken.None) is { } remaining)
            log.Report(remaining);
    }

    private static string? NewestRunLog(string targetPath, DateTime since)
    {
        if (!Directory.Exists(targetPath)) return null;

        return Directory
            .EnumerateFiles(targetPath, "run.log", SearchOption.AllDirectories)
            .Select(path => new FileInfo(path))
            .Where(file => file.LastWriteTimeUtc >= since)
            .OrderByDescending(file => file.LastWriteTimeUtc)
            .FirstOrDefault()?.FullName;
    }
}
