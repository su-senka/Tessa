using Tessa.Config;

namespace Tessa.Solver;

public sealed record SolverSettings(int MaxLamellaePerCell, PlacementRules PlacementRules = PlacementRules.Tessa);

public sealed record SolverRequest
{
    // Cells are updated in place: the solver assigns each cell's Lamellae.
    public required IReadOnlyList<Cell> Cells { get; init; }
    public required SolverSettings Settings { get; init; }

    // The single random stream of the run; cells are processed in order, so a seed
    // reproduces the run exactly.
    public required Xoshiro256StarStar Rng { get; init; }

    // Reports the number of cells processed so far.
    public IProgress<int>? Progress { get; init; }
    public CancellationToken CancellationToken { get; init; }
}
