using Microsoft.Extensions.Logging;

namespace Tessa.Runner;

// Source-generated log messages for the run log.
internal static partial class RunnerLog
{
    [LoggerMessage(Level = LogLevel.Information, Message = "Starting run_id={RunId}")]
    public static partial void RunStarting(ILogger logger, string runId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Entering simulation pipeline")]
    public static partial void PipelineStarting(ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "{Message}")]
    public static partial void Stage(ILogger logger, string message);

    [LoggerMessage(Level = LogLevel.Information, Message = "Selected solver backend: {Backend}")]
    public static partial void SolverSelected(ILogger logger, string backend);

    [LoggerMessage(Level = LogLevel.Information, Message = "Stage {Number}/{Count}: {Description}")]
    public static partial void StageStarted(ILogger logger, int number, int count, string description);

    [LoggerMessage(Level = LogLevel.Information, Message = "Boundary mismatch {Initial:G4} -> {Final:G4} ({Accepted} of {Moves} moves accepted)")]
    public static partial void MismatchSearched(ILogger logger, double initial, double final, int accepted, int moves);

    [LoggerMessage(Level = LogLevel.Information, Message = "Wrote run manifest: {ManifestPath}")]
    public static partial void ManifestWritten(ILogger logger, string manifestPath);

    [LoggerMessage(Level = LogLevel.Information, Message = "Run finished in {Seconds:0.000} s: {Cells} cells, {Lamellae} lamellae")]
    public static partial void RunFinished(ILogger logger, double seconds, int cells, int lamellae);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Neper's version could not be read (neper --version); writing its inputs for Neper <= 6")]
    public static partial void NeperVersionUnknown(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Run cancelled")]
    public static partial void RunCancelled(ILogger logger);
}
