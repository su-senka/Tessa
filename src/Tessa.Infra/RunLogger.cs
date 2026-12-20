using System.Globalization;
using System.Text;
using Microsoft.Extensions.Logging;
using Serilog;
using Serilog.Extensions.Logging;
using ILogger = Microsoft.Extensions.Logging.ILogger;

namespace Tessa.Infra;

// Per-run logger backed by a Serilog file sink, exposed as MEL ILogger.
// Disposing releases the file handle — callers must dispose after each run.
// The UUID suffix in the category name preserves the Python intent of never
// accumulating handlers across runs in the same process.
public sealed class RunLogger : IDisposable
{
    private readonly SerilogLoggerFactory _factory;
    private bool _disposed;

    public ILogger Logger { get; }

    public RunLogger(string logFilePath)
    {
        var serilog = new LoggerConfiguration()
            .MinimumLevel.Information()
            .WriteTo.File(
                logFilePath,
                outputTemplate: "{Timestamp:yyyy-MM-dd HH:mm:ss} {Level:u3} {Message:lj}{NewLine}{Exception}",
                formatProvider: CultureInfo.InvariantCulture,
                encoding: new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
                flushToDiskInterval: TimeSpan.Zero)
            .CreateLogger();

        _factory = new SerilogLoggerFactory(serilog, dispose: true);
        Logger = _factory.CreateLogger($"tessa.run.{Guid.NewGuid():N}");
    }

    public static RunLogger SetupRunLogger(string logFilePath) => new(logFilePath);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _factory.Dispose();
    }
}
