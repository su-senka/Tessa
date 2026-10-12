using Tessa.Config;

namespace Tessa.Solver;

public static class SolverFactory
{
    public static Solver Build(SolverBackend backend) => backend switch
    {
        SolverBackend.Deterministic => new DeterministicSolver(),
        SolverBackend.Annealing => new AnnealingSolver(),
        _ => throw new ArgumentOutOfRangeException(nameof(backend), $"Unsupported solver backend: {backend}"),
    };
}
