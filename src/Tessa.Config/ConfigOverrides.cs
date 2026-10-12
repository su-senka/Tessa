namespace Tessa.Config;

public sealed record ConfigOverrides
{
    public int? Seed { get; init; }
    public string? RunId { get; init; }
    public RunWorkdirPolicy? RunWorkdirPolicy { get; init; }
    public SolverBackend? SolverBackend { get; init; }
}
