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

    [LoggerMessage(Level = LogLevel.Information, Message = "Wrote run marker: {MarkerPath}")]
    public static partial void MarkerWritten(ILogger logger, string markerPath);
}
