using System.Text;

namespace Tessa.Infra;

public static class Filesystem
{
    public static RunWorkspace CreateRunWorkspace(
        string projectRoot,
        string targetPath,
        bool runsInSubdir,
        string? configRunId = null,
        string? runIdOverride = null)
    {
        var runId = SanitizeRunId(runIdOverride ?? configRunId ?? DefaultRunId());
        var targetRoot = Path.GetFullPath(targetPath);

        var workspaceDir = runsInSubdir
            ? Path.Combine(targetRoot, "runs", runId)
            : Path.Combine(targetRoot, runId);

        var artifactsDir = Path.Combine(workspaceDir, "artifacts");
        var logsDir = Path.Combine(workspaceDir, "logs");

        foreach (var dir in new[] { targetRoot, workspaceDir, artifactsDir, logsDir })
            Directory.CreateDirectory(dir);

        return new RunWorkspace
        {
            ProjectRoot = Path.GetFullPath(projectRoot),
            TargetRoot = targetRoot,
            WorkspaceDir = Path.GetFullPath(workspaceDir),
            ArtifactsDir = Path.GetFullPath(artifactsDir),
            LogsDir = Path.GetFullPath(logsDir),
            RunId = runId,
        };
    }

    // Replaces any character that is not alphanumeric, '-', or '_' with '-',
    // then strips leading/trailing dashes.
    public static string SanitizeRunId(string raw)
    {
        var chars = raw.Trim().Select(c =>
            char.IsLetterOrDigit(c) || c == '-' || c == '_' ? c : '-');

        var runId = new string(chars.ToArray()).Trim('-');
        if (runId.Length == 0)
            throw new ArgumentException("run_id cannot be empty after sanitization", nameof(raw));

        return runId;
    }

    public static string DefaultRunId()
    {
        var stamp = DateTime.UtcNow.ToString("yyyyMMdd'T'HHmmss'Z'");
        var suffix = Guid.NewGuid().ToString("N")[..8];
        return $"run-{stamp}-{suffix}";
    }

    // BOM-free UTF-8 encoding for all text output (C++ tools and JSON parsers reject the BOM).
    private static readonly Encoding Utf8NoBom =
        new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    // Mirrors filesystem.write_text: creates parent dirs, writes UTF-8, returns the full path.
    public static string WriteText(string path, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content, Utf8NoBom);
        return Path.GetFullPath(path);
    }
}
