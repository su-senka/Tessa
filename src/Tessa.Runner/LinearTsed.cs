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
//
// LaminateVoxels (opt-in): a voxel inside one grain that its lamella interfaces cut is the
// exact rank-one laminate of matrix and lamella (all of a grain's lamellae are parallel), with
// the voxel's exact lamella volume fraction (Laminate). Lamellae thinner than a voxel are then
// represented instead of appearing or vanishing with the voxel centres. Grain boundaries are
// still voxelised by the centre.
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
        public bool LaminateVoxels { get; init; }

        // The rotated-scheme Green operator (SpectralSolver.Options.Rotated).
        public bool RotatedScheme { get; init; }

        // Keep the per-voxel fields in Result.Fields (per-grain statistics).
        public bool KeepFields { get; init; }
    }

    // Energy densities in MJ/m³ (= MPa): over the whole cube, over its lamella and matrix
    // voxels, and the same over the core [1/8, 7/8]³ only, away from the cube's faces, where
    // the periodic boundary conditions differ most from the paper's.
    public sealed record Result(
        int Grid, int Iterations, bool Converged,
        double Total, double Lamella, double Matrix,
        double CoreTotal, double CoreLamella, double CoreMatrix,
        double LamellaFraction)
    {
        // Per voxel (with Options.KeepFields): Laguerre cell, lamella volume share,
        // and energy density (MJ/m³) in the matrix and lamella parts.
        public Fields? Fields { get; init; }
    }

    public sealed record Fields(int[] Cell, double[] LamellaShare, double[] MatrixEnergy, double[] LamellaEnergy);

    public static Result Compute(string runDirectory, Options? options = null, CancellationToken cancellationToken = default)
    {
        var (_, inputs, twinning, cells) = Pipeline.LoadSlabRun(runDirectory);
        return Compute(inputs, twinning, cells, options ?? new Options(), cancellationToken);
    }

    internal static Result Compute(SimulationInputs inputs, TwinningParameters twinning, IReadOnlyList<Cell> cells,
        Options options, CancellationToken cancellationToken = default)
    {
        int n = options.Grid;
        var (cellOf, lamella) = Voxelise(inputs, cells, n);
        var share = options.LaminateVoxels ? LamellaShares(inputs, cells, cellOf, n) : lamella.Select(x => x ? 1.0 : 0.0).ToArray();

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
        var compact = present.Select(p => phases[p]).ToList();
        for (int v = 0; v < phaseOf.Length; v++) phaseOf[v] = index[phaseOf[v]];
        // Mixed voxels: one laminate phase each.
        var laminates = new Dictionary<int, Laminate>();
        if (options.LaminateVoxels)
            for (int v = 0; v < phaseOf.Length; v++)
            {
                double f = share[v];
                if (f <= 0 || f >= 1) continue;
                int c = cellOf[v];
                var laminate = new Laminate(phases[2 * c], phases[2 * c + 1], f, cells[c].TwinningNormal);
                laminates[v] = laminate;
                phaseOf[v] = compact.Count;
                compact.Add(laminate.Effective);
            }

        var solution = SpectralSolver.Solve(n, phaseOf, compact, new SpectralSolver.Options { Tolerance = options.Tolerance, Rotated = options.RotatedScheme }, cancellationToken);
        const double MegaPerGiga = 1000; // GPa · strain² → MJ/m³
        double Mean(Func<int, bool> include) => MegaPerGiga * solution.Mean(include);
        bool Core(int v)
        {
            int i = v / (n * n), j = v / n % n, k = v % n, lo = n / 8, hi = n - n / 8;
            return i >= lo && i < hi && j >= lo && j < hi && k >= lo && k < hi;
        }
        // Energy per voxel split into its matrix and lamella parts (densities of each part).
        var matrixEnergy = new double[cellOf.Length];
        var lamellaEnergy = new double[cellOf.Length];
        Parallel.For(0, n, i =>
        {
            Span<double> e = stackalloc double[6];
            for (int v = i * n * n; v < (i + 1) * n * n; v++)
            {
                if (laminates.TryGetValue(v, out var laminate))
                {
                    for (int a = 0; a < 6; a++) e[a] = solution.Strain[a][v];
                    var (wa, wb, _) = laminate.Evaluate(e);
                    matrixEnergy[v] = MegaPerGiga * wa;
                    lamellaEnergy[v] = MegaPerGiga * wb;
                }
                else if (share[v] >= 1) lamellaEnergy[v] = MegaPerGiga * solution.EnergyDensity[v];
                else matrixEnergy[v] = MegaPerGiga * solution.EnergyDensity[v];
            }
        });
        // Volume-weighted means: the lamella part of voxel v has volume share[v].
        double Weighted(Func<int, bool> include, bool lamellaPart)
        {
            double sum = 0, volume = 0;
            for (int v = 0; v < share.Length; v++)
            {
                if (!include(v)) continue;
                double w = lamellaPart ? share[v] : 1 - share[v];
                sum += w * (lamellaPart ? lamellaEnergy[v] : matrixEnergy[v]);
                volume += w;
            }
            return volume > 0 ? sum / volume : double.NaN;
        }
        // Without laminate voxels the parts are plain voxel means (as before the option existed,
        // to the last digit).
        bool laminated = options.LaminateVoxels;
        return new Result(n, solution.Iterations, solution.Converged,
            Mean(_ => true),
            laminated ? Weighted(_ => true, true) : Mean(v => lamella[v]),
            laminated ? Weighted(_ => true, false) : Mean(v => !lamella[v]),
            Mean(Core),
            laminated ? Weighted(Core, true) : Mean(v => Core(v) && lamella[v]),
            laminated ? Weighted(Core, false) : Mean(v => Core(v) && !lamella[v]),
            laminated ? share.Average() : lamella.Count(x => x) / (double)lamella.Length)
        {
            Fields = options.KeepFields ? new Fields(cellOf, share, matrixEnergy, lamellaEnergy) : null,
        };
    }

    // Per voxel, the share of its volume in its cell's lamellae, exactly (the voxel taken as
    // lying in the cell of its centre): the distribution of t = (x − g)·n over the voxel cube is
    // that of a sum of three uniforms (BoxSpline).
    internal static double[] LamellaShares(SimulationInputs inputs, IReadOnlyList<Cell> cells, int[] cellOf, int n)
    {
        var share = new double[cellOf.Length];
        double h = 1.0 / n;
        var g = inputs.Generators;
        Parallel.For(0, n, i =>
        {
            double x = (i + 0.5) / n;
            for (int j = 0; j < n; j++)
            {
                double y = (j + 0.5) / n;
                for (int k = 0; k < n; k++)
                {
                    int v = (i * n + j) * n + k;
                    var cell = cells[cellOf[v]];
                    if (cell.Lamellae.Count == 0) continue;
                    double z = (k + 0.5) / n;
                    var normal = cell.TwinningNormal;
                    double length = Math.Sqrt(normal[0] * normal[0] + normal[1] * normal[1] + normal[2] * normal[2]);
                    double n0 = normal[0] / length, n1 = normal[1] / length, n2 = normal[2] / length;
                    var c = g[cellOf[v]];
                    double t = (x - c[0]) * n0 + (y - c[1]) * n1 + (z - c[2]) * n2;
                    var box = new BoxSpline(Math.Abs(n0) * h, Math.Abs(n1) * h, Math.Abs(n2) * h);
                    double low = t - box.Span / 2, total = 0;
                    foreach (var l in cell.Lamellae)
                        total += box.Cdf(l.Center + l.Width - low) - box.Cdf(l.Center - l.Width - low);
                    share[v] = Math.Clamp(total, 0, 1);
                }
            }
        });
        return share;
    }

    // The CDF of U₀ + U₁ + U₂ with U_i uniform on [0, a_i] (a_i ≥ 0): inclusion–exclusion over
    // the box corners, with widths below 1e-9 of the largest dropped (a lower-dimensional box).
    internal readonly struct BoxSpline
    {
        private readonly double[] _a;

        public BoxSpline(double a0, double a1, double a2)
        {
            double max = Math.Max(a0, Math.Max(a1, a2));
            _a = new[] { a0, a1, a2 }.Where(a => a > 1e-9 * max).ToArray();
            Span = a0 + a1 + a2;
        }

        public double Span { get; }

        public double Cdf(double s)
        {
            if (s <= 0) return 0;
            if (s >= Span) return 1;
            int d = _a.Length;
            double sum = 0;
            for (int mask = 0; mask < 1 << d; mask++)
            {
                double shift = 0;
                int bits = 0;
                for (int q = 0; q < d; q++)
                    if ((mask & (1 << q)) != 0) { shift += _a[q]; bits++; }
                double r = s - shift;
                if (r <= 0) continue;
                double p = d == 3 ? r * r * r : d == 2 ? r * r : r;
                sum += (bits % 2 == 0 ? 1 : -1) * p;
            }
            double volume = 1;
            foreach (var a in _a) volume *= a;
            double factorial = d == 3 ? 6 : d == 2 ? 2 : 1;
            return Math.Clamp(sum / (factorial * volume), 0, 1);
        }
    }

    // One grain's energy (MJ/m³; the means over its voxels, its matrix and lamella parts, and
    // its largest voxel value, which grows with the grid at sharp lamella ends) with the
    // attributes that might explain it: geometry, lamellae, and its boundaries (exact geometry).
    // TerminationShare: share of its boundary area covered by its own lamellae (where they end);
    // MeetingShare: share where its lamellae meet a neighbour's; MismatchMeanSquare: the
    // eigenstrain jump on its faces (BoundaryMismatch); disorientations to the neighbours in
    // degrees (area-weighted mean, maximum). Inner: the run's inner cells (in the paper's setup
    // those meeting the cube, not those inside it); InCube: the Laguerre cell lies inside the cube
    // (no face on its walls), so its voxels are the whole grain; InCore: all its vertices lie in
    // [1/8, 7/8]³, away from the periodic faces, where the energy is least affected by them.
    public sealed record Grain(
        int Cell, bool Inner, bool InCube, bool InCore, double Volume, double VoxelVolume, double TargetFraction, double LamellaShare, int Lamellae,
        double Propensity, double Energy, double MatrixEnergy, double LamellaEnergy, double MaxEnergy,
        int Neighbours, double BoundaryArea, double TerminationShare, double MeetingShare, double MismatchMeanSquare,
        double MeanDisorientation, double MaxDisorientation);

    // Mean energy density and lamella share over the k³ equal sub-cubes of the cube (index
    // (i, j, k) along x, y, z), from a result computed with Options.KeepFields. Boundary: how
    // many of the sub-cube's indices lie on the cube's faces (0 interior … 3 corner).
    public sealed record Block(int I, int J, int K, int Boundary, double Energy, double LamellaShare);

    public static IReadOnlyList<Block> Blocks(Result result, int k)
    {
        var fields = result.Fields ?? throw new ArgumentException("Compute with KeepFields.", nameof(result));
        int n = result.Grid;
        if (k < 1 || n % k != 0) throw new ArgumentOutOfRangeException(nameof(k), $"The grid {n} must be a multiple of {k}.");
        int b = n / k;
        var sum = new double[k * k * k];
        var share = new double[k * k * k];
        for (int i = 0; i < n; i++)
            for (int j = 0; j < n; j++)
                for (int l = 0; l < n; l++)
                {
                    int v = (i * n + j) * n + l, q = (i / b * k + j / b) * k + l / b;
                    double f = fields.LamellaShare[v];
                    sum[q] += (1 - f) * fields.MatrixEnergy[v] + f * fields.LamellaEnergy[v];
                    share[q] += f;
                }
        var blocks = new List<Block>();
        double count = (double)b * b * b;
        for (int i = 0; i < k; i++)
            for (int j = 0; j < k; j++)
                for (int l = 0; l < k; l++)
                {
                    int q = (i * k + j) * k + l;
                    int boundary = (i == 0 || i == k - 1 ? 1 : 0) + (j == 0 || j == k - 1 ? 1 : 0) + (l == 0 || l == k - 1 ? 1 : 0);
                    blocks.Add(new Block(i, j, l, k == 1 ? 0 : boundary, sum[q] / count, share[q] / count));
                }
        return blocks;
    }

    // TSED-lin of a finished run with one row per grain that has voxels.
    public static (Result Result, IReadOnlyList<Grain> Grains) ComputeGrains(string runDirectory, Options? options = null,
        CancellationToken cancellationToken = default)
    {
        var (_, inputs, twinning, cells) = Pipeline.LoadSlabRun(runDirectory);
        var result = Compute(inputs, twinning, cells, (options ?? new Options()) with { KeepFields = true }, cancellationToken);
        var (contacts, mismatches) = Pipeline.BoundaryAnalysis(runDirectory);
        var fields = result.Fields!;
        int count = cells.Count;
        var voxels = new int[count];
        var sum = new double[count];
        var matrixSum = new double[count];
        var lamellaSum = new double[count];
        var matrixVolume = new double[count];
        var lamellaVolume = new double[count];
        var max = new double[count];
        for (int v = 0; v < fields.Cell.Length; v++)
        {
            int c = fields.Cell[v];
            double f = fields.LamellaShare[v];
            double w = (1 - f) * fields.MatrixEnergy[v] + f * fields.LamellaEnergy[v];
            voxels[c]++;
            sum[c] += w;
            matrixSum[c] += (1 - f) * fields.MatrixEnergy[v];
            lamellaSum[c] += f * fields.LamellaEnergy[v];
            matrixVolume[c] += 1 - f;
            lamellaVolume[c] += f;
            max[c] = Math.Max(max[c], w);
        }
        var matrices = inputs.Orientations.Select(CubicDisorientation.Matrix).ToArray();
        var polyhedra = CellPolyhedra.Compute(inputs.Generators, inputs.Radii);
        bool InCube(int c) => !polyhedra.IsEmpty(c) && polyhedra.FacesOf(c).All(f => f.Neighbor >= 0);
        bool InCore(int c)
        {
            if (!InCube(c)) return false;
            var v = polyhedra.VerticesOf(c);
            for (int i = 0; i < v.Length; i++)
                if (v[i] < 0.125 || v[i] > 0.875) return false;
            return true;
        }
        var area = new double[count];
        var own = new double[count];
        var both = new double[count];
        var disorientationArea = new double[count];
        var maxDisorientation = new double[count];
        var neighbours = new int[count];
        foreach (var contact in contacts)
        {
            double angle = CubicDisorientation.Angle(matrices[contact.CellA], matrices[contact.CellB]) * 180 / Math.PI;
            foreach (var (cell, lamella) in new[] { (contact.CellA, contact.LamellaA), (contact.CellB, contact.LamellaB) })
            {
                area[cell] += contact.Area;
                own[cell] += lamella;
                both[cell] += contact.Both;
                disorientationArea[cell] += angle * contact.Area;
                maxDisorientation[cell] = Math.Max(maxDisorientation[cell], angle);
                neighbours[cell]++;
            }
        }
        var mismatchArea = new double[count];
        var mismatchSum = new double[count];
        foreach (var m in mismatches)
            foreach (int cell in new[] { m.CellA, m.CellB })
            {
                mismatchArea[cell] += m.Area;
                mismatchSum[cell] += m.MeanSquare * m.Area;
            }
        double voxelVolume = 1.0 / fields.Cell.Length;
        var grains = new List<Grain>();
        for (int c = 0; c < count; c++)
        {
            if (voxels[c] == 0) continue;
            var cell = cells[c];
            double Ratio(double x, double y) => y > 0 ? x / y : double.NaN;
            grains.Add(new Grain(c, cell.IsInner, InCube(c), InCore(c), cell.Volume, voxels[c] * voxelVolume, cell.VolumeFraction,
                Ratio(lamellaVolume[c], voxels[c]), cell.Lamellae.Count, cell.TwinningPropensity,
                sum[c] / voxels[c], Ratio(matrixSum[c], matrixVolume[c]), Ratio(lamellaSum[c], lamellaVolume[c]), max[c],
                neighbours[c], area[c], Ratio(own[c], area[c]), Ratio(both[c], area[c]), Ratio(mismatchSum[c], mismatchArea[c]),
                Ratio(disorientationArea[c], area[c]), maxDisorientation[c]));
        }
        return (result, grains);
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
