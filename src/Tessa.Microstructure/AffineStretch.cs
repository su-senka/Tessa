using Tessa.Voronoi;

namespace Tessa.Microstructure;

// Morphological texture by an affine map: the volume-preserving stretch
//   y = m + A (x − m),  A = a d dᵀ + a^(−1/2) (I − d dᵀ),
// about the cube centre m, which elongates grains by a along the unit direction d and
// shortens them by √a across it (det A = 1, so every cell keeps its volume).
//
// The image of a Laguerre tessellation under an affine map is again one: cell i is
// argmin_i (−2 x·gᵢ + cᵢ) with cᵢ = |gᵢ|² − rᵢ², and with x = A⁻¹ y this is
// argmin_i (−2 y·A⁻ᵀgᵢ + cᵢ), so the image has generators A⁻ᵀgᵢ (A is symmetric) and the
// same cᵢ. Those generators need not lie in their cells nor in Q; a homothety about m
// (gᵢ → λ gᵢ, cᵢ → λ cᵢ, the same diagram) brings them into Q for voro++. Cells whose image
// misses Q are dropped, which leaves the others unchanged inside Q.
//
// PglTessellation generates the PGL tessellation in a cube large enough to contain A⁻¹(Q),
// with the same intensity, and maps it (Transform).
public sealed class AffineStretch
{
    public double Aspect { get; }
    public double[] Axis { get; }
    private readonly double[,] _inverse;

    private static readonly double[] Centre = [0.5, 0.5, 0.5];

    public AffineStretch(double aspect, IReadOnlyList<double> axis)
    {
        if (!(aspect > 0) || double.IsInfinity(aspect)) throw new ArgumentException("aspect must be positive", nameof(aspect));
        double norm = Math.Sqrt(axis.Sum(v => v * v));
        if (axis.Count != 3 || !(norm > 0) || double.IsInfinity(norm)) throw new ArgumentException("axis must be a non-zero 3-vector", nameof(axis));
        Aspect = aspect;
        Axis = axis.Select(v => v / norm).ToArray();
        _inverse = Build(1 / aspect, Math.Sqrt(aspect));
    }

    // null for the isotropic model (a = 1).
    public static AffineStretch? From(PglParameters parameters) =>
        parameters.Aspect == 1 ? null : new AffineStretch(parameters.Aspect, parameters.Axis);

    // A = along·d dᵀ + across·(I − d dᵀ)
    public double[,] Matrix => Build(Aspect, 1 / Math.Sqrt(Aspect));

    private double[,] Build(double along, double across)
    {
        var m = new double[3, 3];
        for (int i = 0; i < 3; i++)
            for (int j = 0; j < 3; j++)
                m[i, j] = (along - across) * Axis[i] * Axis[j] + (i == j ? across : 0);
        return m;
    }

    // Padding p' of the cube [−p', 1 + p']³ that contains the pre-image A⁻¹(Q) of
    // Q = [−p, 1 + p]³ (both about m).
    public double GenerationPadding(double padding)
    {
        double half = 0.5 + padding, extent = 0;
        for (int i = 0; i < 3; i++)
            extent = Math.Max(extent, half * (Math.Abs(_inverse[i, 0]) + Math.Abs(_inverse[i, 1]) + Math.Abs(_inverse[i, 2])));
        return extent - 0.5;
    }

    // The image in Q = [−padding, 1 + padding]³ of the Laguerre tessellation (generators,
    // radii): its generators and radii, its cells in Q, and for each the index of its source cell.
    public (List<double[]> Generators, double[] Radii, LaguerreCells Cells, int[] Source) Transform(
        IReadOnlyList<double[]> generators, IReadOnlyList<double> radii, double padding)
    {
        int n = generators.Count;
        var g = new double[n][];
        var c = new double[n];
        double far = 0;
        for (int i = 0; i < n; i++)
        {
            double x = generators[i][0] - Centre[0], y = generators[i][1] - Centre[1], z = generators[i][2] - Centre[2];
            c[i] = x * x + y * y + z * z - radii[i] * radii[i];
            g[i] = new double[3];
            for (int k = 0; k < 3; k++)
            {
                g[i][k] = _inverse[k, 0] * x + _inverse[k, 1] * y + _inverse[k, 2] * z;
                far = Math.Max(far, Math.Abs(g[i][k]));
            }
        }
        double half = 0.5 + padding;
        double lambda = far < 0.999 * half ? 1 : 0.999 * half / far;
        var weights = new double[n];
        for (int i = 0; i < n; i++)
        {
            for (int k = 0; k < 3; k++) g[i][k] *= lambda;
            weights[i] = g[i][0] * g[i][0] + g[i][1] * g[i][1] + g[i][2] * g[i][2] - lambda * c[i];
        }
        double min = weights.Min();
        var allGenerators = g.Select(p => new[] { p[0] + Centre[0], p[1] + Centre[1], p[2] + Centre[2] }).ToList();
        var allRadii = weights.Select(w => Math.Sqrt(w - min)).ToArray();

        var cells = LaguerreCells.Compute(allGenerators, allRadii, padding);
        var source = Enumerable.Range(0, n).Where(i => cells.Volumes[i] > 0).ToArray();
        if (source.Length == n) return (allGenerators, allRadii, cells, source);
        var kept = source.Select(i => allGenerators[i]).ToList();
        var keptRadii = source.Select(i => allRadii[i]).ToArray();
        return (kept, keptRadii, LaguerreCells.Compute(kept, keptRadii, padding), source);
    }
}
