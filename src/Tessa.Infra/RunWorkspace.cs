namespace Tessa.Infra;

public sealed record RunWorkspace
{
    public required string TargetRoot { get; init; }
    public required string WorkspaceDir { get; init; }
    public required string ArtifactsDir { get; init; }
    public required string LogsDir { get; init; }
    public required string RunId { get; init; }

    public string LogFile => Path.Combine(LogsDir, "run.log");

    // Path relative to the workspace, with forward slashes (for manifests).
    public string Relative(string path) =>
        Path.GetRelativePath(WorkspaceDir, path).Replace(Path.DirectorySeparatorChar, '/');
}
