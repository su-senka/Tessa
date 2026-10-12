using Tessa.Config;
using Tessa.Infra;

namespace Tessa.Solver;

public sealed record SolverRequest
{
    public required AppConfig Config { get; init; }
    public required RunWorkspace Workspace { get; init; }
    public required string ProjectRoot { get; init; }
    // RNG is injected from Runner so that concurrent runs don't share global state.
    public required Xoshiro256StarStar Rng { get; init; }
    // Null/empty → solver returns early with a "ready but no cells" status.
    // Phase 7 wires this to real cells for both backends (fixing the Python annealing bug).
    public IReadOnlyList<Cell>? Cells { get; init; }
}
