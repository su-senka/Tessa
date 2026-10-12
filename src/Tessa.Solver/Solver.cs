namespace Tessa.Solver;

public abstract class Solver
{
    public abstract string Backend { get; }
    public abstract SolverResult Solve(SolverRequest request);
}
