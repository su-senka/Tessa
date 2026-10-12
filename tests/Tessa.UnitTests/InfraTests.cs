using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
using Tessa.Infra;
using Xunit;

namespace Tessa.UnitTests;

public class InfraTests : IDisposable
{
    private readonly string _tempRoot;

    public InfraTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        Directory.CreateDirectory(_tempRoot);
    }

    public void Dispose() => Directory.Delete(_tempRoot, recursive: true);

    // ---- workspace ----

    [Fact]
    public void WorkspaceCreatesArtifactsAndLogs()
    {
        var ws = Filesystem.CreateRunWorkspace(
            projectRoot: _tempRoot,
            targetPath: Path.Combine(_tempRoot, "result"),
            runsInSubdir: true);

        Assert.True(Directory.Exists(ws.ArtifactsDir));
        Assert.True(Directory.Exists(ws.LogsDir));
        Assert.False(string.IsNullOrEmpty(ws.RunId));
    }

    [Fact]
    public void WorkspaceRunsSubdirLayout()
    {
        var targetPath = Path.Combine(_tempRoot, "result");
        var ws = Filesystem.CreateRunWorkspace(_tempRoot, targetPath, runsInSubdir: true);

        // workspace should be under target/runs/{runId}
        Assert.StartsWith(Path.Combine(ws.TargetRoot, "runs"), ws.WorkspaceDir);
        Assert.EndsWith(ws.RunId, ws.WorkspaceDir);
    }

    [Fact]
    public void WorkspaceTargetSubdirLayout()
    {
        var targetPath = Path.Combine(_tempRoot, "result");
        var ws = Filesystem.CreateRunWorkspace(_tempRoot, targetPath, runsInSubdir: false);

        // workspace should be directly under target/{runId}
        Assert.Equal(Path.Combine(ws.TargetRoot, ws.RunId), ws.WorkspaceDir);
    }

    [Fact]
    public void WorkspaceRunIdOverrideApplied()
    {
        var ws = Filesystem.CreateRunWorkspace(_tempRoot, _tempRoot, runsInSubdir: true,
            runIdOverride: "my-run-1");
        Assert.Equal("my-run-1", ws.RunId);
    }

    [Fact]
    public void SanitizeRunIdReplacesSpecialChars()
    {
        Assert.Equal("hello-world-1", Filesystem.SanitizeRunId("hello world/1"));
    }

    [Fact]
    public void SanitizeRunIdStripsLeadingTrailingDashes()
    {
        Assert.Equal("foo", Filesystem.SanitizeRunId("---foo---"));
    }

    [Fact]
    public void SanitizeRunIdEmptyAfterSanitizationThrows()
    {
        Assert.Throws<ArgumentException>(() => Filesystem.SanitizeRunId("---"));
    }

    [Fact]
    public void DefaultRunIdMatchesExpectedPattern()
    {
        var id = Filesystem.DefaultRunId();
        Assert.Matches(@"^run-\d{8}T\d{6}Z-[0-9a-f]{8}$", id);
    }

    [Fact]
    public void WriteTextCreatesFileAndParentDirs()
    {
        var path = Path.Combine(_tempRoot, "subdir", "out.txt");
        Filesystem.WriteText(path, "hello");
        Assert.True(File.Exists(path));
        Assert.Equal("hello", File.ReadAllText(path));
    }

    // ---- process runner ----

    [Fact]
    public void RunCommandCapturesStdout()
    {
        // Use a cross-platform trivial command
        string[] args = RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
            ? ["cmd.exe", "/c", "echo hello"]
            : ["/bin/echo", "hello"];

        var result = ProcessRunner.RunCommand(args);
        Assert.Equal(0, result.ExitCode);
        Assert.Contains("hello", result.Stdout);
    }

    [Fact]
    public void RunCommandThrowsOnNonZeroExit()
    {
        string[] args = RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
            ? ["cmd.exe", "/c", "exit 1"]
            : ["/bin/sh", "-c", "exit 1"];

        var ex = Assert.Throws<ProcessExecutionException>(() => ProcessRunner.RunCommand(args));
        Assert.Contains("exit=1", ex.Message);
        Assert.Contains(args[0], ex.Message);
    }

    [Fact]
    public void RunCommandCheckFalseReturnsResultOnNonZero()
    {
        string[] args = RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
            ? ["cmd.exe", "/c", "exit 2"]
            : ["/bin/sh", "-c", "exit 2"];

        var result = ProcessRunner.RunCommand(args, check: false);
        Assert.Equal(2, result.ExitCode);
    }

    [Fact]
    public void RunCommandCapturesStderr()
    {
        string[] args = RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
            ? ["cmd.exe", "/c", "echo err 1>&2 && exit 1"]
            : ["/bin/sh", "-c", "echo err >&2; exit 1"];

        var ex = Assert.Throws<ProcessExecutionException>(() => ProcessRunner.RunCommand(args));
        Assert.Contains("stderr:", ex.Message);
    }

    // ---- logging ----

    [Fact]
    public void SetupRunLoggerCreatesFileWithContent()
    {
        var logPath = Path.Combine(_tempRoot, "run.log");

        using (var rl = RunLogger.SetupRunLogger(logPath))
        {
            rl.Logger.LogInformation("test message from infra");
        }

        Assert.True(File.Exists(logPath));
        var content = File.ReadAllText(logPath);
        Assert.Contains("test message from infra", content);
        Assert.Contains("INF", content); // Serilog u3 format
    }

    [Fact]
    public void TwoRunLoggersWriteToSeparateFiles()
    {
        var log1 = Path.Combine(_tempRoot, "run1.log");
        var log2 = Path.Combine(_tempRoot, "run2.log");

        using (var rl1 = RunLogger.SetupRunLogger(log1))
        using (var rl2 = RunLogger.SetupRunLogger(log2))
        {
            rl1.Logger.LogInformation("from run 1");
            rl2.Logger.LogInformation("from run 2");
        }

        Assert.Contains("from run 1", File.ReadAllText(log1));
        Assert.Contains("from run 2", File.ReadAllText(log2));
        Assert.DoesNotContain("from run 2", File.ReadAllText(log1));
    }
}
