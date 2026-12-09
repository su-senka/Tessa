using Tessa.Crystallography;
using Xunit;

namespace Tessa.UnitTests;

// MarkingTests (Pawlas, Karafiátová & Heller 2020) on a lattice "tessellation": m³ unit
// cubes, neighbours across faces (area 1), volumes drawn at random.
public sealed class MarkingTestsTests
{
    private const int Side = 6;

    private static List<MarkingTests.Pair> LatticePairs()
    {
        var pairs = new List<MarkingTests.Pair>();
        int Index(int x, int y, int z) => (x * Side + y) * Side + z;
        for (int x = 0; x < Side; x++)
        for (int y = 0; y < Side; y++)
        for (int z = 0; z < Side; z++)
        {
            if (x + 1 < Side) pairs.Add(new(Index(x, y, z), Index(x + 1, y, z), 1));
            if (y + 1 < Side) pairs.Add(new(Index(x, y, z), Index(x, y + 1, z), 1));
            if (z + 1 < Side) pairs.Add(new(Index(x, y, z), Index(x, y, z + 1), 1));
        }
        return pairs;
    }

    private static double[] Volumes(Random random) =>
        Enumerable.Range(0, Side * Side * Side).Select(_ => 0.5 + random.NextDouble()).ToArray();

    // A rotation by `angle` about the axis (sin a cos b, sin a sin b, cos a).
    private static double[,] Rotation(double angle, double a, double b)
    {
        double x = Math.Sin(a) * Math.Cos(b), y = Math.Sin(a) * Math.Sin(b), z = Math.Cos(a);
        double c = Math.Cos(angle), s = Math.Sin(angle), t = 1 - c;
        return new[,]
        {
            { t * x * x + c, t * x * y - s * z, t * x * z + s * y },
            { t * x * y + s * z, t * y * y + c, t * y * z - s * x },
            { t * x * z - s * y, t * y * z + s * x, t * z * z + c },
        };
    }

    [Fact]
    public void StatisticsAreTheWeightedMeanAndDistribution()
    {
        var angles = new[] { 10.0, 20.0, 62.7994 };
        var (mean, f) = MarkingTests.Statistics(angles, [1, 1, 2]);
        Assert.Equal((10 + 20 + 2 * 62.7994) / 4, mean, 12);
        Assert.Equal(MarkingTests.GridPoints, f.Length);
        Assert.Equal(0, f[0]);
        Assert.Equal(1, f[^1]);
        for (int m = 1; m < f.Length; m++) Assert.True(f[m] >= f[m - 1]);
        // β = 12.56° (grid point 10) covers only the first angle.
        Assert.Equal(0.25, f[10], 12);
    }

    // The observed function above all others everywhere is the most extreme: p = 1/(s + 1);
    // one in the middle of the others is not extreme at all.
    [Fact]
    public void ExtremeRankLengthOrdersTheFunctions()
    {
        var random = new Random(5);
        var simulated = Enumerable.Range(0, 99).Select(_ => Enumerable.Range(0, 10).Select(_ => random.NextDouble()).ToArray()).ToList();
        var high = Enumerable.Repeat(2.0, 10).ToArray();
        Assert.Equal(1.0 / 100, MarkingTests.ErlPValue([high, .. simulated]), 12);
        var middle = Enumerable.Range(0, 10).Select(r => simulated.Select(f => f[r]).Order().ElementAt(49)).ToArray();
        Assert.True(MarkingTests.ErlPValue([middle, .. simulated]) > 0.9);
    }

    // The 95 % global envelope holds the permutation mean; a function above all the others
    // everywhere leaves it, one in the middle stays inside, and only the most extreme
    // α (s + 1) functions are left out.
    [Fact]
    public void GlobalEnvelopeExcludesOnlyTheExtremeFunctions()
    {
        var random = new Random(9);
        var simulated = Enumerable.Range(0, 199).Select(_ => Enumerable.Range(0, 20).Select(_ => random.NextDouble()).ToArray()).ToList();
        var high = Enumerable.Repeat(2.0, 20).ToArray();
        var (mean, lower, upper) = MarkingTests.Envelope([high, .. simulated], 0.05);
        for (int r = 0; r < 20; r++)
        {
            Assert.InRange(mean[r], lower[r], upper[r]);
            Assert.True(high[r] > upper[r]);
        }
        int outside = simulated.Count(f => f.Where((v, r) => v < lower[r] || v > upper[r]).Any());
        Assert.InRange(outside, 1, 10); // ≤ α (s + 1) = 10
    }

    // Independently marked: both tests keep the level; spatially smooth orientations
    // (rotation angle growing along x) are rejected.
    [Fact]
    public void IndependentMarkingKeepsTheLevelAndCorrelationIsDetected()
    {
        var pairs = LatticePairs();
        var random = new Random(11);
        int rejectedAvg = 0, rejectedErl = 0;
        const int replications = 40;
        for (int r = 0; r < replications; r++)
        {
            var orientations = Enumerable.Range(0, Side * Side * Side).Select(_ => CubicDisorientation.RandomRotation(random)).ToList();
            var result = MarkingTests.Run(orientations, Volumes(random), pairs, permutations: 99, seed: r)[0];
            if (result.AvgPValue <= 0.05) rejectedAvg++;
            if (result.ErlPValue <= 0.05) rejectedErl++;
        }
        Assert.InRange(rejectedAvg, 0, 7);
        Assert.InRange(rejectedErl, 0, 7);

        var smooth = Enumerable.Range(0, Side * Side * Side)
            .Select(i => Rotation(0.15 * (i / (Side * Side)) + 0.05 * random.NextDouble(), 0.4, 1.1)).ToList();
        foreach (var result in MarkingTests.Run(smooth, Volumes(random), pairs, permutations: 99, seed: 3))
        {
            Assert.Equal(0.02, result.AvgPValue, 12); // two-sided: 2 (1 + 0) / (1 + 99)
            Assert.Equal(0.01, result.ErlPValue, 12);
            Assert.True(result.MeanDisorientation < result.NullMean);
        }
    }

    // Orientations that depend on the cell volume (five volume groups, each its own preferred
    // orientation, volumes placed at random): only the volume-ratio weights, which favour
    // neighbours of similar volume, see it under independent marking (as in the paper's
    // simulations); random labelling restricted to the five groups is not rejected.
    [Fact]
    public void VolumeDependentMarksNeedTheConditionalTest()
    {
        var pairs = LatticePairs();
        var random = new Random(17);
        var volumes = Volumes(random);
        var rank = new int[volumes.Length];
        var order = Enumerable.Range(0, volumes.Length).OrderBy(i => volumes[i]).ToArray();
        for (int k = 0; k < order.Length; k++) rank[order[k]] = k * 5 / order.Length;
        var orientations = Enumerable.Range(0, volumes.Length)
            .Select(i => Rotation(0.12 * rank[i] + 0.03 * random.NextDouble(), 0.7, 0.2 + 0.05 * random.NextDouble())).ToList();

        var independent = MarkingTests.Run(orientations, volumes, pairs, permutations: 199, seed: 1, groups: 1);
        Assert.All(independent.Where(r => r.Weight == MarkingTests.Weight.VolumeRatio), r => Assert.True(r.ErlPValue <= 0.05 && r.AvgPValue <= 0.05,
            $"{r.Weight}: avg {r.AvgPValue}, erl {r.ErlPValue}"));
        var conditional = MarkingTests.Run(orientations, volumes, pairs, permutations: 199, seed: 1, groups: 5);
        Assert.All(conditional, r => Assert.True(r.AvgPValue > 0.05 && r.ErlPValue > 0.05,
            $"{r.Weight}: avg {r.AvgPValue}, erl {r.ErlPValue}"));
    }
}
