using Tessa.Crystallography;
using Tessa.Elasticity;
using Tessa.Solver;
using Tessa.Voronoi;

namespace Tessa.Runner;

// TSED-lin: the linear-elastic total strain energy density of a run's lamellae, from the
// FFT solver (Tessa.Elasticity.SpectralSolver) on an n³ voxel grid of the unit cube. A
// validator for the boundary mismatch, not the paper's TSED: no plasticity, periodic
// boundary conditions with zero mean stress (the cube deforms freely), and no external load,
// so all energy comes from the lamella eigenstrains being incompatible with their
// surroundings.
//
// A voxel belongs to the Laguerre cell whose power distance |x − g|² − r² to its centre is
// smallest, and to a lamella when (x − g)·n lies in one of the cell's lamella intervals.
// Matrix voxels have the grain's orientation, lamella voxels the twin orientation and the
// eigenstrain E_L (Eq. 3.4, TwinningParameters.LamellaEigenstrains); both the cubic
// stiffness of B2 austenite.
public static class LinearTsed
{
    // Cubic B2 NiTi elastic constants (GPa), Mercier et al., J. Appl. Phys. 51 (1980) 1833.
    public sealed record Options
    {
        public int Grid { get; init; } = 64;
        public double C11 { get; init; } = 162;
        public double C12 { get; init; } = 129;
        public double C44 { get; init; } = 34;
        public double Tolerance { get; init; } = 1e-5;
    }

    // Energy densities in MJ/m³ (= MPa): over the whole cube, over its lamella and matrix
    // voxels, and the same over the core [1/8, 7/8]³ only, away from the cube's faces, where
    // the periodic boundary conditions differ most from the paper's.
    public sealed record Result(
        int Grid, int Iterations, bool Converged,
        double Total, double Lamella, double Matrix,
        double CoreTotal, double CoreLamella, double CoreMatrix,
        double LamellaFraction);

    public static Result Compute(string runDirectory, Options? options = null, CancellationToken cancellationToken = default)
    {
        var (_, inputs, twinning, cells) = Pipeline.LoadRun(runDirectory);
        return Compute(inputs, twinning, cells, options ?? new Options(), cancellationToken);
    }

    internal static Result Compute(SimulationInputs inputs, TwinningParameters twinning, IReadOnlyList<Cell> cells,
        Options options, CancellationToken cancellationToken = default)
    {
        int n = options.Grid;
        var (cellOf, lamella) = Voxelise(inputs, cells, n);

        // Phases: 2·cell (matrix) and 2·cell + 1 (lamella).
        var phases = new SpectralSolver.Phase[2 * cells.Count];
        var zero = new double[6];
        var used = new HashSet<int>(cellOf);
        for (int c = 0; c < cells.Count; c++)
        {
            if (!used.Contains(c))
            {
                phases[2 * c] = phases[2 * c + 1] = new SpectralSolver.Phase(Stiffness.Isotropic(1, 1), zero);
                continue;
            }
            var o = inputs.Orientations[c];
            phases[2 * c] = new SpectralSolver.Phase(Stiffness.Cubic(options.C11, options.C12, options.C44, Stiffness.Orientation(o[0], o[1], o[2])), zero);
            var t = twinning.LamellaOrientations[c];
            var e = twinning.LamellaEigenstrains[c];
            phases[2 * c + 1] = new SpectralSolver.Phase(
                Stiffness.Cubic(options.C11, options.C12, options.C44, Stiffness.Orientation(t[0], t[1], t[2])),
                Mandel.FromTensor(e[0], e[1], e[2], e[3], e[4], e[5]));
        }
        // Unused phases must not widen the reference medium.
        var phaseOf = new int[cellOf.Length];
        for (int v = 0; v < phaseOf.Length; v++) phaseOf[v] = 2 * cellOf[v] + (lamella[v] ? 1 : 0);
        var present = phaseOf.Distinct().Order().ToArray();
        var index = new Dictionary<int, int>();
        for (int k = 0; k < present.Length; k++) index[present[k]] = k;
        var compact = present.Select(p => phases[p]).ToArray();
        for (int v = 0; v < phaseOf.Length; v++) phaseOf[v] = index[phaseOf[v]];

        var solution = SpectralSolver.Solve(n, phaseOf, compact, new SpectralSolver.Options { Tolerance = options.Tolerance }, cancellationToken);
        const double MegaPerGiga = 1000; // GPa · strain² → MJ/m³
        double Mean(Func<int, bool> include) => MegaPerGiga * solution.Mean(include);
        bool Core(int v)
        {
            int i = v / (n * n), j = v / n % n, k = v % n, lo = n / 8, hi = n - n / 8;
            return i >= lo && i < hi && j >= lo && j < hi && k >= lo && k < hi;
        }
        return new Result(n, solution.Iterations, solution.Converged,
            Mean(_ => true), Mean(v => lamella[v]), Mean(v => !lamella[v]),
            Mean(Core), Mean(v => Core(v) && lamella[v]), Mean(v => Core(v) && !lamella[v]),
            lamella.Count(x => x) / (double)lamella.Length);
    }

    // Per voxel (index (i·n + j)·n + k, centre ((i, j, k) + ½)/n): its Laguerre cell and
    // whether it lies in one of that cell's lamellae.
    internal static (int[] Cell, bool[] Lamella) Voxelise(SimulationInputs inputs, IReadOnlyList<Cell> cells, int n)
    {
        var polyhedra = CellPolyhedra.Compute(inputs.Generators, inputs.Radii);
        var candidates = Enumerable.Range(0, inputs.Radii.Count).Where(c => !polyhedra.IsEmpty(c)).ToArray();
        var g = inputs.Generators;
        var cellOf = new int[n * n * n];
        var lamella = new bool[n * n * n];
        Parallel.For(0, n, i =>
        {
            double x = (i + 0.5) / n;
            for (int j = 0; j < n; j++)
            {
                double y = (j + 0.5) / n;
                for (int k = 0; k < n; k++)
                {
                    double z = (k + 0.5) / n;
                    int best = -1;
                    double bestPower = double.PositiveInfinity;
                    foreach (int c in candidates)
                    {
                        double dx = x - g[c][0], dy = y - g[c][1], dz = z - g[c][2];
                        double power = dx * dx + dy * dy + dz * dz - inputs.Radii[c] * inputs.Radii[c];
                        if (power < bestPower) { bestPower = power; best = c; }
                    }
                    int v = (i * n + j) * n + k;
                    cellOf[v] = best;
                    var cell = cells[best];
                    if (cell.Lamellae.Count == 0) continue;
                    var normal = cell.TwinningNormal;
                    double length = Math.Sqrt(normal[0] * normal[0] + normal[1] * normal[1] + normal[2] * normal[2]);
                    double t = ((x - g[best][0]) * normal[0] + (y - g[best][1]) * normal[1] + (z - g[best][2]) * normal[2]) / length;
                    foreach (var l in cell.Lamellae)
                        if (t >= l.Center - l.Width && t <= l.Center + l.Width) { lamella[v] = true; break; }
                }
            }
        });
        return (cellOf, lamella);
    }
}
