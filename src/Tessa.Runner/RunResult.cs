using Tessa.Infra;
using Tessa.Solver;

namespace Tessa.Runner;

public sealed record RunResult
{
    public required RunWorkspace Workspace { get; init; }
    public required int Seed { get; init; }
    public required SolverResult Solver { get; init; }
    public required string ResultsFile { get; init; }
    public required string ManifestFile { get; init; }
    // small.tess (grains) and 2scale.tess (grains split into lamellae); null when Neper
    // was not run.
    public string? SmallTess { get; init; }
    public string? TwoScaleTess { get; init; }
    public required int TwoScaleGrains { get; init; }
    public required int CellCount { get; init; }
    public required int LamellaCount { get; init; }
    public required TimeSpan Duration { get; init; }

    public string RunId => Workspace.RunId;
}
