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
    public required string ResultTess { get; init; }
    public required string AuxiliaryTess { get; init; }
    public required int CellCount { get; init; }
    public required int LamellaCount { get; init; }
    public required TimeSpan Duration { get; init; }

    public string RunId => Workspace.RunId;
}
