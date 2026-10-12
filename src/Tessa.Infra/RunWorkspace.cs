namespace Tessa.Infra;

public sealed record RunWorkspace
{
    public required string ProjectRoot { get; init; }
    public required string TargetRoot { get; init; }
    public required string WorkspaceDir { get; init; }
    public required string ArtifactsDir { get; init; }
    public required string LogsDir { get; init; }
    public required string RunId { get; init; }
}
