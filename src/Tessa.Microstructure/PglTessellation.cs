using MathNet.Numerics.Distributions;
using Tessa.Infra;
using Tessa.Voronoi;

namespace Tessa.Microstructure;

// A generated grain structure: a Laguerre tessellation of Q = [−∆, 1 + ∆]³.
public sealed record GrainStructure(
    IReadOnlyList<double[]> Generators,
    double[] Radii,
    double[] PrescribedVolumes,
    LaguerreCells Cells,
    LaguerreFitReport Fit)
{
    // The stretch this structure was mapped with (null: isotropic), and the largest relative
    // difference between an inner cell's volume after the map and its source cell's volume
    // (0 up to rounding: the map preserves volume).
    public AffineStretch? Stretch { get; init; }
    public double StretchVolumeError { get; init; }

    public int Count => Radii.Length;

    // 0-based indices of the inner cells (thesis, Definition 14): cells that do not meet ∂Q.
    public IReadOnlyList<int> InnerCells { get; } =
        Enumerable.Range(0, Cells.Count).Where(Cells.IsInner).ToList();

    // M: Mᵢⱼ = 1 if cells i and j are neighbours (share a face, Definition 15) or i = j.
    public int[,] NeighborMatrix()
    {
        var m = new int[Count, Count];
        for (int i = 0; i < Count; i++)
        {
            m[i, i] = 1;
            foreach (int j in Cells.NeighborsOf(i))
                if (j >= 0) m[i, j] = m[j, i] = 1;
        }
        return m;
    }

    // Volume-equivalent diameter of each cell (thesis, Definition 9).
    public double[] EquivalentDiameters() =>
        Cells.Volumes.Select(v => Math.Cbrt(6 * v / Math.PI)).ToArray();
}

public sealed record PglProgress(string Message, int Iteration = 0, double MaxRelativeError = double.NaN);

// Samples a Poisson–Gaussian Laguerre tessellation (thesis, Section 1.2.2):
//  1. generators: a homogeneous Poisson process of intensity λ0 in Q, conditioned on at
//     least one point (Poisson number of points, each uniform in Q);
//  2. prescribed volumes Vᵢ = λ³(Q) Xᵢ³ / Σⱼ Xⱼ³ with Xᵢ ~ N0(µ0, σ0) i.i.d., sampled by
//     inversion (Equation 1.8);
//  3. radii such that the Laguerre cells of Q have volumes Vᵢ (Theorem 7; LaguerreFit).
// All randomness comes from one xoshiro256** stream seeded with `seed`.
public static class PglTessellation
{
    public static GrainStructure Generate(
        PglParameters parameters,
        int seed,
        IProgress<PglProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var errors = parameters.Validate();
        if (errors.Count > 0)
            throw new ArgumentException(string.Join("; ", errors), nameof(parameters));

        var rng = new Xoshiro256StarStar(seed);
        // Anisotropic: generate in a cube containing the stretch's pre-image of Q, then map.
        var stretch = AffineStretch.From(parameters);
        double padding = stretch?.GenerationPadding(PglParameters.DomainPadding) ?? PglParameters.DomainPadding;
        double lo = -padding;
        double side = 1 + 2 * padding;
        double domainVolume = Math.Pow(side, 3);

        int n = SamplePoissonCount(parameters.Intensity * domainVolume, rng);
        var generators = Enumerable.Range(0, n)
            .Select(_ => new[] { lo + side * rng.NextDouble(), lo + side * rng.NextDouble(), lo + side * rng.NextDouble() })
            .ToList();
        progress?.Report(new PglProgress($"Sampled {n} generators"));

        var volumes = PrescribedVolumes(n, parameters.Mu, parameters.Sigma, rng, domainVolume);
        progress?.Report(new PglProgress("Fitting radii to the prescribed volumes"));

        var fitProgress = progress is null ? null : new SyncProgress<LaguerreFitProgress>(p =>
            progress.Report(new PglProgress("Fitting radii to the prescribed volumes", p.Iteration, p.MaxRelativeError)));
        var (radii, cells, report) = LaguerreFit.Fit(
            generators, volumes, parameters.VolumeTolerance, parameters.MaxIterations, fitProgress, padding, cancellationToken);
        if (stretch is null) return new GrainStructure(generators, radii, volumes, cells, report);

        progress?.Report(new PglProgress($"Stretching by {parameters.Aspect:g4} along the axis"));
        var (g, r, image, source) = stretch.Transform(generators, radii, PglParameters.DomainPadding);
        double error = Enumerable.Range(0, image.Count).Where(image.IsInner)
            .Select(i => Math.Abs(image.Volumes[i] - cells.Volumes[source[i]]) / cells.Volumes[source[i]])
            .DefaultIfEmpty(0).Max();
        return new GrainStructure(g, r, source.Select(i => volumes[i]).ToArray(), image, report)
        {
            Stretch = stretch,
            StretchVolumeError = error,
        };
    }

    // Poisson(mean) conditioned on > 0: the number of arrivals of a unit-rate Poisson process
    // in [0, mean], counted from exponential gaps.
    internal static int SamplePoissonCount(double mean, Xoshiro256StarStar rng)
    {
        while (true)
        {
            int count = 0;
            for (double t = -Math.Log(OpenUnit(rng)); t <= mean; t -= Math.Log(OpenUnit(rng)))
                count++;
            if (count > 0) return count;
        }
    }

    // Equation 1.8: Vᵢ = λ³(Q) Xᵢ³ / Σⱼ Xⱼ³.
    internal static double[] PrescribedVolumes(int n, double mu, double sigma, Xoshiro256StarStar rng)
        => PrescribedVolumes(n, mu, sigma, rng, PglParameters.DomainVolume);

    internal static double[] PrescribedVolumes(int n, double mu, double sigma, Xoshiro256StarStar rng, double domainVolume)
    {
        var cubes = Enumerable.Range(0, n)
            .Select(_ => SampleTruncatedGaussian(mu, sigma, rng))
            .Select(x => x * x * x)
            .ToArray();
        double total = cubes.Sum();
        return cubes.Select(c => domainVolume * c / total).ToArray();
    }

    // N0(µ0, σ0) by inversion (Definition 41): X = µ0 + σ0 Φ⁻¹(Φ(−µ0/σ0) + U (1 − Φ(−µ0/σ0))).
    internal static double SampleTruncatedGaussian(double mu, double sigma, Xoshiro256StarStar rng)
    {
        double below = Normal.CDF(0, 1, -mu / sigma);
        return mu + sigma * Normal.InvCDF(0, 1, below + OpenUnit(rng) * (1 - below));
    }

    // Uniform on the open interval (0, 1).
    private static double OpenUnit(Xoshiro256StarStar rng) =>
        ((rng.NextUInt64() >> 11) + 0.5) * (1.0 / (1UL << 53));

    private sealed class SyncProgress<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }
}
