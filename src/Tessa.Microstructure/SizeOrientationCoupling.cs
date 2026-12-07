using MathNet.Numerics.Distributions;
using Tessa.Infra;
using Tessa.Texture;

namespace Tessa.Microstructure;

// Orientation correlated with grain size, without changing either distribution: the sampled
// orientations (the ODF) are reassigned among the grains (the volumes) so that the grain's
// log volume and the alignment t(g) = tilt(g; v, u) of the texture component (crystal
// direction v along sample direction u, Eq. 2.2) follow a Gaussian copula with correlation ρ:
//   zᵢ = Φ⁻¹(rank(Vᵢ) / (n + 1)),  wᵢ = ρ zᵢ + √(1 − ρ²) εᵢ,  εᵢ ~ N(0, 1) i.i.d.,
// and the grain with the k-th smallest w gets the orientation with the k-th smallest t.
// ρ > 0: larger grains are better aligned; ρ < 0: smaller grains are; ρ = 0 is a random
// relabelling (independent marking). The rank correlation it gives is ≈ (6/π) asin(ρ/2).
// Incompatible with the moving average, whose orientations depend on the neighbours.
public static class SizeOrientationCoupling
{
    public static List<double[]> Couple(
        IReadOnlyList<double[]> sample, IReadOnlyList<double> volumes, TextureComponent component, double rho, int seed)
    {
        int n = sample.Count;
        if (volumes.Count != n) throw new ArgumentException($"{volumes.Count} volumes for {n} orientations.", nameof(volumes));
        if (!(rho >= -1 && rho <= 1)) throw new ArgumentException("the size correlation must be in [−1, 1]", nameof(rho));

        var rng = new Xoshiro256StarStar(seed);
        var rank = Ranks(volumes);
        double noise = Math.Sqrt(1 - rho * rho);
        var w = new double[n];
        for (int i = 0; i < n; i++)
        {
            double z = Normal.InvCDF(0, 1, (rank[i] + 1.0) / (n + 1));
            double u = ((rng.NextUInt64() >> 11) + 0.5) * (1.0 / (1UL << 53));
            w[i] = rho * z + noise * Normal.InvCDF(0, 1, u);
        }
        var byT = Enumerable.Range(0, n).OrderBy(k => Alignment(sample[k], component)).ThenBy(k => k).ToArray();
        var byW = Enumerable.Range(0, n).OrderBy(i => w[i]).ThenBy(i => i).ToArray();
        var result = new double[n][];
        for (int k = 0; k < n; k++) result[byW[k]] = sample[byT[k]];
        return [.. result];
    }

    public static double Alignment(double[] euler, TextureComponent component) =>
        OrientationSampler.Tilt(OrientationSampler.EulerToMatrix(euler), component.V, component.U);

    // Spearman's rank correlation.
    public static double Spearman(IReadOnlyList<double> x, IReadOnlyList<double> y)
    {
        var rx = Ranks(x);
        var ry = Ranks(y);
        int n = x.Count;
        double mean = (n - 1) / 2.0, sxy = 0, sxx = 0, syy = 0;
        for (int i = 0; i < n; i++)
        {
            sxy += (rx[i] - mean) * (ry[i] - mean);
            sxx += (rx[i] - mean) * (rx[i] - mean);
            syy += (ry[i] - mean) * (ry[i] - mean);
        }
        return sxy / Math.Sqrt(sxx * syy);
    }

    // 0-based ranks, ties broken by index.
    private static double[] Ranks(IReadOnlyList<double> values)
    {
        var order = Enumerable.Range(0, values.Count).OrderBy(i => values[i]).ThenBy(i => i).ToArray();
        var rank = new double[values.Count];
        for (int k = 0; k < order.Length; k++) rank[order[k]] = k;
        return rank;
    }
}
