using MathNet.Numerics.Distributions;
using Tessa.Infra;
using Tessa.Microstructure;
using Tessa.Runner;
using Tessa.Texture;
using Tessa.Voronoi;

namespace Tessa.UnitTests;

public class MicrostructureTests
{
    // ── LaguerreCells ────────────────────────────────────────────────────────

    [Fact]
    public void TwoGeneratorsSplitTheUnitCubeInHalves()
    {
        var cells = LaguerreCells.Compute(
            [[0.25, 0.5, 0.5], [0.75, 0.5, 0.5]], [0.0, 0.0], domainPadding: 0);

        Assert.Equal(0.5, cells.Volumes[0], 12);
        Assert.Equal(0.5, cells.Volumes[1], 12);
        Assert.Equal(6, cells.NeighborsOf(0).Length);
        int shared = cells.NeighborsOf(0).IndexOf(1);
        Assert.Equal(1.0, cells.FaceAreasOf(0)[shared], 12);
        Assert.Equal(5, cells.NeighborsOf(0).ToArray().Count(j => j == LaguerreCells.BoxBoundary));
        Assert.False(cells.IsInner(0));
    }

    [Fact]
    public void OnlyTheCentreOfA3x3x3LatticeIsInner()
    {
        var generators = (from x in new[] { 1, 3, 5 } from y in new[] { 1, 3, 5 } from z in new[] { 1, 3, 5 }
                          select (IReadOnlyList<double>)new[] { x / 6.0, y / 6.0, z / 6.0 }).ToList();
        var cells = LaguerreCells.Compute(generators, new double[27], domainPadding: 0);

        Assert.Equal([13], Enumerable.Range(0, 27).Where(cells.IsInner));
        Assert.Equal(6, cells.NeighborsOf(13).Length);
    }

    [Fact]
    public void LargerRadiusGrowsTheCell()
    {
        var cells = LaguerreCells.Compute(
            [[0.25, 0.5, 0.5], [0.75, 0.5, 0.5]], [0.3, 0.0], domainPadding: 0);
        // Bisector moves to x with (x − 0.25)² − 0.09 = (x − 0.75)², i.e. x = 0.59.
        Assert.Equal(0.59, cells.Volumes[0], 12);
    }

    // voro++ 0.4.6 skipped cutting planes for some radii (rad_option.hh, fixed upstream), so
    // with equal non-zero radii the cells overlapped and their volumes summed to ~135.
    [Theory]
    [InlineData(0.0)]
    [InlineData(0.01)]
    [InlineData(0.3)]
    public void CellsFillTheBoxExactlyOnce(double radius)
    {
        var rng = new Xoshiro256StarStar(9);
        var generators = Enumerable.Range(0, 121)
            .Select(_ => (IReadOnlyList<double>)new[] { -0.5 + 2 * rng.NextDouble(), -0.5 + 2 * rng.NextDouble(), -0.5 + 2 * rng.NextDouble() })
            .ToList();
        var equal = LaguerreCells.Compute(generators, Enumerable.Repeat(radius, 121).ToArray());
        var zero = LaguerreCells.Compute(generators, new double[121]);

        Assert.Equal(PglParameters.DomainVolume, equal.Volumes.Sum(), 9);
        for (int i = 0; i < 121; i++)
            Assert.Equal(zero.Volumes[i], equal.Volumes[i], 9);
    }

    // ── Radii fit ────────────────────────────────────────────────────────────

    [Fact]
    public void FitReproducesPrescribedVolumes()
    {
        var rng = new Xoshiro256StarStar(5);
        var generators = Enumerable.Range(0, 60)
            .Select(_ => new[] { -0.5 + 2 * rng.NextDouble(), -0.5 + 2 * rng.NextDouble(), -0.5 + 2 * rng.NextDouble() })
            .ToList();
        var raw = generators.Select(_ => 0.2 + rng.NextDouble()).ToArray();
        var targets = raw.Select(v => PglParameters.DomainVolume * v / raw.Sum()).ToArray();

        var (radii, cells, report) = LaguerreFit.Fit(generators, targets, tolerance: 1e-10, maxIterations: 100);

        Assert.True(report.MaxRelativeError <= 1e-10);
        Assert.Equal(0.0, radii.Min());
        for (int i = 0; i < targets.Length; i++)
            Assert.Equal(targets[i], cells.Volumes[i], 1e-10 * targets[i]);
        // The cells rebuilt from the radii alone have the same volumes.
        var rebuilt = LaguerreCells.Compute(generators, radii);
        Assert.Equal(cells.Volumes, rebuilt.Volumes);
    }

    [Fact]
    public void FitRejectsNonPositiveVolumes()
    {
        Assert.Throws<ArgumentException>(() => LaguerreFit.Fit(
            [[0, 0, 0], [1, 1, 1]], [8.0, 0.0], tolerance: 0.01, maxIterations: 10));
    }

    // ── PGL sampling ─────────────────────────────────────────────────────────

    [Fact]
    public void PoissonCountHasTheRequestedMean()
    {
        var rng = new Xoshiro256StarStar(11);
        double mean = Enumerable.Range(0, 4000).Average(_ => PglTessellation.SamplePoissonCount(50, rng));
        Assert.InRange(mean, 50 - 4 * Math.Sqrt(50.0 / 4000), 50 + 4 * Math.Sqrt(50.0 / 4000));
    }

    [Fact]
    public void TruncatedGaussianHasTheTruncatedMean()
    {
        // Strong truncation (µ0 = 0.5, σ0 = 1): E X = µ0 + σ0 φ(α) / (1 − Φ(α)), α = −µ0/σ0.
        var rng = new Xoshiro256StarStar(3);
        var sample = Enumerable.Range(0, 40000).Select(_ => PglTessellation.SampleTruncatedGaussian(0.5, 1, rng)).ToArray();
        double expected = 0.5 + Normal.PDF(0, 1, -0.5) / (1 - Normal.CDF(0, 1, -0.5));

        Assert.All(sample, x => Assert.True(x > 0));
        Assert.Equal(expected, sample.Average(), 0.02);
    }

    [Fact]
    public void PrescribedVolumesFillTheDomain()
    {
        var volumes = PglTessellation.PrescribedVolumes(500, 5.1, 1.3, new Xoshiro256StarStar(1));
        Assert.Equal(PglParameters.DomainVolume, volumes.Sum(), 10);
        Assert.All(volumes, v => Assert.True(v > 0));
    }

    [Fact]
    public void GenerationIsReproducibleAndConsistent()
    {
        var parameters = new PglParameters { Intensity = 15 };
        var a = PglTessellation.Generate(parameters, seed: 9);
        var b = PglTessellation.Generate(parameters, seed: 9);
        var c = PglTessellation.Generate(parameters, seed: 10);

        Assert.Equal(a.Radii, b.Radii);
        Assert.NotEqual(a.Radii.Length == c.Radii.Length ? a.Radii : [], c.Radii);
        Assert.True(a.Fit.MaxRelativeError <= parameters.VolumeTolerance);
        Assert.All(a.Generators, p => Assert.All(p, x => Assert.InRange(x, -0.5, 1.5)));

        var m = a.NeighborMatrix();
        for (int i = 0; i < a.Count; i++)
        {
            Assert.Equal(1, m[i, i]);
            for (int j = 0; j < a.Count; j++) Assert.Equal(m[i, j], m[j, i]);
        }
        foreach (int i in a.InnerCells)
            Assert.DoesNotContain(LaguerreCells.BoxBoundary, a.Cells.NeighborsOf(i).ToArray());
    }

    [Fact]
    public void InvalidParametersAreRejected()
    {
        var errors = new PglParameters { Intensity = 0, Sigma = -1, VolumeTolerance = 2 }.Validate();
        Assert.Equal(3, errors.Count);
        Assert.Throws<ArgumentException>(() => PglTessellation.Generate(new PglParameters { Intensity = -1 }, 1));
    }

    // ── Input files ──────────────────────────────────────────────────────────

    [Fact]
    public void WrittenInputsRebuildTheSameTessellation()
    {
        var parameters = new PglParameters { Intensity = 15 };
        var grains = PglTessellation.Generate(parameters, seed: 4);
        var dir = Directory.CreateTempSubdirectory("tessa-pgl-").FullName;
        try
        {
            var paths = InputPaths.In(dir);
            InputFiles.Write(grains, parameters, 4,
                new OrientationSettings([new TextureComponent(0, [0, 0, 1], [1, 1, 1])], MovingAverage: false, Seed: 4), paths);

            var (generators, radii) = Pipeline.ReadTessellation(paths.Tessellation);
            Assert.Equal(grains.Radii, radii);
            Assert.Equal(grains.Cells.Volumes, LaguerreCells.Compute(generators, radii).Volumes);
            Assert.Equal(grains.InnerCells.ToHashSet(), Pipeline.ReadInnerCells(paths.InnerCells));
            Assert.Equal(grains.NeighborMatrix(), OrientationSampling.ReadNeighborMatrix(paths.NeighborMatrix));
            Assert.Equal(grains.Count, Pipeline.ReadOrientation(paths.Orientations).Count);
            Assert.True(File.Exists(paths.Manifest));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
