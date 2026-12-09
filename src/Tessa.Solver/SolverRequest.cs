using Tessa.Infra;
using Tessa.Config;

namespace Tessa.Solver;

public sealed record SolverSettings(
    int MaxLamellaePerCell,
    PlacementRules PlacementRules = PlacementRules.Tessa,
    RandomStreams RandomStreams = RandomStreams.Shared,
    LamellaOptions? Lamellae = null)
{
    // The lamella model options (the reference model when not given).
    public LamellaOptions LamellaModel => Lamellae ?? LamellaOptions.Default;

    // The settings a run's config asks for.
    public static SolverSettings For(AppConfig config) =>
        new(config.MaxLamellaePerCell, config.Model.PlacementRules, config.Model.RandomStreams, config.Model.Lamellae);
}

public sealed record SolverRequest
{
    // Cells are updated in place: the solver assigns each cell's Lamellae.
    public required IReadOnlyList<Cell> Cells { get; init; }
    public required SolverSettings Settings { get; init; }

    // The random stream of the run, seeded from the run's seed. With RandomStreams.Shared
    // the cells draw from it in order; with PerGrain cell i draws from a copy jumped i + 1
    // times. Either way a seed reproduces the run exactly.
    public required Xoshiro256StarStar Rng { get; init; }

    // Upper bound on the threads used with RandomStreams.PerGrain (0: all cores). The result
    // does not depend on it.
    public int MaxThreads { get; init; }

    // Reports the number of cells processed so far.
    public IProgress<int>? Progress { get; init; }
    public CancellationToken CancellationToken { get; init; }
}
