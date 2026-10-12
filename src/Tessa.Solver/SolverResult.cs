using Tessa.Config;

namespace Tessa.Solver;

public sealed record SolverResult(SolverBackend Backend, string Status, string Details);
