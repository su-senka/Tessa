namespace Tessa.Elasticity;

// A two-phase rank-one laminate: layers of phase A (volume fraction 1 − f) and B (f) with
// planar interfaces of unit normal n, under a mean strain ε̄. Compatibility allows only a jump
// sym(a ⊗ n) of the strain across the interfaces,
//
//   ε_A = ε̄ − f N a,   ε_B = ε̄ + (1 − f) N a,   N a = sym(a ⊗ n) (Mandel),
//
// and traction continuity σ_A n = σ_B n (= Nᵀσ in Mandel form) fixes a:
//
//   [f NᵀC_A N + (1 − f) NᵀC_B N] a = Nᵀ[C_A (ε̄ − ε*_A) − C_B (ε̄ − ε*_B)].
//
// The mean stress σ̄ = (1 − f) σ_A + f σ_B is affine in ε̄ and is the gradient of the mean
// energy w(ε̄) (a minimizes it), so the laminate is exactly a homogeneous phase with
//
//   C_eff, ε*_eff (where σ̄ = 0) and w(ε̄) = ½ (ε̄ − ε*_eff) : C_eff : (ε̄ − ε*_eff) + w₀,
//
// w₀ = w(ε*_eff) the energy the layers store at zero mean stress. Used for voxels that a
// grain's parallel lamella interfaces cut ("laminate voxels", Kabel et al. 2015; Gélébart's
// composite voxels).
public sealed class Laminate
{
    private readonly SpectralSolver.Phase _a, _b;
    private readonly double _f;
    private readonly double[] _n; // 6 × 3, row-major

    public Laminate(SpectralSolver.Phase a, SpectralSolver.Phase b, double fraction, IReadOnlyList<double> normal)
    {
        if (!(fraction >= 0 && fraction <= 1)) throw new ArgumentOutOfRangeException(nameof(fraction));
        double length = Math.Sqrt(normal[0] * normal[0] + normal[1] * normal[1] + normal[2] * normal[2]);
        if (!(length > 0)) throw new ArgumentException("A nonzero normal is needed.", nameof(normal));
        _a = a;
        _b = b;
        _f = fraction;
        _n = JumpMatrix(normal[0] / length, normal[1] / length, normal[2] / length);
        Effective = BuildEffective();
    }

    public double Fraction => _f;

    // The equivalent homogeneous phase (stiffness, eigenstrain, residual energy).
    public SpectralSolver.Phase Effective { get; }

    // The layers' energy densities (½ e : C : e in each) and the mean stress at mean strain ε̄.
    public (double EnergyA, double EnergyB, double[] Stress) Evaluate(ReadOnlySpan<double> strain)
    {
        var a = Jump(strain);
        var ea = new double[6];
        var eb = new double[6];
        for (int i = 0; i < 6; i++)
        {
            double na = 0;
            for (int k = 0; k < 3; k++) na += _n[3 * i + k] * a[k];
            ea[i] = strain[i] - _f * na - _a.Eigenstrain[i];
            eb[i] = strain[i] + (1 - _f) * na - _b.Eigenstrain[i];
        }
        var sa = Multiply(_a.Stiffness, ea);
        var sb = Multiply(_b.Stiffness, eb);
        var stress = new double[6];
        for (int i = 0; i < 6; i++) stress[i] = (1 - _f) * sa[i] + _f * sb[i];
        return (Dot(ea, sa) / 2 + _a.ResidualEnergy, Dot(eb, sb) / 2 + _b.ResidualEnergy, stress);
    }

    // The mean energy density (1 − f) w_A + f w_B at mean strain ε̄.
    public double Energy(ReadOnlySpan<double> strain)
    {
        var (wa, wb, _) = Evaluate(strain);
        return (1 - _f) * wa + _f * wb;
    }

    private double[] Jump(ReadOnlySpan<double> strain)
    {
        var ra = new double[6];
        var rb = new double[6];
        for (int i = 0; i < 6; i++)
        {
            ra[i] = strain[i] - _a.Eigenstrain[i];
            rb[i] = strain[i] - _b.Eigenstrain[i];
        }
        var sa = Multiply(_a.Stiffness, ra);
        var sb = Multiply(_b.Stiffness, rb);
        var rhs = new double[3];
        for (int k = 0; k < 3; k++)
            for (int i = 0; i < 6; i++) rhs[k] += _n[3 * i + k] * (sa[i] - sb[i]);
        var m = new double[9];
        for (int k = 0; k < 3; k++)
            for (int l = 0; l < 3; l++)
            {
                double s = 0;
                for (int i = 0; i < 6; i++)
                    for (int j = 0; j < 6; j++)
                        s += _n[3 * i + k] * (_f * _a.Stiffness[6 * i + j] + (1 - _f) * _b.Stiffness[6 * i + j]) * _n[3 * j + l];
                m[3 * k + l] = s;
            }
        return Solve(m, rhs, 3);
    }

    private SpectralSolver.Phase BuildEffective()
    {
        Span<double> zero = stackalloc double[6];
        var s0 = Evaluate(zero).Stress;
        var c = new double[36];
        Span<double> unit = stackalloc double[6];
        for (int k = 0; k < 6; k++)
        {
            unit.Clear();
            unit[k] = 1;
            var sk = Evaluate(unit).Stress;
            for (int i = 0; i < 6; i++) c[6 * i + k] = sk[i] - s0[i];
        }
        // Symmetrize (round-off): C_eff is a Hessian.
        for (int i = 0; i < 6; i++)
            for (int j = i + 1; j < 6; j++)
                c[6 * i + j] = c[6 * j + i] = (c[6 * i + j] + c[6 * j + i]) / 2;
        var minus = s0.Select(x => -x).ToArray();
        var eigen = Solve(c.ToArray(), minus, 6);
        return new SpectralSolver.Phase(c, eigen, Energy(eigen));
    }

    // Mandel sym(a ⊗ n) = N a for a 3-vector a.
    private static double[] JumpMatrix(double n0, double n1, double n2)
    {
        double[] n = [n0, n1, n2];
        var m = new double[18];
        for (int p = 0; p < 6; p++)
        {
            var (i, j) = Mandel.Pairs[p];
            double w = Mandel.Weight(p);
            // (a_i n_j + a_j n_i) / 2, times the Mandel weight; for i = j it is a_i n_i.
            if (i == j) m[3 * p + i] = n[i];
            else
            {
                m[3 * p + i] += w * n[j] / 2;
                m[3 * p + j] += w * n[i] / 2;
            }
        }
        return m;
    }

    private static double[] Multiply(double[] c, double[] e)
    {
        var s = new double[6];
        for (int i = 0; i < 6; i++)
            for (int j = 0; j < 6; j++) s[i] += c[6 * i + j] * e[j];
        return s;
    }

    private static double Dot(double[] a, double[] b)
    {
        double s = 0;
        for (int i = 0; i < a.Length; i++) s += a[i] * b[i];
        return s;
    }

    // Gaussian elimination with partial pivoting (small dense systems).
    private static double[] Solve(double[] m, double[] rhs, int size)
    {
        var a = m.ToArray();
        var b = rhs.ToArray();
        for (int col = 0; col < size; col++)
        {
            int pivot = col;
            for (int r = col + 1; r < size; r++)
                if (Math.Abs(a[size * r + col]) > Math.Abs(a[size * pivot + col])) pivot = r;
            if (pivot != col)
            {
                for (int k = 0; k < size; k++) (a[size * col + k], a[size * pivot + k]) = (a[size * pivot + k], a[size * col + k]);
                (b[col], b[pivot]) = (b[pivot], b[col]);
            }
            double d = a[size * col + col];
            if (d == 0) throw new InvalidOperationException("Singular laminate system.");
            for (int r = col + 1; r < size; r++)
            {
                double factor = a[size * r + col] / d;
                if (factor == 0) continue;
                for (int k = col; k < size; k++) a[size * r + k] -= factor * a[size * col + k];
                b[r] -= factor * b[col];
            }
        }
        var x = new double[size];
        for (int r = size - 1; r >= 0; r--)
        {
            double s = b[r];
            for (int k = r + 1; k < size; k++) s -= a[size * r + k] * x[k];
            x[r] = s / a[size * r + r];
        }
        return x;
    }
}
