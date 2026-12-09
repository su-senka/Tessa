using System.Numerics;

namespace Tessa.Elasticity;

// Linear-elastic equilibrium of a periodic heterogeneous medium with eigenstrains on an
// n × n × n voxel grid of the unit cube (Moulinec & Suquet 1998, basic scheme), with zero
// mean stress: the cell deforms freely, so all stress comes from incompatible eigenstrains
// and elastic heterogeneity.
//
// Each voxel belongs to a phase with a stiffness C (Mandel 6 × 6) and an eigenstrain ε*
// (Mandel). Iteration: σ = C (ε − ε*); ε ← ε − Γ⁰ * σ on the fluctuations (Γ⁰ the Green
// operator of an isotropic reference medium C⁰), and the mean strain E ← E − S⁰ ⟨σ⟩. At the
// fixed point σ is in equilibrium (σ̂(ξ) ξ = 0 for ξ ≠ 0) and ⟨σ⟩ = 0. Nyquist frequencies
// (some index n/2) are left out of the strain field. The reference medium has the mean of
// the extreme shear eigenvalues of all phases and their largest bulk modulus.
public static class SpectralSolver
{
    // ResidualEnergy: energy density at zero stress (Laminate's effective phases; 0 otherwise),
    // added to the voxel's energy.
    public sealed record Phase(double[] Stiffness, double[] Eigenstrain, double ResidualEnergy = 0);

    public sealed record Options
    {
        public double Tolerance { get; init; } = 1e-6;
        public int MaxIterations { get; init; } = 500;

        // Rotated: the Green operator of Willot's rotated finite-difference scheme (2015). Its
        // modified wave vector is k_j ∝ tan(πξ_j/n) Π_m (1 + e^{2iπξ_m/n}); the common complex
        // factor cancels in Γ, so Γ is the continuous operator at the direction of
        // (tan(πξ₁/n), tan(πξ₂/n), tan(πξ₃/n)). Fewer Gibbs oscillations at staircase
        // interfaces (on Tessa's runs with laminate voxels: ~second-order grid convergence vs
        // ~first); but a first-order dispersion error where the interfaces are already resolved
        // exactly (an inclined layer of laminate voxels). False (default): Moulinec–Suquet.
        public bool Rotated { get; init; }
    }

    public sealed record Result(
        int Size, int Iterations, bool Converged, double Error,
        double[] EnergyDensity, // per voxel, ½ (ε − ε*) : C : (ε − ε*) + residual, in the stiffness unit
        double[] MeanStrain,
        double[][] Strain) // [Mandel component][voxel]
    {
        // Mean energy density over the voxels where include(voxel) holds.
        public double Mean(Func<int, bool> include)
        {
            double sum = 0;
            long count = 0;
            for (int v = 0; v < EnergyDensity.Length; v++)
                if (include(v)) { sum += EnergyDensity[v]; count++; }
            return count > 0 ? sum / count : double.NaN;
        }
    }

    public static Result Solve(int n, IReadOnlyList<int> phaseOfVoxel, IReadOnlyList<Phase> phases, Options? options = null,
        CancellationToken cancellationToken = default)
    {
        options ??= new Options();
        var fft = new Fft3(n);
        int voxels = n * n * n;
        if (phaseOfVoxel.Count != voxels) throw new ArgumentException("One phase per voxel is needed.", nameof(phaseOfVoxel));

        var (bulk0, shear0) = Reference(phases);
        double lambda0 = bulk0 - 2 * shear0 / 3;
        double c0 = (lambda0 + shear0) / (shear0 * (lambda0 + 2 * shear0));

        var phase = phaseOfVoxel.ToArray();
        var strain = new double[6][];
        for (int a = 0; a < 6; a++) strain[a] = new double[voxels];
        var spectrum = new Complex[6][];
        for (int a = 0; a < 6; a++) spectrum[a] = new Complex[voxels];

        // Scale for the convergence measure: the rms eigenstrain over the cell.
        double scale = Math.Sqrt(phase.Average(p => Dot(phases[p].Eigenstrain, phases[p].Eigenstrain)));
        if (scale == 0) scale = 1;

        var mean = new double[6];
        int iteration = 0;
        double error = double.PositiveInfinity;
        while (iteration < options.MaxIterations)
        {
            cancellationToken.ThrowIfCancellationRequested();
            iteration++;
            var meanStress = Stress(strain, phase, phases, spectrum);
            for (int a = 0; a < 6; a++) fft.Forward(spectrum[a]);
            Green(spectrum, n, shear0, c0, options.Rotated);
            for (int a = 0; a < 6; a++) fft.Inverse(spectrum[a]);

            // Mean strain correction for zero mean stress: −S⁰ ⟨σ⟩.
            var correction = Compliance(meanStress, bulk0, shear0);
            double change = 0;
            var partial = new double[n];
            Parallel.For(0, n, i =>
            {
                double s = 0;
                for (int v = i * n * n; v < (i + 1) * n * n; v++)
                    for (int a = 0; a < 6; a++)
                    {
                        double d = -spectrum[a][v].Real - correction[a];
                        strain[a][v] += d;
                        s += d * d;
                    }
                partial[i] = s;
            });
            change = Math.Sqrt(partial.Sum() / voxels);
            for (int a = 0; a < 6; a++) mean[a] -= correction[a];
            error = change / scale;
            if (error < options.Tolerance) break;
        }

        var energy = new double[voxels];
        Parallel.For(0, n, i =>
        {
            var e = new double[6];
            for (int v = i * n * n; v < (i + 1) * n * n; v++)
            {
                var p = phases[phase[v]];
                for (int a = 0; a < 6; a++) e[a] = strain[a][v] - p.Eigenstrain[a];
                double w = 0;
                for (int a = 0; a < 6; a++)
                {
                    double row = 0;
                    for (int b = 0; b < 6; b++) row += p.Stiffness[6 * a + b] * e[b];
                    w += e[a] * row;
                }
                energy[v] = w / 2 + p.ResidualEnergy;
            }
        });
        return new Result(n, iteration, error < options.Tolerance, error, energy, mean, strain);
    }

    // σ = C (ε − ε*) per voxel into the real parts of `spectrum`; returns ⟨σ⟩.
    private static double[] Stress(double[][] strain, int[] phase, IReadOnlyList<Phase> phases, Complex[][] spectrum)
    {
        int voxels = phase.Length;
        int n = (int)Math.Round(Math.Cbrt(voxels));
        var partial = new double[n, 6];
        Parallel.For(0, n, i =>
        {
            var e = new double[6];
            for (int v = i * n * n; v < (i + 1) * n * n; v++)
            {
                var p = phases[phase[v]];
                for (int a = 0; a < 6; a++) e[a] = strain[a][v] - p.Eigenstrain[a];
                for (int a = 0; a < 6; a++)
                {
                    double s = 0;
                    for (int b = 0; b < 6; b++) s += p.Stiffness[6 * a + b] * e[b];
                    spectrum[a][v] = s;
                    partial[i, a] += s;
                }
            }
        });
        var mean = new double[6];
        for (int i = 0; i < n; i++)
            for (int a = 0; a < 6; a++) mean[a] += partial[i, a];
        for (int a = 0; a < 6; a++) mean[a] /= voxels;
        return mean;
    }

    // Replaces σ̂(ξ) by Γ⁰(ξ) σ̂(ξ): with unit ξ = m, v = σ m and s = m·σm,
    // (Γ⁰σ)_kh = (m_h v_k + m_k v_h) / (2μ₀) − c₀ s m_k m_h. Zero at ξ = 0 and at Nyquist.
    private static void Green(Complex[][] spectrum, int n, double shear0, double c0, bool rotated)
    {
        int half = n / 2;
        // Components of the direction per frequency index: ξ, or tan(πξ/n) for the rotated scheme.
        var w = new double[n];
        for (int i = 0; i < n; i++)
        {
            int f = i <= half ? i : i - n;
            w[i] = rotated ? Math.Tan(Math.PI * f / n) : f;
        }
        Parallel.For(0, n, i =>
        {
            var sigma = new Complex[3, 3];
            int fi = i <= half ? i : i - n;
            for (int j = 0; j < n; j++)
            {
                int fj = j <= half ? j : j - n;
                for (int k = 0; k < n; k++)
                {
                    int v = (i * n + j) * n + k;
                    int fk = k <= half ? k : k - n;
                    if ((fi == 0 && fj == 0 && fk == 0) || i == half || j == half || k == half)
                    {
                        for (int a = 0; a < 6; a++) spectrum[a][v] = Complex.Zero;
                        continue;
                    }
                    double norm = Math.Sqrt(w[i] * w[i] + w[j] * w[j] + w[k] * w[k]);
                    double m0 = w[i] / norm, m1 = w[j] / norm, m2 = w[k] / norm;
                    for (int a = 0; a < 6; a++)
                    {
                        var (p, q) = Mandel.Pairs[a];
                        var value = spectrum[a][v] / Mandel.Weight(a);
                        sigma[p, q] = value;
                        sigma[q, p] = value;
                    }
                    var v0 = sigma[0, 0] * m0 + sigma[0, 1] * m1 + sigma[0, 2] * m2;
                    var v1 = sigma[1, 0] * m0 + sigma[1, 1] * m1 + sigma[1, 2] * m2;
                    var v2 = sigma[2, 0] * m0 + sigma[2, 1] * m1 + sigma[2, 2] * m2;
                    var s = v0 * m0 + v1 * m1 + v2 * m2;
                    Span<double> m = [m0, m1, m2];
                    Span<Complex> vv = [v0, v1, v2];
                    for (int a = 0; a < 6; a++)
                    {
                        var (p, q) = Mandel.Pairs[a];
                        var g = (m[q] * vv[p] + m[p] * vv[q]) / (2 * shear0) - c0 * s * m[p] * m[q];
                        spectrum[a][v] = Mandel.Weight(a) * g;
                    }
                }
            }
        });
    }

    // S⁰ σ for the isotropic reference: volumetric part / (3K₀) + deviatoric part / (2μ₀).
    private static double[] Compliance(double[] sigma, double bulk0, double shear0)
    {
        double hydro = (sigma[0] + sigma[1] + sigma[2]) / 3;
        var result = new double[6];
        for (int a = 0; a < 3; a++) result[a] = hydro / (3 * bulk0) + (sigma[a] - hydro) / (2 * shear0);
        for (int a = 3; a < 6; a++) result[a] = sigma[a] / (2 * shear0);
        return result;
    }

    // Reference moduli from the phases' Mandel eigenvalues: the shear modulus halfway between
    // the smallest and largest shear eigenvalue, the bulk modulus the largest. Assumes phases
    // whose volumetric mode decouples (isotropic or cubic): 3K = the hydrostatic eigenvalue.
    internal static (double Bulk, double Shear) Reference(IReadOnlyList<Phase> phases)
    {
        double minShear = double.PositiveInfinity, maxShear = 0, bulk = 0;
        foreach (var phase in phases.Distinct())
        {
            var c = phase.Stiffness;
            // Hydrostatic: e = (1,1,1,0,0,0)/√3 → 3K = eᵀ C e.
            double k3 = 0;
            for (int a = 0; a < 3; a++)
                for (int b = 0; b < 3; b++) k3 += c[6 * a + b];
            k3 /= 3;
            bulk = Math.Max(bulk, k3 / 3);
            // Shear eigenvalues bounded by the Rayleigh quotients over a basis of deviatoric modes
            // suffice for a reference: use the extremes of the diagonal of the deviatoric block
            // and of the two normal-difference modes.
            foreach (var mode in DeviatoricModes)
            {
                double q = 0;
                for (int a = 0; a < 6; a++)
                    for (int b = 0; b < 6; b++) q += mode[a] * c[6 * a + b] * mode[b];
                minShear = Math.Min(minShear, q / 2);
                maxShear = Math.Max(maxShear, q / 2);
            }
        }
        return (bulk, (minShear + maxShear) / 2);
    }

    private static readonly double[][] DeviatoricModes =
    [
        [1 / Math.Sqrt(2), -1 / Math.Sqrt(2), 0, 0, 0, 0],
        [1 / Math.Sqrt(6), 1 / Math.Sqrt(6), -2 / Math.Sqrt(6), 0, 0, 0],
        [0, 0, 0, 1, 0, 0],
        [0, 0, 0, 0, 1, 0],
        [0, 0, 0, 0, 0, 1],
    ];

    private static double Dot(double[] a, double[] b)
    {
        double s = 0;
        for (int i = 0; i < a.Length; i++) s += a[i] * b[i];
        return s;
    }
}
